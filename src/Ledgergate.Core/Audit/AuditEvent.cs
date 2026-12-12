namespace Ledgergate.Core.Audit;

/// <summary>
/// One structured record per proxied call. This is the unit an assessor reads.
/// Field names are part of the public schema (docs/audit-event.schema.json): change them only with a schema version bump.
/// </summary>
public sealed record AuditEvent
{
    public required string EventId { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public int SchemaVersion { get; init; } = 1;

    /// <summary>"model" for Azure OpenAI calls, "mcp" for MCP tool calls.</summary>
    public required string Path { get; init; }
    public required string Route { get; init; }

    // Who
    public string? SubjectObjectId { get; init; }
    public string? ClientAppId { get; init; }
    public IReadOnlyList<string> Groups { get; init; } = [];
    public string? UseCaseId { get; init; }

    // What
    public string? Model { get; init; }
    public string? McpServer { get; init; }
    public string? Tool { get; init; }

    // Decision and outcome
    public required string Decision { get; init; }
    public string? RuleId { get; init; }
    public int? StatusCode { get; init; }
    public long? LatencyMs { get; init; }
    public int? PromptTokens { get; init; }
    public int? CompletionTokens { get; init; }
    public IReadOnlyDictionary<string, int> RedactionCounts { get; init; } = new Dictionary<string, int>();

    /// <summary>Pointer to the stored request/response bodies, when body capture is on for the route.</summary>
    public string? BodyRef { get; init; }
}
