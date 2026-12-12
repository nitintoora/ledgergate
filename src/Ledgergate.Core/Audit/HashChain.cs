using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ledgergate.Core.Audit;

/// <summary>
/// Tamper-evident JSON Lines log. Each line is {"seq":n,"prev":"&lt;hash of line n-1&gt;","payload":{...},"hash":"..."}
/// where hash = SHA-256 over "seq|prev|payload". Editing, removing or reordering any line breaks every hash after it.
/// Signed checkpoints over the latest hash come in Weekend 4.
/// </summary>
public sealed class HashChainWriter
{
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    private long _seq;
    private string _prev;

    public HashChainWriter(long lastSeq = 0, string lastHash = GenesisHash)
    {
        _seq = lastSeq;
        _prev = lastHash;
    }

    public string LastHash => _prev;

    /// <summary>Returns the next log line for a payload that is already serialized as compact JSON.</summary>
    public string Append(string payloadJson)
    {
        using var doc = JsonDocument.Parse(payloadJson); // reject anything that is not valid JSON
        var payload = doc.RootElement.GetRawText();

        var seq = _seq + 1;
        var hash = HashChain.ComputeHash(seq, _prev, payload);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("seq", seq);
            writer.WriteString("prev", _prev);
            writer.WritePropertyName("payload");
            writer.WriteRawValue(payload, skipInputValidation: true);
            writer.WriteString("hash", hash);
            writer.WriteEndObject();
        }

        _seq = seq;
        _prev = hash;
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}

public sealed record ChainVerification(bool IsValid, long LinesChecked, long? FailedAtLine, string? Reason, string? LastHash);

public static class HashChain
{
    public static string ComputeHash(long seq, string prev, string payloadRaw)
    {
        var bytes = Encoding.UTF8.GetBytes($"{seq}|{prev}|{payloadRaw}");
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Verifies a whole log from its first line. Returns the first line that fails, if any.</summary>
    public static ChainVerification Verify(IEnumerable<string> lines)
    {
        var prev = HashChainWriter.GenesisHash;
        long expectedSeq = 1;
        long lineNo = 0;

        foreach (var line in lines)
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line))
            {
                return new(false, lineNo - 1, lineNo, "blank line", prev);
            }

            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var seq = root.GetProperty("seq").GetInt64();
                var linePrev = root.GetProperty("prev").GetString();
                var payload = root.GetProperty("payload").GetRawText();
                var hash = root.GetProperty("hash").GetString();

                if (seq != expectedSeq)
                    return new(false, lineNo - 1, lineNo, $"expected seq {expectedSeq}, found {seq}", prev);
                if (linePrev != prev)
                    return new(false, lineNo - 1, lineNo, "prev does not match the hash of the line before", prev);
                if (hash != ComputeHash(seq, prev, payload))
                    return new(false, lineNo - 1, lineNo, "hash does not match line content", prev);

                prev = hash!;
                expectedSeq++;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return new(false, lineNo - 1, lineNo, $"malformed line: {ex.Message}", prev);
            }
        }

        return new(true, lineNo, null, null, prev);
    }
}
