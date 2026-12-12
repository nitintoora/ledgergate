# Ledgergate

> Status: pre-alpha, building towards v0.1.

A small, self-hosted proxy that sits between AI agents and the things they call (Azure OpenAI and MCP tool servers) and turns every call into evidence: **who** asked, under **which policy**, **what** left the boundary, and **what came back**, in a log an assessor can verify offline.

Built for platform and security teams in government and regulated industries who run agents on Azure OpenAI or wire up MCP tools, and who have to show an assessor that AI use is governed.

## Why

Organisations are asked to adopt AI and to prove it is governed. Today that proof usually lives in a spreadsheet, not in the traffic. Existing AI gateways are good at routing, cost and guardrails, but a verifiable audit trail tied to a named identity, across both model calls and MCP tool calls, is usually missing from their free tiers or not there at all.

This proxy focuses on that one job.

## Features (v0.1)

| # | Feature | What it does | Status |
|---|---------|--------------|--------|
| 1 | Pass-through proxy | OpenAI-compatible endpoint in front of Azure OpenAI (chat, responses, embeddings, streaming); MCP Streamable HTTP proxy for `tools/list` and `tools/call` | Model path done (M1); MCP planned (M3) |
| 2 | Identity attribution | Validates Entra ID access tokens (user and workload identity), records `oid`, `appid` and groups, rejects anonymous calls | Planned (M2) |
| 3 | Policy checks | Declarative YAML rules per call: allowed models, max tokens, allowed MCP servers and tools per group or use case, classification ceiling per route, deny by default | Planned (M2, M3) |
| 4 | PII redaction | Regex and checksum detectors for Australian identifiers (TFN, Medicare, ABN, driver licence formats), emails and phones; mask, block or log-only per route | Planned (M4) |
| 5 | Request and response logging | One structured event per call: who, use case, route, model or tool, decision and rule id, tokens, latency, redaction counts; bodies optional and stored separately | Skeleton |
| 6 | Tamper-evident audit log | Hash-chained JSON Lines, periodic signed checkpoints, and a `verify` CLI that proves nothing was altered or removed | Hash chain and `verify` done; checkpoints planned (M4) |

**Done for v0.1 means:** an agent using the standard OpenAI SDK and an MCP client both work unchanged through the proxy, every call shows up in the log with a named person, a blocked tool call returns a clear error, and `verify` fails if one line of the log is edited.

## How it works

```mermaid
flowchart LR
    A[Agent / app] --> P1
    M[MCP client] --> P1
    subgraph Proxy
        P1[Validate Entra ID token] --> P2[Evaluate policy] --> P3[Detect and redact PII] --> P4[Write audit event]
    end
    P4 --> O[Azure OpenAI]
    P4 --> T[MCP tool servers]
    P4 --> L[(Hash-chained log)]
```

One stateless container. It fails closed: a call that is not authenticated, allowed and logged never reaches a model or a tool. The audit event is written before the call is forwarded, so a crash mid-call still leaves a record. See [docs/architecture.md](docs/architecture.md).

**Tech:** .NET 10 and [YARP](https://github.com/dotnet/yarp), Microsoft.Identity.Web for Entra ID, YAML policy evaluated in-process, SHA-256 hash chain with signed checkpoints, Azure Blob immutable storage and Sentinel as the reference deployment. Policy, PII detection and audit storage sit behind interfaces so other engines can plug in.

## Where it helps with compliance

The proxy produces evidence; it does not make a system compliant on its own. Controls it is designed to support include:

- **ISM system monitoring** (Australian Signals Directorate): central logging, logs protected from change or deletion, who/what/when per event, long retention
- **ASD guidance on AI**: logging prompts, outputs and tool use; approving AI tools before they touch data; least privilege for agents
- **Australian Government AI policy**: tagging every call to a registered use case and accountable owner
- **State guidance** such as the Victorian Government's generative AI guideline: approved tools only, and inputs no higher than a tool's protective marking

Check each requirement at its source before relying on it.

## Quickstart (current skeleton)

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet build
dotnet test

# Point Ledgergate at your Azure OpenAI resource. It calls the resource's v1 API (/openai/v1/...).
export Ledgergate__Upstream__Endpoint=https://YOUR-RESOURCE.openai.azure.com/
export Ledgergate__Upstream__ApiKey=YOUR-AZURE-OPENAI-KEY
# or keep the key in Key Vault, read with the gateway's managed identity:
# export Ledgergate__Upstream__ApiKeySecretUri=https://YOUR-VAULT.vault.azure.net/secrets/aoai-key
dotnet run --project src/Ledgergate.Gateway --urls http://localhost:8080
curl http://localhost:8080/healthz

# Verify an audit log
dotnet run --project src/Ledgergate.Cli -- verify path/to/audit.jsonl
```

Then change only the base URL in your app. The model name is your Azure deployment name, and the key the app sends is dropped by Ledgergate (it sends its own key upstream):

```python
from openai import OpenAI

client = OpenAI(base_url="http://localhost:8080/v1", api_key="unused")
client.chat.completions.create(model="YOUR-DEPLOYMENT", messages=[{"role": "user", "content": "Hello"}])
```

Each call prints one audit event as a JSON line on stdout.

**Try it without Azure:** `./samples/demo.sh` starts a mock Azure OpenAI and Ledgergate, runs the [Python sample](samples/python/) (a chat call, a streamed call and an embedding), and prints the audit event for each call.

The full 10-minute quickstart (Docker, Entra app registration, first policy) arrives with v0.1.

## Repository layout

```
src/
  Ledgergate.Gateway/   ASP.NET Core host, YARP routes, audit middleware
  Ledgergate.Core/      Audit event, hash chain, policy and PII interfaces
  Ledgergate.Cli/       ledgergate verify
tests/
  Ledgergate.Core.Tests/
  Ledgergate.Gateway.Tests/  End-to-end tests through the gateway with the OpenAI SDK
tools/
  MockAzureOpenAI/      Stand-in for the Azure OpenAI v1 API, for tests and local demos
samples/python/         OpenAI Python SDK sample, and samples/demo.sh to run it end to end
policies/examples/      Example deny-by-default policy
deploy/                 Dockerfile, Helm chart and Bicep sample (M5)
docs/                   Architecture, ADRs, audit event schema, threat model, roadmap
```

## Roadmap

Five milestones to v0.1: skeleton, identity and policy, MCP path, audit and PII, ship. See [docs/roadmap.md](docs/roadmap.md).

## Contributing

Issues and pull requests are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md); commits need a DCO sign-off (`git commit -s`). This project follows the [Contributor Covenant](CODE_OF_CONDUCT.md).

## Security

Please report vulnerabilities privately. See [SECURITY.md](SECURITY.md).

## Licence

Apache License 2.0. Copyright 2026 Nitin Toora. See [LICENSE](LICENSE) and [NOTICE](NOTICE).

This is an independent personal project. It is not affiliated with or endorsed by any employer or government agency.
