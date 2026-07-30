# ADR-0003: Transactional publication and buffered analytics

- Status: accepted
- Date: 2026-07-17

## Context

Configuration changes must not disappear after a successful management write,
while high-volume evaluation telemetry must not add a hard dependency or
unbounded memory pressure to the latency-sensitive evaluation path.

## Decision

Commit configuration/version/audit changes and an outbox message in one database
transaction. A worker processes outbox rows at least once, publishes versioned
snapshots, and emits invalidations idempotently.

Evaluation telemetry enters a bounded asynchronous buffer with a documented
overflow policy and counters. Worker batches are persisted/aggregated with
idempotency keys. The initial implementation may use PostgreSQL plus an in-process
channel; an external broker requires measured need and a new ADR.

## Consequences

Configuration publication is recoverable without distributed transactions.
Consumers must tolerate duplicates. Under analytic overload, some fine-grained
events may be aggregated or dropped by explicit policy, but evaluations continue
and data loss is visible. The buffer cannot be the only copy of configuration work.

## Phase 5 implementation note

Configuration outbox rows are locked with `FOR UPDATE SKIP LOCKED`, published to
the `switchyard:configuration:v1` Redis channel, and marked processed only after
success. Messages contain the environment identity; API replicas invalidate their
local caches and notify SSE clients. Duplicate delivery is safe by construction.
