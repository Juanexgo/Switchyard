# Durable rollouts

## Modes and state

Switchyard supports `immediate`, `percentage`, `scheduled`, and `gradual`
rollouts. Every rollout belongs to one flag/environment and captures the starting
immutable version so rollback remains possible. Its persistent status is one of
`scheduled`, `running`, `completed`, `cancelled`, `rolledBack`, or `failed`.

Percentage and gradual modes enable the flag and prepend a deterministic
percentage rule to the captured base rules. The rule uses the same versioned
SHA-256 bucket algorithm documented in `flag-evaluation.md`; a targeting key
therefore stays in the same allocation while the configuration is unchanged.

## Scheduling semantics

- API input accepts an offset-aware timestamp and normalizes it to UTC.
- PostgreSQL is the source of truth for `NextStepAtUtc`; process timers are only
  polling optimizations.
- The worker claims a due row with `FOR UPDATE SKIP LOCKED`.
- Each transition atomically advances the rollout revision and writes the flag
  state, immutable version, audit event, and configuration outbox row.
- After an outage, a gradual rollout applies one missed step. Its next step is
  based on the current processing time, preventing a burst through all missed
  percentages.

## Concurrency, cancellation, and rollback

Creation requires the environment's expected flag version. Cancellation and
rollback require the rollout's expected revision. Stale commands return `409`;
a partial unique index also prevents two active rollouts for one environment.
A direct flag edit or version restore cancels an active rollout before committing
the new configuration.

Rollback reads the rollout's starting version and restores it by creating a new
version. It never rewrites or deletes history. The rollback, actor, reason,
structured diff, and environment are recorded in the audit log.

## Propagation and failures

The worker publishes committed `flag.configuration.updated` outbox rows through
Redis. API replicas subscribe, evict environment-scoped caches, and send an SSE
invalidation hint. The message is marked processed only after Redis accepts it;
on failure the database transaction rolls back and the next worker cycle retries.
SDK polling remains the repair path for a missed hint.

Run `pnpm test:rollout-propagation` with Compose active to measure this chain. The
final Phase 5 local baseline was 625.2 ms from rollout submission to SDK SSE receipt
with the default 500 ms polling interval. This is a development baseline, not a
production latency objective.
