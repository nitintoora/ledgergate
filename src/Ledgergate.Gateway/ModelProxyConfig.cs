using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace Ledgergate.Gateway;

/// <summary>
/// The model routes Ledgergate exposes. Clients use the standard OpenAI SDK with the base URL set to
/// <c>http(s)://ledgergate/v1</c>; each route is forwarded to the same path under the resource's
/// Azure OpenAI v1 API (<c>{endpoint}/openai/v1/...</c>).
/// </summary>
public static class ModelRoutes
{
    public const string ClusterId = "azure-openai";

    /// <summary>OpenAI API paths that Ledgergate forwards. Anything else gets a 404 from Ledgergate itself.</summary>
    public static IReadOnlyList<(string RouteId, string Path, string[] Methods)> All { get; } =
    [
        ("chat-completions", "/v1/chat/completions", ["POST"]),
        ("responses", "/v1/responses", ["POST"]),
        // Retrieve, delete, cancel and list input items for a stored response
        ("responses-by-id", "/v1/responses/{**rest}", ["GET", "POST", "DELETE"]),
        ("embeddings", "/v1/embeddings", ["POST"]),
    ];
}

/// <summary>Builds the YARP routes and cluster from <see cref="UpstreamOptions"/> rather than from a hand-written config file.</summary>
public sealed class ModelProxyConfigProvider(IOptions<UpstreamOptions> upstream) : IProxyConfigProvider
{
    private readonly Lazy<IProxyConfig> _config = new(() => new StaticProxyConfig(upstream.Value));

    public IProxyConfig GetConfig() => _config.Value;

    private sealed class StaticProxyConfig : IProxyConfig
    {
        public StaticProxyConfig(UpstreamOptions upstream)
        {
            Routes = [.. ModelRoutes.All.Select(r => new RouteConfig
            {
                RouteId = r.RouteId,
                ClusterId = ModelRoutes.ClusterId,
                Match = new RouteMatch { Path = r.Path, Methods = r.Methods },
                // /v1/chat/completions -> /openai/v1/chat/completions on the Azure resource
                Transforms = [new Dictionary<string, string> { ["PathPrefix"] = "/openai" }],
            })];

            Clusters =
            [
                new ClusterConfig
                {
                    ClusterId = ModelRoutes.ClusterId,
                    Destinations = new Dictionary<string, DestinationConfig>
                    {
                        ["primary"] = new() { Address = upstream.Endpoint!.ToString() },
                    },
                },
            ];
        }

        public IReadOnlyList<RouteConfig> Routes { get; }

        public IReadOnlyList<ClusterConfig> Clusters { get; }

        public IChangeToken ChangeToken { get; } = new CancellationChangeToken(CancellationToken.None);
    }
}

public static class UpstreamCredentialTransform
{
    /// <summary>Request headers that carry a caller's credential. None of them is forwarded upstream.</summary>
    public static IReadOnlyList<string> CallerCredentialHeaders { get; } = ["Authorization", "api-key", "Ocp-Apim-Subscription-Key"];

    /// <summary>
    /// Replaces whatever credential the caller sent with Ledgergate's own Azure OpenAI key.
    /// The OpenAI SDK always sends <c>Authorization: Bearer ...</c>; Azure must not see it, and a caller
    /// that sends its own Azure key must not get it used.
    /// </summary>
    public static IReverseProxyBuilder AddUpstreamCredential(this IReverseProxyBuilder builder) =>
        builder.AddTransforms(context =>
        {
            if (context.Route.ClusterId != ModelRoutes.ClusterId)
            {
                return;
            }

            var keys = context.Services.GetRequiredService<IUpstreamKeyProvider>();
            context.AddRequestTransform(async transform =>
            {
                var headers = transform.ProxyRequest.Headers;
                foreach (var header in CallerCredentialHeaders)
                {
                    headers.Remove(header);
                }
                headers.TryAddWithoutValidation("api-key", await keys.GetKeyAsync(transform.HttpContext.RequestAborted));

                // Ask Azure for an uncompressed response so Ledgergate can read token usage from it.
                headers.AcceptEncoding.Clear();
            });
        });
}
