# Deployment

## Local Compose

`docker compose up --build` starts PostgreSQL 18, Redis 8.4, the ASP.NET Core API,
the .NET worker, the Next.js dashboard and the internally routed demo store.
Browser traffic uses one origin: dashboard at `/` and store at `/demo-store`.
Dashboard API traffic also uses relative `/api/*` routes; Next.js proxies those
requests to the private API service. A browser never needs direct access to port
`8080`.
Named volumes retain database/cache data. `docker compose down` stops services
without deleting those volumes.

The API applies EF Core migrations before listening and optionally creates a
local-only demo account. Its `/health` endpoint checks database connectivity; the
web container waits for that health check. The development mail provider writes
`.eml` files to the Docker-managed `mail-outbox-data` volume, whose image
ownership lets the non-root API write consistently on Linux and macOS.

Registration exposes its OTP only in the explicitly labeled Development preview.
Inspect other local reset/invitation messages without copying the volume:

```bash
docker compose exec api sh -lc 'ls -1t /data/mail | head'
```

## Configuration

Copy `.env.example` to `.env`. Values in the example are development-only. Key
settings are `DATABASE_URL`, `REDIS_URL`, `WEB_ORIGINS`, `MAIL_OUTBOX_PATH`,
`MIGRATE_ON_START`, `SEED_DEMO_DATA`, `DEMO_PASSWORD`, and
`API_KEY_HASH_KEY`. That value must be a randomly generated secret in any
non-local environment and remain stable while stored SDK keys are active.
`MFA_ENCRYPTION_KEY` must contain base64 for exactly 32 random bytes, remain
stable while MFA is enabled and be injected through the production secret
manager. Losing it makes enrolled authenticator secrets intentionally
undecryptable; rotation therefore requires a versioned re-enrollment procedure.
`OIDC_ENCRYPTION_KEY` is a separate base64-encoded 32-byte value that protects
enterprise client secrets and pending PKCE verifiers. Keep it stable and in the
secret manager; losing it requires replacing each provider client secret.
`OIDC_CALLBACK_URL` must be the exact public HTTPS callback registered with the
identity provider. Local same-origin Compose uses
`http://localhost:3000/api/auth/oidc/callback`.
`SWITCHYARD_API_INTERNAL_URL` is server-only and tells Next.js where to proxy
`/api`; `NEXT_PUBLIC_API_URL` should remain empty for the recommended same-origin
deployment. An explicit public API origin remains available only for split-origin
deployments that also configure CORS and cookies accordingly.

## Sharing the local dashboard

After `docker compose up -d --build`, forward only port `3000` in VS Code's
**Ports** panel, set its visibility to **Public**, and copy the forwarded address.
Login, dashboard API calls and `/demo-store` all stay on that one HTTPS origin.
Port `8080` may remain private; it is exposed locally only for diagnostics and
provider webhook development.

Local OTP/reset/invitation email uses `EMAIL_PROVIDER=file`; registration shows
the generated OTP as a development-only preview so a clean clone has a complete
flow without pretending Gmail delivery occurred. Production requires
`EMAIL_PROVIDER=resend`, `RESEND_API_KEY` and `EMAIL_FROM`. Pro and Business
subscription checkout requires `STRIPE_SECRET_KEY`, `STRIPE_WEBHOOK_SECRET` and
the matching `STRIPE_PRO_PRICE_ID` or `STRIPE_BUSINESS_PRICE_ID`. The legacy
`STRIPE_TEAM_PRICE_ID` is accepted only as a Business-price compatibility alias.
Without a complete plan configuration billing remains visibly fail-closed and no
charge or paid activation is claimed.

For local signed-webhook delivery, keep the Stripe CLI listener running after
loading the ignored `.env` values:

```bash
stripe listen \
  --api-key "$STRIPE_SECRET_KEY" \
  --forward-to http://localhost:8080/api/billing/webhooks/stripe \
  --events checkout.session.completed,customer.subscription.updated,customer.subscription.deleted
```

Copy the listener's generated signing secret to `STRIPE_WEBHOOK_SECRET`, then
recreate the API container. This is a local development bridge, not a production
webhook deployment. Production must register its public HTTPS API endpoint in
Stripe and inject that endpoint's independent signing secret.

AI-assisted targeting is optional and defaults locally to Ollama. Run
`ollama pull qwen3:4b`, start it with `ollama serve`, and keep
`AI_BASE_URL=http://host.docker.internal:11434` for the Compose API. Ollama
requires no inference key or hosted quota. Keep its default loopback binding in
development; production should use a private service address and explicit
network policy. Set `AI_PROVIDER=openai`, a supported `AI_MODEL`, the official
`AI_BASE_URL` and a secret-manager-provided `AI_API_KEY` when managed inference
is preferred. Credentials are never sent to Next.js or the browser. If the
provider is unavailable, the deterministic rule editor and evaluation engine
continue normally.

The dashboard reaches inference through the same-origin `/api` proxy. Its
server-side proxy timeout is intentionally slightly longer than the API's
bounded 120-second inference timeout so cold local models can return a
structured success or error instead of being cut off by the framework's
shorter default. Keep both limits finite and align them if the API inference
timeout is changed.

GitHub repository integration is optional and requires an operator-owned GitHub
App. Configure its user authorization callback as
`http://localhost:3000/integrations/github/callback` in development and point
the App webhook at the public HTTPS equivalent of
`/api/integrations/github/webhooks`. GitHub cannot deliver webhooks directly to
localhost, so local signed-delivery testing requires an operator-controlled HTTPS
tunnel. Inject `GITHUB_APP_ID`, `GITHUB_APP_SLUG`, `GITHUB_CLIENT_ID`,
`GITHUB_CLIENT_SECRET`, `GITHUB_PRIVATE_KEY_BASE64`,
`GITHUB_WEBHOOK_SECRET` and `GITHUB_CALLBACK_URL` only on the API service. See
`docs/github-integration.md` for the permission and event allowlist.

Enterprise SSO is configured per organization from **Settings → Enterprise OIDC
/ SSO**. Switchyard verifies discovery before saving. Register the displayed
callback URL, enable Authorization Code, allow the `openid email profile` scopes
and choose `client_secret_basic` unless the provider explicitly requires
`client_secret_post`. Required mode is intentionally unavailable until the
break-glass owner has authenticator MFA. See `docs/enterprise-sso.md`.

The API and worker must share `REDIS_URL`. The worker is horizontally safe:
PostgreSQL row locks prevent duplicate simultaneous transitions, while rollout
revision and immutable version constraints reject stale work. If the worker or
Redis is unavailable, due rollouts and publication rows remain in PostgreSQL and
are retried after recovery. Operators should alert on old unprocessed outbox rows
and old `scheduled`/`running` rollouts once Phase 6 metrics are available.

## Production boundary

Images run as the non-root user provided by their base images. Production should
run migrations as a controlled release step, disable seed data, terminate HTTPS,
inject secrets from the platform, keep PostgreSQL/Redis private, and scale the
stateless web/API/worker containers independently. Use `.env.production.example`
as the variable contract; startup validates critical production invariants. Backup,
restore, incident and release procedures are executable in `docs/operations.md`.
No managed orchestrator is claimed in v0.1.0.

Tagged GitHub releases build API, worker, web and demo-store images in GHCR with OCI
source/revision/version labels, BuildKit provenance and SBOM attestations. The workflow
uses the immutable Git tag as the image version; deployment should promote digests.

## Optional observability profile

```bash
docker compose --profile observability up -d
```

Prometheus is available at `http://localhost:9090` with seven-day local retention;
Grafana is available at `http://localhost:3002` with anonymous local viewer access
and the Switchyard overview pre-provisioned. The API scrape endpoint is
`/internal/metrics`. Production deployments must bind that endpoint to a private
network. Set `OTEL_EXPORTER_OTLP_ENDPOINT` to export API and worker traces/metrics
to an external collector; logs include trace/span identifiers for correlation.
