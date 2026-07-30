# Operations and recovery

## Backup and restore

Create and validate a PostgreSQL custom-format backup:

```bash
./scripts/backup.sh /secure/backups/switchyard-$(date -u +%Y%m%dT%H%M%SZ).dump
```

Restore is destructive and therefore requires the exact file plus `--confirm`.
The script validates the archive, stops API/worker writers, restores with
`--clean --if-exists`, restarts them, and waits for service health.

```bash
./scripts/restore.sh /secure/backups/switchyard-20260720T120000Z.dump --confirm
curl --fail http://localhost:8080/health
```

Phase 7 exercised this sequence against the local Compose database and restored
the same verified archive successfully. Production operators should additionally
encrypt backups, set retention, test them in an isolated database, and record RPO/RTO.

## Incident response

1. Declare owner, start time and user impact; preserve correlated trace IDs/logs.
2. Contain: revoke compromised SDK keys/sessions, stop a bad rollout, or disable the
   affected flag. Do not delete versions or audits.
3. Diagnose Prometheus/Grafana evaluation errors, p95, propagation delay, outbox age,
   worker failures and PostgreSQL health.
4. Recover by restoring a flag version first; use database restore only for data loss.
5. Verify `/health`, SDK evaluation, propagation, error rate and audit actor/reason.
6. Publish a blameless timeline and convert follow-ups into tests/runbook changes.

## Failure behavior

- Redis outage: evaluation uses the database/local cache; durable outbox rows retry.
- Worker outage: scheduled/gradual state remains in PostgreSQL and resumes idempotently.
- Analytics failure: bounded asynchronous writes may be dropped; evaluation still returns.
- API outage: SDK timeout/retry ends in cached or caller fallback; it never waits forever.
- PostgreSQL outage: management and cold evaluations fail; cached SDK values reduce impact.

## Production release checklist

- use `.env.production.example` as a variable contract, never as a secret file;
- run migrations as a controlled job with a fresh backup;
- set `SEED_DEMO_DATA=false`, `MIGRATE_ON_START=false`, HTTPS origins and a random pepper;
- keep database, Redis, metrics and collector endpoints private;
- deploy immutable image tags from `.github/workflows/release.yml`;
- smoke health, authentication, one evaluation, one SSE connection and rollback;
- monitor for one full rollout interval before declaring success.
