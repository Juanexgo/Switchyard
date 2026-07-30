# Risk register

| Risk | Impact | Mitigation / evidence | Owner phase |
|---|---|---|---|
| Cross-tenant data exposure through unscoped queries, cache keys, or IDs | Critical | Mandatory tenant context, compound lookups, namespaced cache, negative integration suite | 1–3 |
| API key or session leakage | Critical | Show-once secrets, persisted hashes, log redaction tests, secure revocable sessions, rotation | 1–2 |
| Rule semantics differ between API and SDK expectations | High | Server is evaluation authority initially; canonical contracts, golden vectors, contract tests | 3–4 |
| Percentage algorithm change reassigns users | High | Version algorithm/input format, publish golden vectors, require migration ADR | 3 |
| Database transaction succeeds but cache/event publication is lost | High | Transactional outbox, idempotent worker, polling repair, propagation SLI | 2–6 |
| Analytics backpressure degrades evaluation latency or exhausts memory | High | Bounded buffer, explicit drop/aggregate policy, counters, load/failure tests | 3, 6 |
| Scheduled rollout runs twice or not at all after restart | High | Durable state, leases/locking, optimistic concurrency, idempotency, missed-run policy | 5 |
| SSE disconnect leaves clients stale | Medium | Version-aware polling plus reconnect jitter and last-known cache | 4 |
| Telemetry cardinality or PII causes cost/security issues | High | Attribute allowlist, bounded dimensions, no raw context, retention policy | 6 |
| Broad platform scope prevents a demonstrable vertical slice | High | Phase gates and end-to-end `new-checkout` scenario; defer scale features until measured | all |
| Local tool versions are newer than CI/runtime compatibility | Medium | Pin engines/SDK after framework compatibility checks; CI clean-clone matrix | 1 |
| Reference UI is copied as inaccessible static HTML | Medium | Extract tokens/components, use semantic controls, keyboard/a11y tests, real API states | 2, 6–7 |
| PostgreSQL/Redis outage semantics are undefined | High | Document stale/fallback windows, chaos-style integration tests, observable degradation | 3, 7 |
| Audit diff contains credentials or personal targeting values | High | Schema-aware redaction before persistence plus security tests | 2, 7 |

Risks are reviewed at every phase exit. A risk is closed only by linked executable
evidence or an explicit, documented product limitation.
