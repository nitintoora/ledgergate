namespace Ledgergate.Core.Audit;

/// <summary>
/// Where audit events go. The proxy writes the event before forwarding a call and updates it with the outcome,
/// so a crash mid-call still leaves a record. Implementations: stdout (Weekend 1), hash-chained file (Weekend 4).
/// </summary>
public interface IAuditSink
{
    ValueTask WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default);
}
