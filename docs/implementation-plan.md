# Switchyard implementation plan

## Delivery rules

Work advances one phase at a time. A phase is complete only when all of its
acceptance criteria and verification commands pass. Every phase ends by updating
`docs/progress.md`; incomplete or deferred controls must be named explicitly.

The repository was empty when Phase 0 began on 2026-07-17. The local tools
detected during planning were Node.js `24.13.1`, npm `11.8.0`, pnpm `9.15.4`,
.NET SDK `10.0.301`, Docker `29.4.3`, and Docker Compose `5.1.3`. These are
observations, not dependency pins. Phase 1 must select mutually supported
framework/runtime versions and record the resulting lockfiles and SDK policy.

## Target repository structure

```text
apps/
  api/                  ASP.NET Core management and evaluation API
  worker/               durable rollout and event-processing worker
  web/                  Next.js management dashboard
  demo-store/           Next.js SDK integration demonstration
packages/
  node-sdk/             @switchyard/node
  react-sdk/            @switchyard/react
  openfeature-provider/ OpenFeature provider for Node
  shared/               generated contracts and shared TypeScript utilities
infra/                   Compose, observability, and deployment assets
docs/                    architecture, ADRs, operations, and product docs
tests/                   cross-service contract, load, and E2E tests
```

Generated contracts may cross the .NET/TypeScript boundary; domain logic may
not. Each package owns its public API and tests. Applications must not import
another application's internals.

## Phase 0 — Planning

Deliverables:

- architecture, trust boundaries, data flow, and deployment topology;
- domain model, tenant isolation strategy, and critical invariants;
- initial ADRs for monorepo/tooling, tenancy, and asynchronous evaluation data;
- target repository structure, phased acceptance criteria, and risk register;
- inventory of the supplied UI reference without treating it as application code.

Acceptance criteria:

- [x] All planned applications, packages, data stores, and their responsibilities are documented.
- [x] Management writes, evaluation reads, propagation, and analytics flows are separated.
- [x] Tenant isolation is enforced conceptually at authorization, query, cache, and test layers.
- [x] API keys, sessions, version immutability, rollback, and deterministic rollout invariants are stated.
- [x] Initial architectural decisions have status and consequences.
- [x] Major product and delivery risks have an owner phase and mitigation.
- [x] The supplied Stitch screens are traceable to a documented UI system and route inventory.
- [x] Every later phase has a demonstrable exit gate.
- [x] No Phase 1 source code or dependency scaffold was introduced.

## Phase 1 — Foundation

Scope: initialize Git and the pnpm/.NET monorepo; add strict formatting and
build orchestration; create PostgreSQL and Redis services; implement user
registration, password login/logout, secure server-side sessions, local email
password recovery, organizations, memberships, invitations, and backend RBAC;
add Docker Compose and CI.

Exit gate (completed 2026-07-17):

- [x] a clean clone installs, builds, and starts with documented commands;
- [x] migrations create the database deterministically and seed non-secret demo data;
- [x] owner/admin/developer/viewer permissions are encoded centrally and critical denials are covered by API tests;
- [x] negative integration tests prove users cannot read another tenant;
- [x] lint, TypeScript checks, .NET build/test, image builds, and secret/dependency
  scanning run in CI;
- [x] session cookies, password hashing, rate limits, CORS, and security headers have
  executable tests or configuration assertions.

## Phase 2 — Feature flags

Scope: projects, default environments, typed flags, per-environment variations,
immutable versions, structured audit events, API-key creation/rotation, and the
first usable dashboard flows.

Exit gate (completed 2026-07-20):

- [x] the management API and dashboard complete project/environment/flag CRUD;
- [x] value/schema validation covers boolean, string, number, and JSON flags;
- [x] version and audit records are transactional with every relevant mutation;
- [x] API key plaintext is shown once, only a strong hash/prefix is persisted, and
  rotation/revocation are integration-tested;
- [x] restore creates a new version and never alters history.

## Phase 3 — Evaluation engine

Scope: normalized context, prioritized AND/OR rules, supported operators,
deterministic percentage allocation, cached configuration, evaluation endpoint,
and non-blocking telemetry enqueue.

Exit gate (completed 2026-07-20):

- [x] contract responses include value, variant, reason, and configuration version;
- [x] a documented hashing algorithm has golden vectors and broad stability tests;
- [x] cache invalidation and safe database fallback behavior are tested;
- [x] cross-tenant/cross-environment keys cannot resolve configuration;
- [x] analytics failure does not fail or materially delay flag evaluation;
- [x] a repeatable basic load test records latency and error-rate baselines.

## Phase 4 — SDK and demo

Scope: Node and React SDKs, polling plus SSE, cache, timeout, bounded retries,
fallbacks, configurable logs, React hooks/provider, compatible OpenFeature
provider subset, and the real `demo-store` integration.

Exit gate (completed 2026-07-20):

- [x] SDK/API contract tests pass against the running API;
- [x] reconnection, stale-cache, server outage, and fallback behavior are tested;
- [x] the demo switches checkout without redeployment and demonstrates country and
  text flags plus connection/context state;
- [x] documented OpenFeature support names implemented hooks and limitations.

## Phase 5 — Rollouts

Scope: immediate, percentage, scheduled, and gradual rollouts; durable worker
execution; propagation; cancellation; and rollback.

Exit gate (completed 2026-07-20):

- [x] rollout state survives API/worker restarts and supports idempotent retries;
- [x] concurrent updates use optimistic concurrency and cannot silently overwrite;
- [x] clock/time-zone behavior, missed schedules, cancellation, and rollback pass tests;
- [x] configuration changes propagate to connected SDKs with measured delay.

## Phase 6 — Observability

Scope: OpenTelemetry traces/metrics/log correlation, evaluation and propagation
SLIs, analytics aggregation, Prometheus/Grafana local dashboards, and dashboard
metrics/audit views based on real data.

Exit gate (completed 2026-07-20):

- [x] trace context crosses API, configuration outbox, and worker publication boundaries;
- [x] latency, cache hit ratio, evaluations, errors, connections, and propagation
  delay are queryable locally;
- [x] analytics retention/cardinality limits are documented and enforced;
- [x] the supplied Audit Log & Metrics design is implemented responsively with real data.

## Phase 7 — Hardening

Scope: threat-model closure, authorization matrix, accessibility, cross-browser
E2E, performance, failure recovery, production configuration, and complete
operator/developer documentation.

Exit gate (completed 2026-07-20):

- [x] critical flow E2E, tenant isolation, rollback, SDK outage, and load suites pass;
- [x] keyboard and automated accessibility checks cover primary dashboard flows;
- [x] dependency and secret scans have no unexplained critical findings;
- [x] backup/restore, deployment, incident, and security documentation is executable.

## Phase 8 — Portfolio release

Scope: polished seed scenario, captures, release automation, demo script,
interview talking points, roadmap, and honest limitations.

Exit gate (completed 2026-07-20):

- [x] a clean-environment rehearsal completes the documented quick start and demo flow;
- [x] CI artifacts and versioned container images are reproducible;
- [x] README captures architecture, decisions, tests, trade-offs, roadmap, and limitations;
- [x] release notes, screenshots, and demo narrative match implemented behavior.

## Phase 9 — Commercial product refinement

Scope: close the most visible gaps between a technical portfolio release and a
commercial feature-management experience without weakening the existing backend
invariants.

Exit gate:

- [x] targeting rules have an accessible visual builder while preserving the typed API contract;
- [x] organization members, roles and invitations are manageable from the dashboard;
- [x] pending invitations can be listed, resent and revoked without exposing their token;
- [x] members can be removed with admin/owner boundaries and last-owner protection enforced by the API;
- [x] member invitations, acceptance and role changes append audit events;
- [x] password recovery and reset are reachable from the sign-in experience;
- [x] destructive dashboard actions use product-owned confirmation dialogs;
- [x] successful mutations produce accessible notifications;
- [x] flags and audit activity have useful search/filter controls;
- [x] real evaluation data has an accessible visual distribution;
- [x] the organization entry point supports workspace creation, selection and invitation acceptance;
- [x] archived projects and flags can be restored, and flag history exposes structured diffs;
- [ ] hosted CI and a public HTTPS deployment have been exercised outside the local workstation.

## Phase 10 — Identity security and product completion

Scope: close the remaining local product gaps found by re-auditing the original
brief: persistent brute-force protection, session visibility/revocation,
authenticated password change, production cookie/header hardening, organization
overview and security settings, supply-chain automation, and restrained
state-transition motion.

Exit gate:

- [x] failed sign-ins produce persistent, account-scoped lockout without disclosing whether an account exists;
- [x] users can inspect and revoke active sessions and change their password after confirming the current password;
- [x] password changes revoke other sessions, reset lockout state and preserve the current session intentionally;
- [x] production cookies remain `Secure` behind a TLS terminator and responses include explicit cache, HSTS and browser capability policies;
- [x] dashboard overview and settings/security routes complete the requested route inventory;
- [x] motion communicates navigation, loading, live state and flag transitions and is disabled by `prefers-reduced-motion`;
- [x] CodeQL and Dependabot supplement dependency, secret, container and provenance checks;
- [x] auth/session integration tests, lint, typecheck, builds, cross-browser E2E and security scans pass;
- [x] a requirement-by-requirement compliance report names what meets, exceeds or remains operational.

## Phase 11 — Ecosystem growth and motion refinement

Scope: add a production-shaped Python data-plane SDK, close the applicable
OpenFeature Provider 0.8.0 contract with executable evidence, and extend the
motion system with data/list/loading feedback that remains stable, restrained
and accessible.

Exit gate (completed 2026-07-23):

- [x] `switchyard-python` evaluates boolean, string, number and JSON flags with typed details;
- [x] the Python client implements bounded timeout/retry, context-aware cache, safe fallback, polling, SSE refresh, connection state, logging and deterministic shutdown;
- [x] Python unit and live-contract tests exercise the API contract, cache, retry, fallback and reactive refresh paths;
- [x] the Node OpenFeature provider exposes server metadata, lifecycle and configuration/stale/error events and maps standard reasons correctly;
- [x] an executable OpenFeature provider conformance matrix covers all applicable Provider 0.8.0 requirements without claiming external certification;
- [x] CI and dependency automation include the Python package;
- [x] additional motion communicates loading, list entry, selection, data refresh and live propagation without opacity/target movement races;
- [x] every new animation collapses under `prefers-reduced-motion`;
- [x] lint, typecheck, TypeScript/Python/.NET tests, builds and cross-browser Axe E2E pass.

## Phase 12 — Premium live store and browser data-plane hardening

Scope: turn `demo-store` into an editorial commerce surface that demonstrates
Switchyard in the first viewport, make recommendation and checkout flags visibly
affect real UI behavior, and remove the environment SDK credential from the
browser bundle without losing polling or SSE propagation.

Exit gate (completed 2026-07-23):

- [x] the first viewport explains the live feature-management demonstration and exposes actionable SDK state;
- [x] audience context, promotion, recommendation strategy and checkout variant remain backed by real evaluations;
- [x] the recommendation flag changes product ranking, not only a diagnostic label;
- [x] evaluation reason, source, variant and version are understandable without opening developer tools;
- [x] the browser talks only to narrow same-origin evaluation and SSE proxy routes;
- [x] the real environment SDK credential remains server-side and is not embedded into the demo image or browser bundle;
- [x] the demo has explicit browser security headers, bounded proxy input and safe upstream failure responses;
- [x] premium responsive motion and interaction states remain keyboard accessible and collapse under `prefers-reduced-motion`;
- [x] lint, typecheck, builds, SDK contracts and cross-browser demo E2E pass.

## Phase 13 — LATAM commercial positioning

Scope: give Switchyard a public, bilingual commercial surface for startups and
mid-sized product teams that value simplicity, self-hosting, predictable pricing
and deployment control. The page must sell implemented strengths without
presenting managed cloud, BYOC automation or commercial support operations as
generally available before they exist.

Exit gate (completed 2026-07-24):

- [x] `/` is a premium Spanish-first landing page with an English alternative and clear sign-in/demo paths;
- [x] the ideal customer, category and four differentiators—simplicity, price, control and adoption—are explicit;
- [x] self-hosted, managed cloud and customer-cloud deployment models show honest availability states;
- [x] pricing communicates organization/project-based predictability instead of per-user targeting charges;
- [x] OpenFeature, Node/React/Python SDKs, audit, rollback and deterministic targeting are concrete proof points;
- [x] the LATAM strategy and Spanish onboarding/support direction are visible without inventing an active SLA;
- [x] login and repository documentation use the same positioning language;
- [x] responsive keyboard navigation, reduced motion, metadata and a bespoke social preview are complete;
- [x] lint, typecheck, builds and cross-browser Axe E2E pass.

## Phase 14 — Security services narrative

Scope: extend the commercial surface with security as a product capability and
an honest professional-services path. Existing technical controls may be
presented as included; pentesting, security review, BYOC hardening and incident
assistance must show availability boundaries and must not be described as
certification, managed SOC or an active SLA.

Exit gate (completed 2026-07-24):

- [x] the public navigation and commercial story include a bilingual security/services surface;
- [x] implemented controls—tenant isolation, RBAC, protected credentials, rate limiting, audit and supply-chain scanning—are presented as included product evidence;
- [x] migration/onboarding, deployment review, BYOC hardening and incident-readiness services have clear availability labels;
- [x] the offer states that design-partner pentesting requires written authorization and is not compliance certification or a 24/7 SOC;
- [x] pricing and go-to-market documentation use the same services language;
- [x] keyboard navigation, reduced motion, responsive behavior and cross-browser Axe coverage remain valid;
- [x] lint, typecheck, tests and production builds pass.

## Phase 15 — Authenticated Security Center

Scope: make cybersecurity a visible, functional product service inside the
authenticated control plane. The module must aggregate real organization,
session and audit signals, connect operators to existing account/access/key
controls, and distinguish active product capabilities from early-access or
roadmap professional services.

Exit gate (completed 2026-07-24):

- [x] organization navigation and command search expose a deep-linked Security Center;
- [x] the page loads the current organization role, active sessions and audit evidence from authenticated APIs;
- [x] implemented product controls and operational readiness actions link to their real management surfaces;
- [x] professional-service availability and the pentest/certification/SOC boundary remain explicit;
- [x] the route is responsive, keyboard accessible and covered by cross-browser Axe E2E;
- [x] lint, typecheck, tests and production builds pass.

## Phase 16 — Pentesting service experience (completed 2026-07-24)

Scope: present penetration testing as an authorized professional service inside
the Security Center. The page must explain assessment packages, engagement
stages and deliverables, and provide a local scope planner. It must not launch
attacks against Switchyard or arbitrary customer/external systems. A real,
non-destructive assessment may run only against a fixed verified lab target.

Exit gate:

- [x] web/API, identity/multi-tenant, cloud/BYOC and retest packages are explicit;
- [x] the workflow covers ownership verification, rules of engagement, controlled execution, reporting and retest;
- [x] an accessible scope builder prepares an authorized assessment workspace;
- [x] the API runs bounded HTTP checks only against the fixed Demo Store registry target and accepts no arbitrary URL;
- [x] execution is RBAC/CSRF/rate-limit protected and produces tenant audit evidence;
- [x] service positioning distinguishes the bounded runner from an unrestricted automated attack tool;
- [x] E2E executes the lab assessment in Chromium and Firefox with no serious/critical Axe findings;
- [x] lint, typecheck, tests and production builds pass.

## Phase 17 — Unified commercial product, verified identity and billing

Scope: merge the public product, authenticated control plane and reactive store
into a single `localhost:3000` experience; replace instant unverified
registration with an email OTP challenge; and introduce organization-level
subscription management backed by a real hosted-checkout provider when
configured.

Exit gate (completed 2026-07-28):

- [x] the reactive store is available under the main product origin and all
  public/demo navigation stays inside `localhost:3000`;
- [x] registration stores no plaintext OTP, requires verification before login,
  supports bounded resend/attempts/expiry and sends through the existing email provider;
- [x] OTP, sign-in and checkout states have accessible loading, success and
  reduced-motion behavior;
- [x] organization billing exposes transparent plans, current subscription
  state and an owner-only hosted checkout;
- [x] payment activation cannot be forged from the browser and local
  environments never claim that a real charge occurred;
- [x] auth, tenant/RBAC, billing and unified-store E2E tests pass in Chromium
  and Firefox with no serious/critical Axe findings;
- [x] lint, format, typecheck, tests, migrations, Compose and production builds pass.

## Phase 18 — Three-tier SaaS and AI-assisted targeting

Scope: refine the public and authenticated product into a calm, conversation-led
SaaS experience inspired by the clarity of leading AI products without copying
their brand or interface; make three organization subscriptions explicit and
checkout-capable when their Stripe prices are configured; improve OTP feedback;
and add an optional, server-side AI copilot that proposes validated targeting
rules without ever changing a flag automatically.

Exit gate (completed 2026-07-29):

- [x] the public home has a simpler product narrative, interactive evaluation
  demonstration and original Switchyard identity;
- [x] Community, Pro and Business each state their audience, limits, included
  capabilities and price in both public and authenticated billing surfaces;
- [x] Pro and Business checkout use separate provider price identifiers, remain
  owner-only, signed-webhook activated and fail closed when unconfigured;
- [x] subscription intent survives registration, OTP verification, organization
  selection and billing;
- [x] OTP entry provides animated six-cell progress, completion and accessible
  reduced-motion feedback while retaining the native one-time-code input;
- [x] the flag editor includes an AI targeting copilot that accepts natural
  language, returns schema-bounded rules and requires human review/publish;
- [x] AI credentials remain server-side, requests are tenant/RBAC/CSRF/rate-limit
  protected, context is bounded, and missing provider configuration is honest;
- [x] AI-generated output is validated against supported attributes/operators and
  the existing flag type before it can enter the rule builder;
- [x] docs, examples and security boundaries explain data flow, model
  configuration, limitations and the fact that deterministic evaluation remains
  non-AI;
- [x] lint, typecheck, tests, production builds and cross-browser E2E pass.

## Phase 19 — Account command center and subscription conversion

Scope: replace the exposed sign-out control with a premium, keyboard-accessible
account menu; keep account, workspace and billing actions together; and complete
the selected-plan signup journey by starting the real hosted checkout
automatically after email verification and organization selection when Stripe is
configured. Missing payment configuration must remain explicit and fail closed.

Exit gate (completed 2026-07-29):

- [x] the profile surface is a clickable identity control with name, email and
  initials instead of an exposed sign-out button;
- [x] its menu supports account security, workspace switching, subscription
  changes and sign-out with keyboard, Escape and outside-click behavior;
- [x] organization selection exposes the same account menu and routes billing to
  the most recently active available workspace;
- [x] Pro/Business signup intent survives OTP and organization creation/selection;
- [x] the billing route automatically requests the selected plan checkout exactly
  once when provider configuration is ready;
- [x] an unconfigured provider renders an actionable setup boundary instead of
  pretending that a payment session exists;
- [x] lint, typecheck, tests, builds and cross-browser E2E pass.

## Phase 20 — Workspace plan selection

Scope: turn `/organizations?subscribe=<plan>` into an explicit three-plan
selection step instead of showing only the previously selected intent. The
choices must use the API plan catalog, allow the user to remain on Community,
and route the next existing or newly created workspace according to the current
selection.

Exit gate (completed 2026-07-29):

- [x] Community, Pro and Business render with API-sourced price, audience and
  included capabilities;
- [x] the selected plan is visually and semantically explicit;
- [x] changing plans updates the URL without losing the authenticated page;
- [x] choosing Community means no paid checkout and continues to the product;
- [x] choosing Pro or Business routes the selected/created organization through
  its corresponding hosted-checkout handoff;
- [x] the selector is responsive, keyboard accessible and reduced-motion safe;
- [x] lint, typecheck, tests, production builds and cross-browser E2E pass.

## Phase 21 — Default plan discovery and editable profile

Scope: make the three-plan selector discoverable on `/organizations` without a
query string, with Community as the safe default, and add a real session-scoped
profile update flow from the account menu. Email remains a verified identity
attribute and is not silently editable.

Exit gate (completed 2026-07-29):

- [x] `/organizations` renders Community, Pro and Business with Community
  selected by default;
- [x] the default Community path opens or creates a workspace without checkout;
- [x] the account menu exposes an accessible profile editor;
- [x] display-name changes are authenticated, CSRF-protected, validated and
  persisted by the API;
- [x] profile updates refresh the visible identity without a page reload;
- [x] changes for users with memberships append organization audit evidence;
- [x] invalid and unauthenticated profile updates fail closed;
- [x] lint, format, typecheck, tests, production builds and cross-browser E2E pass.

## Phase 22 — Live provider activation

Scope: activate the already implemented commercial integrations against
operator-owned test/provider accounts without weakening the fail-closed
boundaries. Stripe resources must remain in test mode, secrets must stay in the
ignored local environment, and AI activation must remain server-side. The AI
adapter supports local Ollama without credentials and optional OpenAI without
changing the deterministic evaluation path.

Exit gate:

- [x] recurring Stripe test prices exist for Pro and Business;
- [x] the Stripe signing secret and price identifiers are injected only into the
  ignored local environment;
- [x] `/api/billing/plans` reports checkout availability for both paid plans;
- [x] an owner can create a real Stripe-hosted test checkout session;
- [x] signed webhook delivery activates the matching organization subscription
  idempotently;
- [ ] replace the operator-provided standard Stripe key with a newly generated,
  least-privilege restricted key and rotate the disclosed credential;
- [x] Ollama runs locally with a machine-appropriate model and no external
  inference account, quota or browser-visible credential;
- [x] the provider adapter keeps OpenAI optional and removes the
  conversation-disclosed OpenAI key from the local environment;
- [x] the targeting copilot returns a schema-valid, suggest-only proposal;
- [x] provider activation and remaining external-account requirements are
  recorded in progress documentation.

## Phase 23 — GitHub repository integration

Scope: connect an organization to repositories through a least-privilege GitHub
App rather than personal access tokens. Installation completion must verify the
GitHub user and installation instead of trusting callback parameters. The first
release synchronizes repository metadata, maps repositories to Switchyard
projects and records signed webhook activity; source scanning, automatic pull
requests and status checks remain explicit follow-on capabilities.

Exit gate:

- [x] owner/admin users can begin a GitHub App installation with a short-lived,
  single-use state bound to their user and Switchyard organization;
- [x] installation completion exchanges the GitHub authorization code
  server-side and proves the user can access the supplied installation before
  persisting it;
- [x] app and installation tokens are generated server-side, short-lived and
  never stored or returned to the browser;
- [x] synchronized repositories are tenant-scoped, unique by GitHub repository
  identity and may be mapped only to projects in the same organization;
- [x] webhook deliveries require `X-Hub-Signature-256`, are idempotent by
  delivery ID and append bounded organization audit evidence;
- [x] disconnect, synchronization and project mapping are restricted to
  owner/admin roles and cross-tenant access returns not-found;
- [x] the authenticated dashboard provides configured, empty, connected,
  syncing, error and disconnect states with keyboard-accessible controls;
- [x] configuration, GitHub App permissions, callback/webhook setup, security
  boundaries and unimplemented follow-on capabilities are documented;
- [x] migration, API tests, lint, typecheck, production builds and relevant E2E
  checks pass.

## Phase 24 — Post-auth workspace routing

Scope: make authentication enter the product instead of replaying onboarding.
The last accessible organization should open at its overview, with the first
accessible organization as a deterministic fallback. `/organizations` remains
the explicit switch/create/invitation surface, while plan selection stays in
Billing and the account menu instead of being duplicated in the workspace
selector.

Exit gate:

- [x] normal sign-in routes directly to an accessible organization overview;
- [x] the most recently opened accessible organization is preferred;
- [x] accounts without organizations still reach workspace creation;
- [x] paid acquisition intent reaches the selected organization's Billing page;
- [x] `/organizations` no longer repeats the three-plan catalog;
- [x] explicit workspace switching, creation and invitation acceptance remain
  available and keyboard accessible;
- [x] lint, typecheck, tests, builds and cross-browser E2E pass.

## Phase 25 — Single-port shareable dashboard

Scope: make the complete dashboard work through one browser origin so a VS Code
forwarded port, tunnel or reverse proxy does not leave authentication pointing
at the visitor's `localhost:8080`. Browser API calls use relative `/api` routes;
the Next.js server proxies them to the private API service. Direct API exposure
remains available for local diagnostics and provider webhooks.

Exit gate:

- [x] browser API and CSRF requests default to the current web origin;
- [x] Next.js proxies `/api/*` to a configurable server-only API origin;
- [x] Docker builds resolve the private Compose API hostname without exposing it
  to browser JavaScript;
- [x] login, sessions, organizations and dashboard navigation work through port
  `3000` alone;
- [x] local development and optional explicit external API origins remain
  supported;
- [x] deployment/share documentation explains the single-port workflow;
- [x] lint, typecheck, tests, builds and cross-browser E2E pass.

## Phase 26 — Secure checkout-return recovery

Scope: handle a hosted-payment return whose browser session no longer belongs
to the organization that started Checkout. Tenant isolation must continue to
return not-found, while the web experience replaces the indefinite billing
skeleton with a clear account-recovery path. The return query is navigation
context only; it must never be treated as proof of payment or used to expose a
foreign organization's billing state.

Exit gate:

- [x] successful and cancelled Checkout returns still load normal Billing when
  the current account can access the organization;
- [x] a foreign or stale organization return renders a dedicated recovery
  experience instead of a raw not-found error and skeleton;
- [x] the recovery view identifies only the current account, exposes no foreign
  organization or subscription data, and explains that signed webhooks remain
  the payment source of truth;
- [x] the user can continue to an accessible workspace, choose another
  workspace, or securely sign out and authenticate with the account that
  started Checkout;
- [x] API errors expose structured HTTP status to trusted client code instead of
  relying on translated or provider-specific error text;
- [x] the mismatch path is keyboard accessible, responsive, reduced-motion safe
  and covered by cross-browser E2E;
- [x] lint, typecheck, tests and production builds pass and progress
  documentation records the observed root cause.

## Phase 27 — Tenant-aware onboarding and integration recovery

Scope: remove the remaining dead ends exposed by an empty paid workspace,
foreign deep links and a GitHub callback opened without a valid installation
context. Backend not-found responses remain intentionally indistinguishable,
while the authenticated product provides safe recovery without claiming that a
foreign resource exists. The AI targeting copilot becomes discoverable before a
user already knows to open a flag.

Exit gate:

- [x] the application shell validates organization access before rendering a
  nested page and replaces foreign/stale workspace errors with safe recovery;
- [x] recovery identifies only the current account and its authorized
  organizations, with links to continue, switch workspace or sign in again;
- [x] an empty project inventory explains the real project → flag → AI workflow
  and provides a direct, accessible creation path;
- [x] project creation enters the new project immediately so the next required
  flag step is visible instead of returning to a generic inventory;
- [x] the current paid workspace contains a real project and feature flag
  created through authenticated product APIs, making the local Ollama copilot
  reachable without cross-tenant links;
- [x] the same-origin web proxy respects the bounded local-inference timeout
  instead of terminating cold Ollama requests at its shorter default, and
  non-JSON upstream failures remain actionable;
- [x] an incomplete GitHub callback returns to the authenticated organization's
  integration setup, explains that the URL must not be opened directly and
  retains the server-side token boundary;
- [x] GitHub App registration and secret injection remain honestly marked as an
  operator-owned external prerequisite;
- [x] lint, typecheck, tests, production builds and cross-browser E2E pass.

## Phase 28 — Live GitHub App activation

Scope: activate the documented GitHub App contract against a real local
installation, support recovery when an app was installed before Switchyard
consumed its callback, and close the repository synchronization persistence gap
found only after provider authorization.

Exit gate:

- [x] a real least-privilege GitHub App is registered locally with metadata
  read-only access and its credentials remain server-side in ignored local
  configuration;
- [x] setup returns both the installation URL and a state-bound authorization
  URL so an owner/admin can verify an existing installation without reinstalling
  it;
- [x] the callback accepts GitHub's valid authorization response when
  `installation_id` is absent and the API resolves the single accessible
  installation through the authenticated user boundary;
- [x] installation-token creation uses the app's granted metadata permission
  without requesting an invalid explicit metadata-only narrowing;
- [x] new repositories discovered for an existing tracked installation are
  inserted, not misclassified as updates by EF Core;
- [x] the real local installation synchronizes 25 authorized repositories and
  the UI exposes explicit project mapping without assigning an unrelated
  repository automatically;
- [x] the PostgreSQL-backed API suite passes 39/39, including a regression case
  for synchronization into an existing installation with no repository rows;
- [x] the rebuilt API is healthy and authenticated browser validation confirms
  successful provider synchronization.

## Phase 29 — Production operations and enterprise controls

Scope: move the verified local product toward an operated public service without
claiming that third-party infrastructure, independent assurance or enterprise
identity exists before it is configured. Work is split into independently
verifiable delivery slices so provider credentials and destructive operations do
not become one opaque change.

### Slice A — Secure open-source publication and provider hygiene

- [x] generated artifacts are excluded and the complete publication candidate
  passes a secret scan;
- [ ] disclosed Stripe and OpenAI credentials are revoked at their providers;
- [x] a public `Juanexgo/Switchyard` repository is created from the reviewed
  local monorepo;
- [x] GitHub Actions and CodeQL pass on the published `main` branch;
- [x] the GitHub App synchronizes the new repository and maps it explicitly to
  the existing Demo Store Switchyard project;
- [ ] any unused GitHub App private key/client secret is revoked only after the
  active local credential is verified.

### Slice B — Public ingress, delivery and recoverability

- [ ] a stable HTTPS deployment target is selected; ephemeral tunnels are not
  described as production ingress;
- [ ] GitHub and Stripe webhooks use separate public HTTPS endpoints and their
  signatures are verified end to end;
- [ ] provider secrets are injected through the selected platform's secret
  manager rather than committed files or image layers;
- [ ] encrypted backups have documented retention, off-site storage, an explicit
  RPO/RTO and a successful isolated restore drill;
- [ ] alert routing covers evaluation errors/latency, queue age, worker failure,
  database health and webhook failures.

### Slice C — Identity and database defense in depth

#### 29C-1 — Account MFA

- [x] TOTP enrollment requires recent password confirmation and the initial
  authenticator code before activation;
- [x] authenticator secrets are encrypted at rest with a deployment-provided
  key and are never returned after the pending enrollment expires;
- [x] password login creates a short-lived, rate-limited MFA challenge instead
  of a session when MFA is active;
- [x] recovery codes are displayed once, hashed independently at rest and
  consumed atomically;
- [x] disabling MFA or regenerating recovery codes requires password plus an
  active second factor, revokes other sessions and writes tenant audit events;
- [x] backend, frontend and cross-browser tests cover enrollment, login,
  recovery and failure behavior.

#### 29C-2 — Enterprise OIDC/SSO

- [ ] one enterprise OIDC provider is selected and tenant/domain binding,
  account linking, role mapping and break-glass behavior are tested;
- [ ] authorization code plus PKCE, state, nonce, issuer/audience validation and
  key rotation are exercised without accepting identity data from the browser.

#### 29C-3 — PostgreSQL RLS

- [ ] RLS policies cover every tenant-owned table, the runtime database role
  cannot bypass them, and cross-tenant integration tests exercise both the
  application filters and database policies;
- [ ] tenant context is transaction-scoped, fails closed when absent and has a
  separate migration/worker strategy for privileged maintenance.

### Slice D — External assurance, hosted inference and repository intelligence

- [ ] an independent qualified assessor executes a signed rules-of-engagement
  penetration test and Switchyard tracks findings through remediation and retest;
- [ ] production Ollama runs on a private capacity-managed service, or a hosted
  provider is selected with explicit retention, quota, timeout and cost controls;
- [ ] GitHub Contents and Checks permissions receive a separate least-privilege
  review before flag-reference analysis, Checks and pull-request annotations are
  implemented;
- [ ] sustained load/soak testing records capacity, saturation, failure behavior
  and recovery, and a clean-clone release rehearsal passes on isolated volumes.

## Supplied design reference

The visual source is Stitch project `10179485704176447231`, titled **Switchyard
Feature Management Platform**. Its screen IDs and implementation guidance are
recorded in `docs/design-system.md`. The Stitch MCP was not available in the
active toolset during Phase 0 and its bare HTTP endpoint returned `405`; therefore
the attached 3,127-line exported HTML/code bundle was used as the auditable input.
No hosted image URL was invented.

The supplied HTML is a visual/product reference, not production-ready source. It
contains concepts for login/onboarding, organization selection, projects and
environments, flag inventory/detail/rules, API keys, team members, and audit
metrics. Reusable visual direction: Inter plus JetBrains Mono, dense enterprise
layout, restrained neutral surfaces, explicit environment/status colors,
responsive navigation, timelines, tables, filters, and bento-style metrics.

Phase 6 decomposed the reference into accessible metric summaries, responsive
tables, filters, and real data. CDN Tailwind, duplicate font imports, placeholder
charts, static data, `href="#"`, and purely visual controls were not copied.
