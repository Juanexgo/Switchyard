# Evaluation performance baseline

Baseline captured 2026-07-20 on the local Apple Silicon development machine with
the in-process ASP.NET Core test server and PostgreSQL 18 in Docker. The test warms
the configuration cache, runs 100 concurrent authenticated evaluations, forces
the analytics adapter to fail, and requires every response to remain successful.

```text
count=100
errors=0
p95=6.1ms
throughput=9994.7 requests/second
```

Run it again with:

```bash
docker compose up -d postgres redis
dotnet test apps/api.tests/Switchyard.Api.Tests.csproj \
  --filter 'FullyQualifiedName~Disabled_analytics' \
  --logger 'trx;LogFileName=load-baseline.trx'
```

This is a repeatable development baseline, not a production capacity claim. It
uses warm process-local API-key and configuration caches plus an in-process test
server, so it does not include network/container overhead and does not replace a
distributed load test.

## Phase 7 container-network gate

The hardening suite adds a black-box request path through the published API port:

```text
requests=500
concurrency=20
HTTP 200=500
errors=0
p95=68ms
throughput=605.7 requests/second
```

Run it with `pnpm test:load`. CI enforces zero failures and a deliberately tolerant
250 ms p95 ceiling to catch regressions without presenting a development machine as
a production capacity test. Sustained saturation, resource ceilings and multi-region
latency remain deployment-specific exercises.
