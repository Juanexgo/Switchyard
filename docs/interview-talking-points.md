# Interview talking points

## Two-minute architecture story

Switchyard separates a consistency-oriented control plane from a latency-oriented
evaluation path. PostgreSQL owns tenant configuration, immutable versions, rollouts,
audits and an outbox. The API evaluates cached snapshots and writes analytics through
a bounded asynchronous channel. A durable worker advances rollout state under row
locks and publishes Redis invalidation hints; SDK polling repairs missed notifications.
This makes Redis an accelerator, not a source of truth.

## Decisions worth discussing

- **Tenant isolation:** tenant identity comes from session membership or an
  environment-bound SDK key, never from a trusted client-supplied organization ID.
- **Deterministic rollout:** SHA-256 over environment, flag and targeting key gives a
  stable 0–100 bucket, with golden vectors and 10,000-identity tests.
- **Rollback:** restoration creates a new immutable version; history is never rewritten.
- **Delivery durability:** schedules live in PostgreSQL, not in web-process timers.
- **Failure semantics:** analytics cannot block evaluation; SDK retries are bounded and
  conclude with cached/caller fallback.
- **Observability:** allowlisted OTel attributes expose latency/cache/propagation without
  exporting email, API keys or arbitrary targeting attributes.

## Trade-offs stated honestly

Process-local snapshots minimize the hot-path dependency count but duplicate memory and
cause one database fallback per cold replica. Application-enforced tenancy is portable
and well tested, but PostgreSQL RLS would add defense in depth. SSE plus polling is simple
and proxy-friendly, but does not provide ordered exactly-once delivery. The provider
has executable evidence for the applicable OpenFeature Provider 0.8.0 contract,
while upstream catalog endorsement remains an external publishing/review step.

## Likely questions

- **How would this scale?** Add distributed edge rate limiting, precomputed signed
  environment snapshots, partition evaluation analytics, and autoscale API/worker on
  latency, queue age and connections.
- **What would you secure next?** Enterprise identity/MFA, KMS-backed secret encryption,
  PostgreSQL RLS, action digest pinning, signed SDK artifacts and external penetration tests.
- **How do you know it works?** PostgreSQL integration tests cover tenant/RBAC/rollback;
  Node/Python SDK tests cover reconnection/outage and live API contracts; Playwright covers Chromium/Firefox and Axe; the
  container endpoint has a repeatable network load threshold; backup/restore was exercised.
