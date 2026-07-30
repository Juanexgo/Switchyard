# Architecture

## Goals and boundaries

Switchyard has two workloads with different failure and latency profiles:

1. the **control plane** manages users, tenants, projects, flags, versions,
   rollouts, keys, and audits;
2. the **data plane** authenticates SDK keys and evaluates a published,
   environment-scoped configuration with minimal dependencies.

Analytics is asynchronous. An unavailable analytics sink must not make a valid
evaluation fail. Administrative consistency favors correctness and an auditable
transaction over low write latency.

## Target logical topology

```mermaid
flowchart LR
  Browser["Dashboard browser"] --> Web["Next.js web"]
  Web --> API["ASP.NET Core API"]
  GitHub["GitHub App API + signed webhooks"] <--> API
  Demo["Demo store browser"] --> NodeSDK["React SDK"]
  NodeSDK --> DemoGateway["Same-origin evaluation gateway"]
  DemoGateway -->|server-held environment key| Eval["Evaluation endpoints + SSE"]
  PythonSDK["Python services"] --> Eval
  Eval --> Cache["Redis published config cache"]
  API --> DB[(PostgreSQL)]
  API --> Cache
  API --> Outbox["Transactional outbox"]
  Eval --> Buffer["Bounded evaluation buffer"]
  Worker[".NET worker"] --> DB
  Worker --> Cache
  Worker --> Buffer
  Outbox --> Worker
  Buffer --> Worker
  Worker --> Telemetry["OTel / metrics pipeline"]
  API --> Telemetry
  Eval --> Telemetry
```

Initially, management and evaluation endpoints may ship in one deployable API,
but they remain separate modules, policies, routes, metrics, and load-test
targets. This preserves a future split without premature distributed-system
cost.

Evaluation configuration is cached inside each API process. Management commits
invalidate the serving process immediately and write a transactional outbox row.
The worker publishes configuration invalidations to Redis; every API replica
evicts the affected environment and emits authenticated SSE. Polling repairs
missed or duplicate hints.

## Core flows

### Management mutation

The API authenticates the session, resolves active organization membership,
authorizes the action, validates the command, and commits the aggregate change,
immutable `FlagVersion`, `AuditEvent`, and outbox message in one PostgreSQL
transaction. The API invalidates its local configuration entry after commit. The
worker locks the pending outbox row, publishes its environment through Redis,
and marks it processed only after publication succeeds; failure rolls back the
claim so a later cycle retries it.

### Evaluation

The SDK sends an environment API key and normalized user context. The API hashes
the presented key, resolves its active environment, loads the versioned snapshot
from a bounded in-process cache, evaluates ordered rules, and returns value,
variant, reason, and version. Evaluation events enter a bounded asynchronous
buffer; overload behavior is measured dropping/aggregation, never unbounded
memory growth or request failure.

The public demo store uses the React SDK through two narrow same-origin Next.js
routes. Its server injects the environment key when proxying evaluation and SSE,
so the browser bundle never receives that credential. The public gateway is not
an authorization boundary: it exposes only the same read-only demo evaluation
capability, applies a 32 KiB request bound, and remains covered by the upstream
environment-key rate limit.

### Scheduled rollout

PostgreSQL stores rollout state, revision, and next transition. Workers claim due
rows with `FOR UPDATE SKIP LOCKED`, then update state and create a normal flag
version, audit event, and publication outbox row in one transaction. A missed
gradual schedule applies one step and schedules the next from processing time;
no in-process timer is the source of truth.

### GitHub repository connection

An owner or admin starts a GitHub App installation with a cryptographically
random, hashed, ten-minute state bound to the current user and organization.
The callback exchanges GitHub's authorization code only on the API. Before an
installation is stored, the API uses the temporary user token to prove that the
GitHub user can access that installation; it then generates a short-lived app
JWT and installation token to synchronize repository metadata.

Provider tokens are never persisted or returned to the browser. Repository
mapping queries require the repository and destination project to share the
same `OrganizationId`. Webhooks enter through a CSRF-independent endpoint
because they authenticate with HMAC-SHA256 instead of the browser session;
delivery IDs are unique and accepted events append bounded audit evidence.
Phase 23 deliberately requests metadata only. Source-content scanning, checks
and pull-request writes require a later permission review.

## Data ownership and isolation

PostgreSQL is the system of record. Tenant-owned rows carry `OrganizationId`
directly or are reachable through a required parent whose tenant is verified.
Application query services require a tenant context; repositories do not expose
unscoped list/get methods to request handlers. Mutation lookups use both resource
ID and organization ID and return the same not-found shape for foreign resources.

Redis invalidation messages include the environment ID and configuration version.
Session and SDK-key namespaces remain separate. Events carry tenant and
environment IDs but telemetry attributes must avoid raw emails, targeting keys,
API keys, or unbounded custom values.

Database constraints and foreign keys backstop application checks. Tenant-qualified
application queries are covered by negative tests; PostgreSQL row-level security is
recorded as residual defense in depth in `docs/threat-model.md`.

## Security invariants

- Passwords use the supported ASP.NET Core password hasher; no reversible storage.
- Browser sessions are server-side, revocable, rotated on authentication, and
  referenced by `HttpOnly`, `Secure` (outside local HTTP), `SameSite=Lax` cookies.
- CSRF protection is required for cookie-authenticated mutations.
- API key secrets use cryptographic random bytes, include a non-secret lookup
  prefix, are displayed once, and are persisted only as an HMAC-SHA256 digest
  suitable for high-entropy secrets; logs redact all credentials.
- Every protected API operation authorizes server-side against current membership.
- Flag versions and audits are append-only to application code. Restore is a new write.
- Production secrets are configuration inputs, never committed defaults. The
  documented local demo key is a non-production test credential.
- Browser demos keep environment credentials in a server-side gateway rather
  than compiling them into public JavaScript.

## Availability and consistency

- Management writes require PostgreSQL and fail explicitly if the transaction fails.
- Evaluation may serve a last-known valid snapshot for a bounded, observable
  stale interval when PostgreSQL is unavailable; Phase 4 SDK behavior supplies
  caller fallbacks when no valid snapshot exists.
- Configuration publication is at-least-once. Consumers treat the Redis message
  as an idempotent environment invalidation rather than a state-bearing command.
- Phase 3 analytics delivery is best-effort and explicitly drops on bounded-queue
  overflow or persistence failure. Phase 6 defines aggregation and retention.
- SSE is an invalidation/refresh hint; polling repairs missed notifications.

## Contracts and compatibility

The current API DTOs and contract tests define management/evaluation HTTP
contracts. Publishing OpenAPI and generating shared clients is a roadmap item;
generated schemas may live in `packages/shared` and domain entities never do.
Database entities never cross service boundaries. Public SDK APIs follow semantic
versioning once published. `docs/openfeature.md` states the exact tested provider
surface and explicitly avoids a blanket compliance claim.

## Deployment evolution

The first local topology is one web app, one API, one worker, PostgreSQL, and
Redis under Compose. Prometheus/Grafana are an optional observability profile.
Production guidance will support independently scaled stateless API/web/worker
containers. Splitting the evaluation service or adopting an external broker is
contingent on measured throughput, buffer loss tolerance, and operational need.

## Implemented observability

The API and worker expose OpenTelemetry activities under `Switchyard.Api` and
`Switchyard.Worker`; ASP.NET Core, runtime, and Npgsql instrumentation supplement
them. Management outbox payloads carry W3C `traceparent`, which the worker uses
as the parent of configuration publication. Metrics avoid user context and email
attributes; flag key is the only product series dimension. Prometheus receives
evaluation/error rates, latency, cache disposition, active SSE connections, and
configuration propagation. Evaluation events are retained for 30 days by default,
and dashboard queries are capped at seven days and 50 flag groups.
