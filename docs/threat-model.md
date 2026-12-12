# Threat model

Draft. Completed in milestone M5 before v0.1 is tagged.

## Assets

- Prompts, responses and tool arguments (may hold personal or classified information)
- Audit log and its checkpoint signing key
- Upstream credentials (Azure OpenAI, MCP servers)
- Policy file

## Initial threats (STRIDE)

| Threat | Example | Planned control |
|--------|---------|-----------------|
| Spoofing | Caller forges identity | Entra token validation, audience and issuer checks, no anonymous calls |
| Tampering | Admin edits or deletes audit lines | Hash chain, signed checkpoints, WORM storage, SIEM copy |
| Repudiation | User denies making a call | `oid` and use case on every event, verifiable log |
| Information disclosure | PII sent to a model, or prompts stored in logs | Redaction modes, bodies off by default, classification ceiling per route |
| Information disclosure | Azure OpenAI key leaks to callers or logs | Key held only by the gateway (environment variable or Key Vault reference), caller credential headers stripped, test that fails if the key appears in any response, log line or audit event (M1) |
| Denial of service | Proxy down blocks all AI use | Stateless replicas, health checks, documented fail-open for non-production |
| Elevation of privilege | Agent calls a tool it should not | Tool allow-lists per group and use case, deny by default |
