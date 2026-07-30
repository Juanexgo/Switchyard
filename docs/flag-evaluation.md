# Flag evaluation

## Endpoint and authentication

`POST /api/sdk/evaluate` accepts an environment SDK key in `X-Switchyard-Key`
or `Authorization: Bearer`. Management-session CSRF is intentionally not applied
to this SDK route; SDK-key authentication and its own fixed-window rate limit are.
The key selects exactly one organization, project and environment, so callers
cannot submit tenant or environment identifiers.

```json
{
  "flagKey": "new-checkout",
  "context": {
    "targetingKey": "user-123",
    "email": "juan@example.com",
    "country": "MX",
    "plan": "pro",
    "appVersion": "2.4.1",
    "custom": { "cohort": "beta" }
  }
}
```

The response always identifies the immutable configuration version used:

```json
{
  "flagKey": "new-checkout",
  "value": true,
  "variant": "pro-enabled",
  "reason": "TARGETING_MATCH",
  "version": 12
}
```

Implemented reasons are `FLAG_DISABLED`, `TARGETING_MATCH`,
`PERCENTAGE_ROLLOUT`, and `DEFAULT`. Missing flags and invalid keys return 404
and 401 problem responses respectively. Phase 4 SDK fallback behavior is described
in `docs/sdk.md`.

## Evaluation order

1. Parse the SDK-key prefix and compare its HMAC-SHA256 digest in constant time.
2. Verify that the key, environment, project and organization remain active.
3. Normalize bounded context: emails/plans become lowercase, countries uppercase,
   common user/application aliases become canonical, and server-controlled
   `currentTime` is injected.
4. Load the environment configuration from the bounded cache or PostgreSQL.
5. Reject a missing/inactive flag.
6. If the environment state is disabled, return its disabled value.
7. Evaluate rules by ascending numeric priority. `all` combines conditions with
   AND; `any` combines them with OR.
8. If a matching rule has a percentage, apply deterministic allocation.
9. Otherwise return the environment default.
10. Enqueue a bounded analytic event without awaiting storage.

Supported operators are `equals`, `notEquals`, `in`, `contains`, `startsWith`,
`endsWith`, `exists`, `semverGte`, `before`, and `after`. Attributes can address
top-level context or `custom.<name>`. Rules and outcomes are type-checked against
the flag type before a version commits.

## Deterministic percentage algorithm

Algorithm identifier: `switchyard-v1`.

The UTF-8 input is canonicalized exactly as four newline-separated fields:

```text
switchyard-v1
{environment UUID in lowercase N format}
{flag key}
{targetingKey}
```

Switchyard computes SHA-256, reads the first eight bytes as an unsigned big-endian
integer, calculates modulo `100000`, then divides by `1000`. The resulting bucket
is in `[0.000, 99.999]`; a rule applies when `bucket < percentage`. Environment ID
and flag key prevent correlation across configuration scopes.

Golden vectors for environment `11111111-2222-3333-4444-555555555555` and flag
`new-checkout`:

| targetingKey | bucket |
|---|---:|
| `user-123` | 58.124 |
| `alice` | 80.675 |
| `bob` | 85.211 |
| `稳定-user` | 11.509 |

Tests also repeat 10,000 assignments and require a 25% rollout to place between
23% and 27% of that deterministic population in the enabled bucket.

## Cache and failure behavior

Each API process caches validated SDK-key scope and environment configuration for
30 seconds, then retains configuration as a stale fallback for five minutes.
Management writes invalidate affected key/environment entries after their database
transaction commits. A failed reload
can serve bounded stale data and reports `X-Switchyard-Cache: stale`; without a
previous valid value the request fails rather than inventing configuration.

The current invalidation mechanism is process-local. Multiple API replicas can
therefore differ for at most the fresh TTL; cross-replica propagation through the
durable worker/Redis boundary is a Phase 5 deliverable.

Evaluation events enter a 10,000-item bounded channel. A background service owns
PostgreSQL persistence; queue overflow or persistence failure never blocks or
changes the evaluation response. Phase 6 adds aggregation, retention and metrics.
