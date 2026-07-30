# ADR-0001: Modular monorepo and deployment boundaries

- Status: accepted
- Date: 2026-07-17

## Context

Switchyard combines TypeScript user-facing applications/SDKs with .NET control,
evaluation, and worker workloads. Contracts and the primary demo must evolve
together, while deployables need independent build and scale boundaries.

## Decision

Use a pnpm workspace for TypeScript applications/packages and a .NET solution for
API/worker/tests in one repository. Keep management and evaluation as separate API
modules and routes but one initial deployable. Use generated OpenAPI artifacts for
cross-runtime DTOs. Orchestration scripts may coordinate both ecosystems without
hiding their native build/test commands.

## Consequences

Atomic changes and contract tests are straightforward, but CI caching and version
policy span two toolchains. Module-boundary checks are required to prevent a
monolith with accidental application-to-application imports. Evaluation can be
split later if measured scaling or isolation warrants the operational cost.
