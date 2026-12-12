# Roadmap

v0.1 is six features in five milestones, each ending with something that runs. Anything outside this list waits until a user asks for it. Detailed issues and acceptance criteria live in the GitHub milestones.

| Milestone | Goal | Demo at the end |
|-----------|------|-----------------|
| **M1 Skeleton** | OpenAI-compatible pass-through to Azure OpenAI with streaming; one audit event per call to stdout | The OpenAI SDK works unchanged through the proxy |
| **M2 Identity and policy** | Entra ID token validation; YAML policy for models and token caps; deny by default; decision and rule id on every event | A call without a token, or for a disallowed model, is refused with a clear error and logged |
| **M3 MCP path** | MCP Streamable HTTP proxy; tool allow-lists per group and use case; one policy engine for both paths | An MCP client sees only allowed tools, and a blocked `tools/call` returns a clear error |
| **M4 Audit and PII** | Hash-chained log, signed checkpoints, `verify` CLI; AU identifier detectors with mask, block and log-only | Editing one log line makes `verify` fail; a TFN in a prompt is masked |
| **M5 Ship v0.1** | Docker image, Helm chart, Bicep sample, 10-minute quickstart, threat model, demo video | Tagged v0.1.0 release |

## After v0.1

- Other model providers and A2A
- On-behalf-of to downstream tools
- Rate and spend budgets, human approval for high-risk tools
- Presidio or Azure AI Language PII plugins, response-side redaction
- OpenTelemetry traces and a Sentinel workbook
- Checkpoint anchoring to Azure immutable Blob or a transparency log

## Not planned for v0.1

A UI, semantic caching, multi-region load balancing, prompt-injection detection beyond a hook, multi-tenant SaaS.
