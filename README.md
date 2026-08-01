# Switchyard

Switchyard is open-source feature management for startups and mid-sized teams
that want safe releases, self-hosting and predictable organization/project
pricing—not enterprise-suite complexity or targeted-user billing surprises.

The repository has completed **Phase 21 — default plan discovery and editable profile**. It is a deployable
full-stack system with secure multi-tenancy, flag management/evaluation, typed
Node/React/Python SDKs, a live storefront, durable rollouts, OpenTelemetry, automated
hardening gates, recovery runbooks and versioned release images. Community
self-hosting is available now; managed Cloud and customer-cloud/BYOC are presented
honestly as early-access and design-partner directions.

The authenticated organization selector always exposes Community, Pro and Business,
with Community as the safe no-checkout default. The account command menu also includes
a validated profile editor whose display-name changes update the live UI, persist in
PostgreSQL and append organization audit evidence.

![Switchyard commercial preview](apps/web/public/og.png)

| Subscription-led home | Verified subscription signup |
| --- | --- |
| ![Subscription-led Switchyard home](docs/screenshots/commercial-home-subscription.png) | ![Pro account creation](docs/screenshots/team-subscription-signup.png) |

![Development OTP verification with production delivery boundary](docs/screenshots/otp-verification.png)

![Flag detail and durable rollouts](docs/screenshots/flag-detail.png)

| Live SDK demo | Audit and metrics |
| --- | --- |
| ![Demo store](docs/screenshots/demo-store.png) | ![Audit metrics](docs/screenshots/audit-metrics.png) |

| Commercial sign-in | Team access |
| --- | --- |
| ![Commercial sign-in](docs/screenshots/login.png) | ![Team members](docs/screenshots/team-members.png) |

## Quick start

Requirements: Docker/Colima with at least 4 GiB free. Then run:

```bash
cp .env.example .env
docker compose up --build
```

Open the complete product at `http://localhost:3000`; the reactive SDK store now
lives at `http://localhost:3000/demo-store` behind the same origin. The local-only seed account is
`demo@example.test` / `demo-switchyard-2026`; change `DEMO_PASSWORD` in `.env`
when desired. PostgreSQL is intentionally exposed on host port `54320` to avoid
common local port conflicts. OTP, reset and invitation messages are written to
`infra/mail/outbox` and ignored by Git. During local registration the OTP screen
also exposes a clearly labeled development-only preview with one-click fill;
Testing and production never return the code to the browser. Configure Resend
for real delivery and Stripe to activate hosted Pro/Business checkout. The
targeting copilot defaults to local Ollama and needs no hosted inference key.

## What works now

- registration with six-digit email OTP, login/logout, revocable server-side
  sessions, CSRF tokens, and plan intent preserved from signup through billing;
- a premium account command menu with identity, account security, workspace
  switching, subscription management and session sign-out;
- an authenticated Community/Pro/Business picker before workspace selection,
  with URL-preserved intent and an explicit continue-without-payment option;
- password recovery and OTP delivery through a local outbox or real Resend provider;
- authenticator MFA with encrypted TOTP secrets, one-use recovery codes, and
  session issuance only after the second factor;
- organization-bound enterprise OIDC with PKCE, signed-token validation, domain
  policy, JIT provisioning, role mapping and MFA-protected owner break-glass;
- organization creation/listing and membership roles;
- invitations, acceptance, role changes, and last-owner protection in the API;
- tenant-qualified resource access returning not-found for foreign resources;
- projects with development, staging, and production environments;
- boolean, text, number, and JSON flags with per-environment values;
- immutable version history, structured diffs, audit events, compare and rollback;
- one-time API-key secrets, HMAC-SHA256 storage, rotation, and revocation;
- responsive dashboard flows for projects, flags, environments, keys and auditing, with a persistent context switcher, command palette and explicit light/dark theme;
- an authenticated organization Security Center with live role, session and
  audit evidence plus direct paths to access, key and account controls;
- organization subscription status, transparent pricing, Stripe-hosted
  Pro/Business checkout/portal, automatic post-signup checkout handoff and signed
  idempotent webhook activation;
- a suggest-only AI targeting copilot that sends only bounded release intent and
  flag schema to local Ollama (or optional OpenAI), validates structured output,
  requires human review and leaves runtime evaluation deterministic;
- a tenant-scoped GitHub App integration with verified installation ownership,
  short-lived provider tokens, repository synchronization, project mapping and
  signed/idempotent webhook audit evidence;
- a Pentesting as a Service workspace with web/API, identity, cloud/BYOC and
  retest packages plus a real, non-destructive assessment runner restricted to
  the verified Demo Store lab target;
- commercial dashboard refinement with visual rule building, team/role management,
  invitation auditing, account recovery, product dialogs, notifications and real-data charts;
- normalized targeting rules with AND/OR and typed outcomes;
- deterministic SHA-256 percentage allocation with published golden vectors;
- environment-authenticated evaluation with cache hit/invalidation/stale fallback;
- bounded asynchronous evaluation-event buffering;
- typed Node and Python SDKs with timeout, bounded retries, cache, fallback,
  polling and SSE;
- React provider/hooks with loading, connection, fallback and reactive updates;
- OpenFeature Node server provider with executable Provider 0.8.0 requirement
  evidence, lifecycle events and documented external-certification boundary;
- a same-origin `/demo-store` with targeted checkout, country promotion, recommendation
  algorithm, editable context, decision receipts and SDK connection state;
- a same-origin demo evaluation/SSE gateway that keeps the environment credential
  out of public JavaScript and the built container image;
- durable rollout state, UTC schedules, gradual steps, cancellation, optimistic
  concurrency, immediate rollback, and immutable versions/audits for each change;
- transactional configuration outbox publication through Redis to connected SDKs;
- OpenTelemetry traces, correlated logs, Prometheus metrics, 30-day evaluation
  retention, and a responsive real-data Audit Log & Metrics dashboard;
- a commercial security surface that separates included product controls from
  early-access adoption, design-partner BYOC hardening and roadmap incident-readiness services;
- PostgreSQL migration/seed, Redis, API, worker, dashboard and demo under Compose;
- strict TypeScript, .NET warnings-as-errors, integration tests, dependency
  auditing, secret scanning, and container builds in GitHub Actions.

## Architecture

```mermaid
flowchart LR
  Web[Next.js dashboard] --> API[ASP.NET Core API]
  Apps[Applications and demo-store] --> SDK[Node, React and Python SDKs]
  SDK --> API
  API --> PG[(PostgreSQL)]
  API --> Cache[Process cache]
  Worker[.NET worker] --> PG
  Worker --> Redis[(Redis)]
  Redis --> API
  API --> OTel[Prometheus / OTel]
  Worker --> OTel
```

PostgreSQL is the source of truth. The worker owns durable scheduled transitions;
Redis carries invalidation hints; polling repairs missed hints. Analytics writes are
bounded and asynchronous so they cannot fail the evaluation response. See the
[architecture](docs/architecture.md) and [ADRs](docs/adr/README.md) for consequences.

## Quality evidence

```bash
pnpm lint && pnpm typecheck && pnpm test && pnpm build
dotnet build Switchyard.slnx -c Release
dotnet test Switchyard.slnx -c Release --no-build
pnpm test:load
pnpm test:e2e
```

The release gate includes 33 PostgreSQL-backed tests, SDK/provider suites, tenant
denials, deterministic rollout vectors, rollback/reconnection/outage behavior,
14 Chromium/Firefox E2E executions, Axe accessibility checks, a 500-request container-network
load threshold, and an exercised backup/restore. Local results are recorded in
[testing](docs/testing.md) and are not represented as production capacity.

## Key decisions and trade-offs

- tenant scope is derived from membership or an environment key, not trusted request data;
- rollback appends a version instead of mutating history;
- schedules persist in PostgreSQL instead of process timers;
- process-local snapshots favor hot-path simplicity but create per-replica cold loads;
- SSE gives fast propagation while polling provides eventual repair;
- the OpenFeature provider has executable evidence for the applicable Provider
  0.8.0 contract, but no upstream catalog endorsement is claimed.

## Documentation

- [Architecture](docs/architecture.md)
- [Domain model](docs/domain-model.md)
- [Design system](docs/design-system.md)
- [Commercial direction](docs/go-to-market.md)
- [Implementation plan](docs/implementation-plan.md)
- [Security](docs/security.md)
- [Testing](docs/testing.md)
- [Flag evaluation](docs/flag-evaluation.md)
- [AI targeting copilot](docs/ai-targeting.md)
- [Enterprise OIDC / SSO](docs/enterprise-sso.md)
- [GitHub repository integration](docs/github-integration.md)
- [Node, React and Python SDKs](docs/sdk.md)
- [Rollouts](docs/rollouts.md)
- [Observability](docs/observability.md)
- [OpenFeature provider](docs/openfeature.md)
- [OpenFeature conformance matrix](docs/openfeature-conformance.md)
- [Performance baseline](docs/performance-baseline.md)
- [Deployment](docs/deployment.md)
- [Operations and recovery](docs/operations.md)
- [Threat model](docs/threat-model.md)
- [Demo script](docs/demo-script.md)
- [Interview talking points](docs/interview-talking-points.md)
- [v0.1.0 release notes](docs/release-notes-v0.1.0.md)
- [Risk register](docs/risk-register.md)
- [Progress](docs/progress.md)
- [Architecture decisions](docs/adr/README.md)

## Known limitations

- Local HTTP cookies cannot set `Secure`; production must terminate HTTPS so the
  API emits it automatically.
- Evaluation snapshots are still process-local; Redis carries durable invalidation
  hints and polling repairs missed or duplicate notifications.
- Gradual schedules advance from the time a missed transition is processed, so a
  long outage does not burst through every missed step at once.
- OpenFeature Provider 0.8.0 requirements applicable to this dynamic-context Node
  provider have executable evidence; upstream catalog endorsement still requires
  publishing and external review.
- Tenant isolation is enforced and tested in application queries, but PostgreSQL RLS
  is not yet a second enforcement layer.
- Local email defaults to the file outbox; production startup requires the
  configured Resend provider. SSO currently supports one generic OIDC provider
  per organization; SAML, SCIM and phishing-resistant passkeys remain pending.
- The committed production configuration is a contract/runbook, not a managed-cloud
  deployment; operators still own TLS, private networking, secrets and alert routing.
- Hosted subscription checkout is implemented, but generally available managed
  Cloud operations, BYOC automation and a staffed support SLA remain separate work.

## Roadmap

Next candidates are PostgreSQL RLS, WebAuthn/passkeys, signed edge snapshots,
distributed rate limiting, additional language SDKs, OFREP, partitioned analytics,
action digest pinning and a reference Kubernetes deployment. These are not
advertised as implemented in v0.1.0.
