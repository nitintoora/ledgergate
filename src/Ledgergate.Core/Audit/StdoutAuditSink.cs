using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgergate.Core.Audit;

/// <summary>Weekend 1 sink: one compact JSON line per event on stdout, for container log collection.</summary>
public sealed class StdoutAuditSink : IAuditSink
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly TextWriter _out;
    private readonly Lock _gate = new();

    public StdoutAuditSink(TextWriter? output = null) => _out = output ?? Console.Out;

    public ValueTask WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        var line = JsonSerializer.Serialize(auditEvent, Options);
        lock (_gate)
        {
            _out.WriteLine(line);
        }
        return ValueTask.CompletedTask;
    }
}
