# Contributing

Thanks for helping. This project aims to stay small, readable and easy for a security team to review, so the bar for new features is "an assessor or operator needs it", not "it would be nice".

## Before you start

- For anything bigger than a typo, open an issue first so we can agree on the approach.
- Check the [roadmap](docs/roadmap.md): items outside the current milestone may wait.

## Development setup

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet build
dotnet test
dotnet run --project src/Ledgergate.Gateway
```

## Pull requests

- One change per pull request, with tests.
- `dotnet build` must pass with zero warnings (warnings are errors) and `dotnet test` must pass.
- Changes to the audit event shape need a schema version bump in `docs/audit-event.schema.json` and a note in the changelog.
- Anything touching authentication, policy evaluation, redaction or the hash chain needs a test that shows the failure case, not only the happy path.

## Developer Certificate of Origin (DCO)

Every commit must be signed off, which certifies that you wrote the change or have the right to submit it under the project's licence ([developercertificate.org](https://developercertificate.org/)).

```bash
git commit -s -m "Add ABN checksum detector"
```

This adds a `Signed-off-by: Your Name <you@example.com>` line. Pull requests with unsigned commits cannot be merged.

## Licence

By contributing, you agree that your contributions are licensed under the Apache License 2.0.
