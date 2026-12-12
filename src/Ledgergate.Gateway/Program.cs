using Ledgergate.Core.Audit;
using Ledgergate.Gateway;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IAuditSink, StdoutAuditSink>();
builder.Services
    .AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

// TODO(Weekend 2): Microsoft.Identity.Web token validation; reject anonymous calls.
// TODO(Weekend 2): YAML policy engine; deny by default.
// TODO(Weekend 3): MCP Streamable HTTP route and tool allow-lists.
// TODO(Weekend 4): PII detectors and the hash-chained audit sink.

var app = builder.Build();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.UseMiddleware<AuditMiddleware>();
app.MapReverseProxy();

app.Run();

public partial class Program;
