# ADR-0002: Shared-schema tenant isolation

- Status: accepted
- Date: 2026-07-17

## Context

The portfolio scope needs strong organization isolation without the operational
cost of a database per tenant. Most domain records are naturally organization,
project, or environment scoped.

## Decision

Use one PostgreSQL schema with explicit organization ownership and a mandatory
tenant context in application query/command services. Resolve resources using
tenant-qualified queries, enforce relationship and uniqueness constraints, and
namespace every cache key/event. Central authorization evaluates current
membership and role in the backend. Add systematic negative integration tests.

PostgreSQL row-level security is deferred, not rejected. Phase 1 will evaluate it
as defense in depth after connection pooling, migrations, worker access, and test
setup are concrete.

## Consequences

The model is simple to operate and query, but a missing scope is dangerous.
Repository APIs, code review checks, integration tests, and telemetry therefore
make tenant scope visible. Foreign-tenant resource lookups use a not-found response
to avoid identifier disclosure.
