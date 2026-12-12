using System.Text.Json;

namespace Ledgergate.Gateway;

/// <summary>Token counts reported by Azure OpenAI for one call.</summary>
public sealed record TokenUsage(int? PromptTokens, int? CompletionTokens)
{
    /// <summary>
    /// Finds the usage object in a response body or a streamed event, in any of the shapes the APIs use:
    /// chat (<c>usage.prompt_tokens</c>, <c>usage.completion_tokens</c>),
    /// embeddings (<c>usage.prompt_tokens</c> only),
    /// responses (<c>usage.input_tokens</c>, <c>usage.output_tokens</c>, or <c>response.usage</c> in a streamed event).
    /// </summary>
    public static TokenUsage? Find(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            return FromUsage(usage);
        }

        if (root.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object
            && response.TryGetProperty("usage", out usage) && usage.ValueKind == JsonValueKind.Object)
        {
            return FromUsage(usage);
        }

        return null;
    }

    private static TokenUsage? FromUsage(JsonElement usage)
    {
        var prompt = Int(usage, "prompt_tokens") ?? Int(usage, "input_tokens");
        var completion = Int(usage, "completion_tokens") ?? Int(usage, "output_tokens");
        return prompt is null && completion is null ? null : new TokenUsage(prompt, completion);
    }

    private static int? Int(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : null;
}
