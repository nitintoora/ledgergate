# ADR 0002: Audit log format

Status: accepted (2026-12-12)

## Context

ISM controls ask for central logging, protection from change or deletion, and who/what/when per event. Assessors need to verify integrity offline, without trusting the proxy.

## Decision

- JSON Lines, one event per line, schema in `audit-event.schema.json`.
- Each line carries `seq`, `prev` (hash of the previous line), `payload` and `hash`, where `hash = SHA-256("seq|prev|payload")`.
- Periodic signed checkpoints over the latest hash, with the key held in Key Vault. The signature algorithm (Ed25519 through a vetted library, or ECDSA P-256 built into .NET) is settled in milestone M4.
- `ledgergate verify` checks the chain and the checkpoints.
- Files go to immutable (WORM) storage and are forwarded to a SIEM.

## Consequences

Editing, removing or reordering a line breaks every hash after it. Truncating the tail is caught by comparing against the latest signed checkpoint, which is why checkpoints are part of v0.1.
