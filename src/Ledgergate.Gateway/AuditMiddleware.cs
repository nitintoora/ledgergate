using System.Diagnostics;
using Ledgergate.Core.Audit;

namespace Ledgergate.Gateway;

/// <summary>
/// Skeleton for the per-call audit step. Weekend 1: one event per call with route, status and latency.
/// Weekend 2 adds identity and the policy decision; Weekend 4 moves the write before forwarding and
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
        await next(context);

        await sink.WriteAsync(new AuditEvent
        {
            EventId = Guid.CreateVersion7().ToString(),
            Timestamp = DateTimeOffset.UtcNow,
            Path = context.Request.Path.StartsWithSegments("/mcp") ? "mcp" : "model",
            Route = context.Request.Path.Value ?? "/",
            Decision = "unchecked", // TODO(Weekend 2): real policy decision and rule id
            StatusCode = context.Response.StatusCode,
            LatencyMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
        }, context.RequestAborted);
    }
}
