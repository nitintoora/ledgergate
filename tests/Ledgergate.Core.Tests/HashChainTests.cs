using Ledgergate.Core.Audit;

namespace Ledgergate.Core.Tests;

public class HashChainTests
{
    private static List<string> BuildLog(int count)
    {
        var writer = new HashChainWriter();
        return Enumerable.Range(1, count)
            .Select(i => writer.Append($$"""{"eventId":"e{{i}}","decision":"allow"}"""))
            .ToList();
    }

    [Fact]
    public void Untouched_log_verifies()
    {
        var result = HashChain.Verify(BuildLog(5));
        Assert.True(result.IsValid);
        Assert.Equal(5, result.LinesChecked);
    }

    [Fact]
    public void Edited_payload_fails_at_that_line()
    {
        var log = BuildLog(5);
        log[2] = log[2].Replace("\"allow\"", "\"deny\"");
        var result = HashChain.Verify(log);
        Assert.False(result.IsValid);
        Assert.Equal(3, result.FailedAtLine);
    }

    [Fact]
    public void Removed_line_fails()
    {
        var log = BuildLog(5);
        log.RemoveAt(1);
        var result = HashChain.Verify(log);
        Assert.False(result.IsValid);
        Assert.Equal(2, result.FailedAtLine);
    }

    [Fact]
    public void Reordered_lines_fail()
    {
        var log = BuildLog(5);
        (log[1], log[2]) = (log[2], log[1]);
        Assert.False(HashChain.Verify(log).IsValid);
    }

    [Fact]
    public void Writer_rejects_invalid_json()
    {
        var writer = new HashChainWriter();
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => writer.Append("not json"));
    }
}
