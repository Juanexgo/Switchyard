# Observability

## Signals

Switchyard instruments API requests, Npgsql calls, flag evaluation, rollout
processing, and configuration publication with OpenTelemetry. When
`OTEL_EXPORTER_OTLP_ENDPOINT` is configured, API and worker traces and metrics are
exported through OTLP. Console logs carry trace, span, and parent identifiers.

Prometheus scrapes these product metrics from `/internal/metrics`:

- `switchyard_evaluations_total` by bounded flag key and reason;
- `switchyard_evaluation_errors_total` by fixed error code;
- `switchyard_evaluation_duration_milliseconds`;
- `switchyard_cache_lookups_total` by `hit`, `miss`, or `stale`;
- `switchyard_sse_connections`;
- `switchyard_configuration_propagation_milliseconds`;
- worker rollout, publication, and error counters through OTLP.

Raw targeting keys, emails, API-key material, countries, plans, and arbitrary
custom context are never metric labels or trace attributes.

## Analytics and limits

Successful evaluation facts are asynchronously persisted without blocking the
response. The channel holds at most 10,000 events and increments a dropped-event
counter on overflow. Persisted events default to 30-day retention, configurable
from 1–365 days. Organization dashboard queries accept 1–168 hours and return at
most 50 flag series. Rejected requests are represented by the Prometheus error
counter; they are not written as tenant analytic facts when no tenant can be
authenticated.

## Local dashboards

Run `docker compose --profile observability up -d`. Grafana at port 3002 contains
the provisioned `Switchyard overview`; Prometheus at port 9090 retains seven days.
This profile is optional and the core product still starts with ordinary Compose.
