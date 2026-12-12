using System.Text;
using Microsoft.AspNetCore.Http;

namespace Ledgergate.Gateway.Tests;

public sealed class UsageCaptureStreamTests
{
    private const string Chunk = """{"choices":[{"index":0,"delta":{"content":"hi"}}]}""";
    private const string UsageChunk = """{"choices":[],"usage":{"prompt_tokens":7,"completion_tokens":3}}""";

    private static (UsageCaptureStream Capture, MemoryStream Client) Create(string contentType, bool drop)
    {
        var context = new DefaultHttpContext();
        context.Response.ContentType = contentType;
        var client = new MemoryStream();
        return (new UsageCaptureStream(client, context.Response, drop), client);
    }

    private static async Task WriteInPieces(Stream stream, string text, int pieceSize)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        for (var i = 0; i < bytes.Length; i += pieceSize)
        {
            await stream.WriteAsync(bytes.AsMemory(i, Math.Min(pieceSize, bytes.Length - i)));
        }
    }

    [Theory]
    [InlineData("\n", 1)]
    [InlineData("\n", 7)]
    [InlineData("\r\n", 3)]
    [InlineData("\r\n", 4096)]
    public async Task Reads_usage_from_events_split_across_writes(string newline, int pieceSize)
    {
        var (capture, client) = Create("text/event-stream", drop: false);
        var stream = $"data: {Chunk}{newline}{newline}data: {UsageChunk}{newline}{newline}data: [DONE]{newline}{newline}";

        await WriteInPieces(capture, stream, pieceSize);
        await capture.CompleteAsync(default);

        Assert.Equal(new TokenUsage(7, 3), capture.Usage);
        Assert.Equal(stream, Encoding.UTF8.GetString(client.ToArray()));
    }

    [Fact]
    public async Task Drops_only_the_usage_chunk_when_Ledgergate_asked_for_it()
    {
        var (capture, client) = Create("text/event-stream", drop: true);

        await WriteInPieces(capture, $"data: {Chunk}\n\ndata: {UsageChunk}\n\ndata: [DONE]\n\n", 5);
        await capture.CompleteAsync(default);

        Assert.Equal(new TokenUsage(7, 3), capture.Usage);
        Assert.Equal($"data: {Chunk}\n\ndata: [DONE]\n\n", Encoding.UTF8.GetString(client.ToArray()));
    }

    [Fact]
    public async Task Passes_json_through_untouched_and_reads_usage_at_the_end()
    {
        var (capture, client) = Create("application/json; charset=utf-8", drop: false);
        var body = """{"id":"x","usage":{"input_tokens":11,"output_tokens":4}}""";

        await WriteInPieces(capture, body, 9);
        await capture.CompleteAsync(default);

        Assert.Equal(new TokenUsage(11, 4), capture.Usage);
        Assert.Equal(body, Encoding.UTF8.GetString(client.ToArray()));
    }

    [Fact]
    public async Task Leaves_compressed_responses_alone()
    {
        var context = new DefaultHttpContext();
        context.Response.ContentType = "application/json";
        context.Response.Headers.ContentEncoding = "gzip";
        var client = new MemoryStream();
        var capture = new UsageCaptureStream(client, context.Response, dropInjectedUsageChunk: false);
        var body = """{"usage":{"prompt_tokens":1}}""";

        await WriteInPieces(capture, body, 100);
        await capture.CompleteAsync(default);

        Assert.Null(capture.Usage);
        Assert.Equal(body, Encoding.UTF8.GetString(client.ToArray()));
    }
}
