using Ledgergate.Core.Audit;
using Ledgergate.Gateway;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IAuditSink, StdoutAuditSink>();
builder.Services
    .AddOptions<UpstreamOptions>()
    .Bind(builder.Configuration.GetSection(UpstreamOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<UpstreamOptions>, UpstreamOptionsValidator>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISecretSource, KeyVaultSecretSource>();
builder.Services.AddSingleton<IUpstreamKeyProvider, UpstreamKeyProvider>();
builder.Services.AddHostedService<UpstreamKeyWarmup>();

builder.Services.AddSingleton<IProxyConfigProvider, ModelProxyConfigProvider>();
builder.Services
    .AddReverseProxy()
    .AddUpstreamCredential();

// Milestone 2: Microsoft.Identity.Web token validation; reject anonymous calls.
// Milestone 2: YAML policy engine; deny by default.
// Milestone 3: MCP Streamable HTTP route and tool allow-lists.
// Milestone 4: PII detectors and the hash-chained audit sink.

var app = builder.Build();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.UseMiddleware<AuditMiddleware>();
app.MapReverseProxy();

// Anything Ledgergate does not forward gets a 404 in the OpenAI error shape. The audit middleware still records it.
app.MapFallback((HttpContext context) => Results.Json(
    new
    {
        error = new
        {
            message = $"Ledgergate does not forward {context.Request.Method} {context.Request.Path}.",
            type = "invalid_request_error",
            code = "route_not_found",
        },
    },
    statusCode: StatusCodes.Status404NotFound));

app.Run();

public partial class Program;
