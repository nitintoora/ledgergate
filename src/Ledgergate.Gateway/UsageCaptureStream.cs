using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Ledgergate.Gateway;

/// <summary>
/// Sits in front of the response body and reads token usage out of what Azure sends back, without holding the
/// response up.
/// <list type="bullet">
/// <item>JSON responses are passed through untouched and a copy (up to <see cref="MaxCapturedBytes"/>) is parsed at the end.</item>
/// <item>Server-sent events are passed on one complete event at a time. Each event that mentions usage is parsed.
/// When Ledgergate injected <c>include_usage</c> for this call, the usage-only chat chunk is dropped, so the caller sees
/// exactly the stream it asked for.</item>
/// </list>
/// </summary>
public sealed class UsageCaptureStream(Stream inner, HttpResponse response, bool dropInjectedUsageChunk) : Stream
{
    public const int MaxCapturedBytes = 4 * 1024 * 1024;

    private static readonly byte[] UsageMarker = "\"usage\""u8.ToArray();

    private Mode _mode = Mode.Unknown;
    private MemoryStream? _json;
    private readonly ArrayBufferWriter<byte> _event = new();
    private int _lineStart;
    private bool _gaveUp;

    public TokenUsage? Usage { get; private set; }

    private enum Mode { Unknown, Json, EventStream, PassThrough }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        switch (DetectMode())
        {
            case Mode.Json:
                await inner.WriteAsync(buffer, cancellationToken);
                if (_json is not null && _json.Length + buffer.Length <= MaxCapturedBytes)
                {
                    _json.Write(buffer.Span);
                }
                else
                {
                    _json = null; // too big to parse; usage is left empty
                }
                break;

            case Mode.EventStream:
                await WriteEventsAsync(buffer, cancellationToken);
                break;

            default:
                await inner.WriteAsync(buffer, cancellationToken);
                break;
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override void Flush() => inner.Flush();

    /// <summary>Called once the response is complete: parses the JSON copy and forwards any unterminated event.</summary>
    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        if (_mode == Mode.Json && _json is { Length: > 0 })
        {
            try
            {
                using var doc = JsonDocument.Parse(_json.ToArray());
                Usage = TokenUsage.Find(doc.RootElement);
            }
            catch (JsonException)
            {
                // Not JSON after all; nothing to count.
            }
        }

        if (_event.WrittenCount > 0)
        {
            await inner.WriteAsync(_event.WrittenMemory, cancellationToken);
            _event.Clear();
        }
    }

    private Mode DetectMode()
    {
        if (_mode != Mode.Unknown)
        {
            return _mode;
        }

        var contentType = response.ContentType ?? "";
        var encoded = response.Headers.ContentEncoding.Count > 0;
        if (encoded)
        {
            _mode = Mode.PassThrough;
        }
        else if (contentType.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            _mode = Mode.EventStream;
        }
        else if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            _mode = Mode.Json;
            _json = new MemoryStream();
        }
        else
        {
            _mode = Mode.PassThrough;
        }
        return _mode;
    }

    /// <summary>Buffers bytes until an event is complete (a blank line), then inspects it and passes it on.</summary>
    private async ValueTask WriteEventsAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_gaveUp)
        {
            await inner.WriteAsync(buffer, cancellationToken);
            return;
        }

        foreach (var completeEvent in TakeCompleteEvents(buffer.Span))
        {
            await inner.WriteAsync(completeEvent, cancellationToken);
        }

        if (_event.WrittenCount > MaxCapturedBytes)
        {
            // An event this large is not something we can inspect; stop inspecting and pass everything through.
            _gaveUp = true;
            await inner.WriteAsync(_event.WrittenMemory, cancellationToken);
            _event.Clear();
        }
    }

    /// <summary>Adds bytes to the pending event and returns every event they complete that should reach the caller.</summary>
    private List<byte[]> TakeCompleteEvents(ReadOnlySpan<byte> span)
    {
        var ready = new List<byte[]>();
        var copiedUpTo = 0;
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] != (byte)'\n')
            {
                continue;
            }

            _event.Write(span[copiedUpTo..(i + 1)]);
            copiedUpTo = i + 1;

            var written = _event.WrittenSpan;
            var line = written[_lineStart..];
            var isBlank = line.Length == 1 || (line.Length == 2 && line[0] == (byte)'\r');
            _lineStart = written.Length;

            if (isBlank)
            {
                if (InspectEvent(written))
                {
                    ready.Add(written.ToArray());
                }
                _event.Clear();
                _lineStart = 0;
            }
        }

        if (copiedUpTo < span.Length)
        {
            _event.Write(span[copiedUpTo..]);
        }
        return ready;
    }

    /// <summary>Reads the usage from one event. Returns false when the event is the usage-only chunk Ledgergate asked for.</summary>
    private bool InspectEvent(ReadOnlySpan<byte> rawEvent)
    {
        if (rawEvent.IndexOf(UsageMarker) < 0)
        {
            return true;
        }

        // Join the event's data lines, as the SSE format defines.
        var data = new StringBuilder();
        foreach (var rawLine in Encoding.UTF8.GetString(rawEvent).Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0)
                {
                    data.Append('\n');
                }
                data.Append(line.AsSpan(5).TrimStart(' '));
            }
        }

        try
        {
            using var doc = JsonDocument.Parse(data.ToString());
            var root = doc.RootElement;
            if (TokenUsage.Find(root) is { } usage)
            {
                Usage = usage;
            }

            var usageOnlyChunk = root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() == 0
                && root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object;
            return !(dropInjectedUsageChunk && usageOnlyChunk);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
