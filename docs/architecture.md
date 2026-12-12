# Architecture

One stateless container sits between agents and the two things they call: model endpoints (Azure OpenAI first) and MCP tool servers. It fails closed: a call that is not authenticated, allowed and logged never reaches Azure or a tool.

```mermaid
flowchart LR
    A[Agent / app<br/>OpenAI SDK] -->|Bearer token| P
    M[MCP client] -->|Bearer token| P
    subgraph P[Ledgergate]
        direction TB
        P1[1. Validate Entra ID token] --> P2[2. Evaluate policy]
        P2 --> P3[3. Detect and redact PII]
        P3 --> P4[4. Write audit event]
    end
    P -->|allowed calls only| O[Azure OpenAI]
    P -->|allowed tools only| T[MCP tool servers]
    P4 --> L[(Hash-chained log<br/>immutable storage)]
    L --> S[Sentinel / SIEM]
    K[Key Vault<br/>checkpoint key] -.-> P4
```

## Request flow

1. **Identity.** Validate the Entra ID access token (user or workload identity). Record `oid`, `appid` and groups. Reject anonymous calls.
2. **Policy.** Evaluate the YAML policy for this path, identity and use case. Deny by default. Record the decision and the rule id.
3. **PII.** Run detectors on the request. Per route: log-only, mask or block. Record redaction counts.
4. **Audit.** Write the event before forwarding, then a linked outcome event when the response returns, so a crash mid-call still leaves a record.
5. **Forward.** YARP forwards to Azure OpenAI (managed identity by default) or the MCP server. Streaming responses pass through without buffering.

## Model path

Apps use the standard OpenAI SDK with the base URL set to `http(s)://ledgergate/v1`. Ledgergate forwards each known route to the same path under the resource's Azure OpenAI v1 API (`https://RESOURCE.openai.azure.com/openai/v1/...`), so the model name in the request is the Azure deployment name. Ledgergate drops any credential the caller sent (`Authorization`, `api-key`, `Ocp-Apim-Subscription-Key`) and adds its own Azure OpenAI key, so apps never hold the key.

The key comes from one of two places, never both:

- `Ledgergate:Upstream:ApiKey`, set as an environment variable (`Ledgergate__Upstream__ApiKey`) for local use.
- `Ledgergate:Upstream:ApiKeySecretUri`, a Key Vault secret such as `https://my-vault.vault.azure.net/secrets/aoai-key`, read with the gateway's managed identity (`DefaultAzureCredential`). It is read at startup, so a wrong URI or missing permission stops the gateway, then cached and re-read every `ApiKeyRefreshMinutes` (default 10) so a rotated key is picked up without a restart. If a re-read fails, the last good key keeps working.

Managed identity straight to Azure OpenAI, with no key at all, is planned. Upstream errors (4xx and 5xx) pass through unchanged.

Streaming responses (`stream: true`) are passed on chunk by chunk as Azure sends them, with nothing buffered in Ledgergate. If the caller disconnects, Ledgergate cancels the upstream call, so an abandoned stream stops using tokens, and the call is still audited.

| Route | Forwarded to |
|-------|--------------|
| `POST /v1/chat/completions` | `{endpoint}/openai/v1/chat/completions` |
| `POST /v1/responses` | `{endpoint}/openai/v1/responses` |
| `GET`, `POST`, `DELETE /v1/responses/{id}/...` | `{endpoint}/openai/v1/responses/{id}/...` (retrieve, cancel, delete, input items) |
| `POST /v1/embeddings` | `{endpoint}/openai/v1/embeddings` |

Any other path or method gets a 404 from Ledgergate itself, in the OpenAI error shape (`code: route_not_found`), and is never forwarded. It is still audited, so probing shows up in the log.

### Token counts

Every audit event records `promptTokens` and `completionTokens` from the usage Azure reports (input and output tokens for the Responses API; prompt tokens only for embeddings). Ledgergate reads them without holding the response up: JSON responses pass through untouched and a copy is parsed at the end; streamed responses pass through one complete event at a time.

For a streamed chat call, Azure only reports usage when the request sets `stream_options.include_usage`. If the caller didn't set it, Ledgergate sets it on the forwarded request and removes the extra usage-only chunk from the stream, so the caller sees exactly the stream it asked for. Ledgergate also asks Azure for uncompressed responses so it can read them, so responses are not compressed on the way back to the caller either.

## Projects

| Project | Role |
|---------|------|
| `src/Ledgergate.Gateway` | ASP.NET Core host, YARP routes, middleware pipeline |
| `src/Ledgergate.Core` | Audit event, hash chain, policy and PII interfaces. No ASP.NET dependency, so the CLI and tests use it directly |
| `src/Ledgergate.Cli` | `ledgergate verify` and future operator commands |
| `tests/` | Unit and integration tests |

## Extension points

`IPolicyEngine`, `IPiiDetector` and `IAuditSink` are the plugin seams. Open Policy Agent, Presidio or Azure AI Language PII, and Azure Confidential Ledger checkpoints can plug in later without changing the gateway.

Decisions are recorded in [docs/adr](adr/).
