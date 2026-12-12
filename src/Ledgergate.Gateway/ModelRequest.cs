using System.Text.Json;

namespace Ledgergate.Gateway;

/// <summary>What Ledgergate reads from an OpenAI-style request body before forwarding it.</summary>
public sealed record ModelRequest(string? Model)
{
    public static ModelRequest None { get; } = new(Model: null);

    /// <summary>
    /// Reads the JSON body without consuming it: the body is buffered and rewound so YARP forwards it unchanged.
    /// A body that is not JSON is forwarded as is and Azure answers it.
    /// </summary>
    public static async Task<ModelRequest> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!HttpMethods.IsPost(request.Method) || request.HasJsonContentType() is false)
        {
            return None;
        }

        request.EnableBuffering();
        try
        {
            using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return None;
            }

            var model = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            return new ModelRequest(model);
        }
        catch (JsonException)
        {
            return None;
        }
        finally
        {
            request.Body.Position = 0;
        }
    }
}
