# Switchyard v0.1.0 portfolio release

Release date: 2026-07-20

This release completes the eight planned phases: multi-tenant authentication/RBAC,
typed flags, deterministic evaluation, Node/React SDKs, live demo-store, durable
rollouts/rollback, OpenTelemetry observability, hardening and release packaging.

## Verification snapshot

- 23 PostgreSQL-backed .NET tests;
- Node/React/OpenFeature unit and contract suites;
- 4 Chromium/Firefox Playwright scenarios with Axe serious/critical gate;
- fresh-volume rehearsal: 500 evaluations, 0 failures, p95 28.8 ms, 1,605 req/s;
- verified backup and same-archive restore with healthy API/worker restart;
- strict TypeScript, lint, Release builds, npm/NuGet audits and image builds.

These performance numbers describe one local run, not a production capacity claim.
GitHub-hosted workflows are committed but cannot be reported as executed until the
repository is pushed to a remote.

## Known limitations

See the README roadmap/limitations. In particular: process-local snapshots, no formal
OpenFeature conformance, application-level rather than PostgreSQL RLS tenancy, local file
email, and no managed production deployment are deliberate v0.1 boundaries.
