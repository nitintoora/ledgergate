using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ledgergate.Gateway;

/// <summary>What Ledgergate reads from an OpenAI-style request body before forwarding it.</summary>
/// <param name="Model">The model (Azure deployment) the caller asked for.</param>
/// <param name="Stream">Whether the caller asked for a streamed (server-sent events) response.</param>
/// <param name="UsageInjected">
/// True when Ledgergate turned on <c>stream_options.include_usage</c> for a streamed chat call so it can count tokens.
/// The extra usage-only chunk that Azure then sends is removed before it reaches the caller, who didn't ask for it.
/// </param>
public sealed record ModelRequest(string? Model, bool Stream, bool UsageInjected)
{
    public static ModelRequest None { get; } = new(Model: null, Stream: false, UsageInjected: false);

    /// <summary>
    /// Reads the JSON body without consuming it: the body is buffered and rewound so YARP forwards it.
    /// The body is forwarded unchanged, except that a streamed chat call gets <c>stream_options.include_usage</c> turned on.
    /// A body that is not JSON is forwarded as is and Azure answers it.
    /// </summary>
    public static async Task<ModelRequest> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!HttpMethods.IsPost(request.Method) || request.HasJsonContentType() is false)
        {
            return None;
        }

        request.EnableBuffering();
        JsonObject? body;
        try
        {
            body = await JsonNode.ParseAsync(request.Body, cancellationToken: cancellationToken) as JsonObject;
        }
        catch (JsonException)
        {
            return None;
        }
        finally
        {
            request.Body.Position = 0;
        }

        if (body is null)
        {
            return None;
        }

        var model = body["model"] is JsonValue m && m.TryGetValue<string>(out var name) ? name : null;
        var stream = body["stream"] is JsonValue s && s.TryGetValue<bool>(out var on) && on;

        var injected = false;
        if (stream && request.Path.Equals("/v1/chat/completions", StringComparison.OrdinalIgnoreCase) && !IncludesUsage(body))
        {
            if (body["stream_options"] is not JsonObject options)
            {
                options = [];
                body["stream_options"] = options;
            }
            options["include_usage"] = true;

            var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
            request.Body = new MemoryStream(bytes);
            request.ContentLength = bytes.Length;
            injected = true;
        }

        return new ModelRequest(model, stream, injected);
    }

    private static bool IncludesUsage(JsonObject body) =>
        body["stream_options"]?["include_usage"] is JsonValue v && v.TryGetValue<bool>(out var on) && on;
}
