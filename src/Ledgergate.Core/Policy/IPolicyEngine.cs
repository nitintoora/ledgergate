namespace Ledgergate.Core.Policy;

/// <summary>What the policy engine sees for one call. Built by the gateway from the token and the request.</summary>
public sealed record PolicyRequest(
    string Path,
    string Route,
    string? SubjectObjectId,
    string? ClientAppId,
    IReadOnlyList<string> Groups,
    string? UseCaseId,
    string? Model,
    int? MaxTokens,
    string? McpServer,
    string? Tool);

public enum PolicyEffect { Allow, Deny }

public sealed record PolicyDecision(PolicyEffect Effect, string RuleId, string? Reason = null)
{
    /// <summary>Deny by default: used when no rule matches.</summary>
    public static PolicyDecision DefaultDeny { get; } = new(PolicyEffect.Deny, "default-deny", "no rule allows this call");
}

/// <summary>
/// Evaluates one call against the loaded policy. v0.1 ships a YAML engine (Weekend 2);
/// Open Policy Agent can plug in later behind the same interface.
/// </summary>
public interface IPolicyEngine
{
    PolicyDecision Evaluate(PolicyRequest request);
}
