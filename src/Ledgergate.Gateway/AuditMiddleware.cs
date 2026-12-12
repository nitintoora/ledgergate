using System.Diagnostics;
using Ledgergate.Core.Audit;

namespace Ledgergate.Gateway;

/// <summary>
/// The per-call audit step. Milestone 1: one event per call with route, model, status and latency.
/// Milestone 2 adds identity and the policy decision; milestone 4 moves the write before forwarding and
/// switches the sink to the hash-chained log.
/// </summary>
public sealed class AuditMiddleware(RequestDelegate next, IAuditSink sink)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/healthz"))
        {
            await next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        var request = await ModelRequest.ReadAsync(context.Request, context.RequestAborted);

        await next(context);

        await sink.WriteAsync(new AuditEvent
        {
            EventId = Guid.CreateVersion7().ToString(),
            Timestamp = DateTimeOffset.UtcNow,
            Path = context.Request.Path.StartsWithSegments("/mcp") ? "mcp" : "model",
            Route = context.Request.Path.Value ?? "/",
            Model = request.Model,
            Decision = "unchecked", // Milestone 2: real policy decision and rule id
            StatusCode = context.Response.StatusCode,
            LatencyMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
        }, CancellationToken.None); // a caller that disconnects mid-stream is still recorded
    }
}
