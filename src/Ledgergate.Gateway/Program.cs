using Ledgergate.Core.Audit;
using Ledgergate.Gateway;
using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IAuditSink, StdoutAuditSink>();
builder.Services
    .AddOptions<UpstreamOptions>()
    .Bind(builder.Configuration.GetSection(UpstreamOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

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

app.Run();

public partial class Program;
