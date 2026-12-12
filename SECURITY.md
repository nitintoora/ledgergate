# Security policy

This project sits in the path of every model and tool call an agent makes, so security reports get priority.

## Supported versions

Until v1.0, only the latest minor release gets fixes.

| Version | Supported |
|---------|-----------|
| latest 0.x | Yes |
| older | No |

## Reporting a vulnerability

Please do not open a public issue. Report privately through GitHub's **Report a vulnerability** button on the Security tab of this repository (private vulnerability reporting).

Include what you found, how to reproduce it, and the impact you expect. You can expect an acknowledgement within 5 business days and a plan within 14. Fixes are released with a GitHub security advisory, and reporters are credited unless they ask not to be.

## In scope

- Bypassing authentication, policy checks or tool allow-lists
- Altering or removing audit events without `ledgergate verify` detecting it
- PII leaking past a route set to `mask` or `block`
- Secrets or tokens written to logs

## Hardening notes for operators

- Run fail-closed (the default). Fail-open is for testing only.
- Keep the checkpoint signing key in Key Vault or an HSM, never in the container.
- Store audit logs in immutable (WORM) storage and ship them to your SIEM.
- Body capture stores prompts and responses: turn it on per route only where your records policy needs it.
