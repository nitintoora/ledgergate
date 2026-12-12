# ADR 0001: .NET 10 with YARP

Status: accepted (2026-12-12)

## Context

The proxy must validate Entra ID tokens, stream responses without buffering, and be easy for government platform teams to review and run. Go is the usual choice for gateways (small image, single binary).

## Decision

Build on .NET 10 (LTS) with YARP as the reverse-proxy engine.

## Consequences

- Microsoft.Identity.Web handles Entra token validation, including workload identity.
- YARP gives streaming, routing and health checks out of the box.
- The image is larger than a Go binary; acceptable for a single stateless container.
- Agency teams on the Microsoft stack can read and extend the code.
