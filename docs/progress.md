# Progress

Last updated: 2026-08-06

## Current status

**Phase 25 — Single-port shareable dashboard: verified locally.**
Dashboard authentication, management APIs and the demo store now work through
the web origin on port 3000. A forwarded VS Code port no longer sends visitors
to their own `localhost:8080`.

## Phase 7 verification

- 26 PostgreSQL-backed .NET tests pass, including tenant/RBAC denials, rollback,
  rollout durability, analytics behavior and fail-closed production configuration.
- Node, React and OpenFeature suites pass for contracts, bounded retry, cached fallback,
  outage behavior and SSE reconnection.
- All six Playwright browser executions pass in Chromium and Firefox. Keyboard login and primary
  dashboard/demo flows have zero Axe serious/critical findings.
- The container-network load gate passed twice: 500/500 HTTP 200; p95 68 ms on the
  existing stack and 28.8 ms in the fresh-volume rehearsal (250 ms CI ceiling).
- npm and NuGet report no known vulnerable packages. Gitleaks 8.30.1 reports no leaks
  after excluding only Git-ignored build/test artifacts in `.gitleaks.toml`.
- A custom PostgreSQL backup was validated, restored to the same database, and API/
  worker health passed after the guarded restart.

## Phase 8 verification

- `scripts/rehearse-release.sh` rebuilt images, started new PostgreSQL/Redis volumes,
  passed load plus cross-browser E2E, removed only the temporary project, and restored
  the original eight-service stack healthy.
- Real running-app captures are committed for flag/rules/rollouts, metrics/audit and
  the reactive demo store; `pnpm portfolio:capture` reproduces them.
- Tagged releases build four versioned GHCR images with OCI labels, SBOM and provenance.
- README, v0.1.0 notes, demo script and interview talking points match verified behavior.

## Post-release dashboard polish

- Added a sticky context bar with real organization/project data and environment
  switching that stays synchronized with the flag editor.
- Added a keyboard command palette (`Ctrl/Cmd + K`), persisted light/dark theme,
  responsive context controls and a real sign-out action.
- Extended cross-browser E2E coverage for environment changes, command search and
  theme accessibility; Chromium and Firefox pass with zero serious/critical Axe findings.
- Refreshed the portfolio screenshots from the running application.

## Phase 9 verification

- Visual rule building supports ordered rules, AND/OR logic, all implemented
  condition operators, typed outcomes, variants and deterministic percentages.
- Team members use the real membership API; owner/admin constraints and last-owner
  protection remain enforced server-side.
- Invitations, acceptance and role changes now append organization audit events.
- Login includes local-provider password recovery/reset without disclosing whether
  an account exists.
- Native browser confirmations were replaced on flag, rollout, project and key
  operations with accessible product dialogs and success notifications.
- Flags and audit activity are filterable; metrics include a real persisted-event
  traffic distribution rather than placeholder chart data.
- The organization portal now combines workspace selection, account context, guided
  creation and real invitation-token acceptance.
- Owners/admins can list, resend and revoke pending invitations and remove members;
  the API preserves owner/admin boundaries and rejects removal of the final owner.
- Projects, environments and flags all expose their reversible archive lifecycle,
  while each immutable flag version displays its persisted structured diff.
- The final local verification passes the .NET build and all 24 integration tests,
  workspace lint/typecheck/tests, and optimized production builds.

## Phase 10 verification

- Persistent login lockout, unknown-account timing work, password policy, password
  change and session inventory/revocation are enforced in the API and covered by
  PostgreSQL-backed tests. The .NET suite now passes 26/26 tests.
- Production startup rejects weak secrets, demo seed, automatic migrations,
  non-HTTPS public origins, non-TLS PostgreSQL/Redis/OTLP and missing metrics
  authentication. Auth responses are non-cacheable; HSTS, CSP, frame, referrer,
  capability and request-size controls are active.
- Web and demo images execute as the unprivileged `node` user. CodeQL and
  Dependabot supplement the existing dependency audit, Gitleaks, SBOM and
  provenance workflows.
- Next.js and `sharp` were advanced to patched supported versions. `pnpm audit`
  and NuGet transitive audit report no known vulnerabilities.
- Purposeful navigation, dialog, live-state, metric and checkout transitions avoid
  opacity/layout races and collapse under `prefers-reduced-motion`.
- Workspace lint, strict typecheck, Vitest/SDK tests and optimized builds pass.
  The API build has zero warnings/errors.
- 26/26 PostgreSQL-backed .NET tests pass. Final E2E passes 8/8: the management,
  accessibility, theme, team, overview/security and live SDK journeys all pass in
  Chromium and Firefox with zero serious/critical Axe findings.
- The final load gate completed 500/500 evaluations at HTTP 200, p95 27.9 ms and
  approximately 1,068 requests/second on the running local stack.
- `docs/prompt-compliance.md` records each original requirement as met, exceeded or
  intentionally operational/roadmap rather than relying on a blanket claim.

## Phase 11 verification

- `switchyard-python` provides typed value/detail evaluation, merged contexts,
  context-aware cache, bounded timeout/retry, stale/caller fallback, polling,
  authenticated SSE refresh, connection/change listeners, logging and idempotent
  shutdown with no runtime dependencies on Python 3.11+.
- Six isolated Python tests pass; the opt-in live contract also passes against the
  seeded Compose API for 7/7 total executions. Wheel construction, installation and
  import smoke checks pass.
- The Node provider passes four tests through the official OpenFeature server SDK,
  covering typed resolution, metadata, lifecycle, standard reason/error mappings
  and configuration/stale/error/ready events. The requirement matrix clearly
  distinguishes repository evidence from upstream certification.
- CI tests Python 3.11 and 3.14, CodeQL includes Python, and Dependabot monitors the
  Python package alongside npm, NuGet, Docker and Actions dependencies.
- Dashboard and demo motion now communicates skeleton loading, selection, list
  entry, metrics, command results, product discovery and checkout progression.
  Targets remain spatially stable and the global reduced-motion contract collapses
  every animation.
- A canceled-login transport regression now has bounded CSRF/auth requests and one
  network-only retry. The rebuilt Compose stack passes 8/8 Chromium/Firefox E2E
  executions with no serious/critical Axe findings.
- Workspace lint, strict typecheck, all TypeScript/Python/.NET tests and optimized
  builds pass. Dependency audits report no known pnpm or NuGet vulnerabilities.
- The final load gate completed 500/500 HTTP 200 evaluations, p95 15.6 ms and
  approximately 1,423.5 requests/second on the running local stack.

## Phase 12 verification

- The first viewport now explains the real Switchyard flow, exposes SDK transport
  state and lets visitors change targeting identity, country and plan without
  refreshing or redeploying the store.
- The recommendation text flag now changes product ranking. Checkout evaluation
  reason, source, variant and version appear in a live decision receipt and a
  control-plane-to-interface delivery trace.
- Browser SDK traffic uses only `/gateway/api/sdk/evaluate` and
  `/gateway/api/sdk/stream`. The Next.js server injects the environment key at
  runtime; production bundle and image inspection find no `sy_sdk_` credential.
- The gateway accepts only JSON evaluation requests, enforces a 32 KiB body limit,
  disables caching, returns bounded upstream failures and preserves authenticated
  SSE propagation. Browser headers restrict framing, content sniffing,
  capabilities, opener sharing and CSP resource origins.
- A bespoke Switchyard Live Store social preview and metadata match the finished
  commerce/release-delivery visual system.
- Workspace lint, strict typecheck, Node/React/OpenFeature tests and production
  builds pass. pnpm and NuGet report no known vulnerable dependencies.
- Final E2E passes 8/8 in Chromium and Firefox. Premium desktop/responsive flows,
  same-origin SDK requests, proxy rejection contracts and the complete interface
  have zero serious/critical Axe findings; all motion collapses for reduced motion.

## Phase 13 verification

- `/` now carries a premium, responsive commercial identity with ES/EN messaging,
  direct sign-in/demo routes and a product-specific evaluation narrative.
- The offer is explicit: Community self-hosted is available, Switchyard Cloud is
  early access, and Private Cloud/BYOC is a design-partner direction.
- Pricing direction is organization/project/capacity based rather than targeted-user
  billing; no unvalidated Cloud/BYOC price or support SLA is presented as active.
- OpenFeature evidence, Node/React/Python SDKs, deterministic targeting,
  audit/versioning and rollback are visible proof points tied to repository behavior.
- Login, README, demo script, compliance report and the new commercial-direction
  document use the same category and LATAM narrative.
- The public route and social image include dynamic origin-aware metadata and
  browser security headers. The production image serves the preview asset.
- Workspace lint, strict typecheck, TypeScript tests and both Next.js production
  builds pass. Cross-browser E2E passes 10/10 with zero serious/critical Axe
  findings; the public animation contract collapses under reduced motion.

## Phase 14 verification

- Public navigation now includes Security/Seguridad and the offer presents six
  implemented control areas: tenant isolation, protected credentials, abuse
  controls, immutable traceability, supply-chain automation and secure operations.
- Four service lines show explicit availability: included security baseline,
  early-access adoption/migration, design-partner BYOC hardening and roadmap
  incident readiness.
- Community, Team Cloud and Private Cloud plan narratives reference the matching
  security service without implying an operational SLA.
- README, security and go-to-market documentation record the same availability
  boundaries without presenting certification, managed SOC or 24/7 incident
  response as included services.
- Workspace lint, strict typecheck, TypeScript tests and both Next.js production
  builds pass. Cross-browser E2E remains 10/10 with zero serious/critical Axe
  findings and reduced-motion coverage.

## Phase 15 verification

- `Security center` appears in primary organization navigation and command search
  with an organization-qualified deep link.
- The authenticated route loads the current organization role, account/session
  inventory and recent audit records from existing protected APIs.
- Readiness actions route to real password/session, team/RBAC, audit/metrics and
  project/environment-key surfaces.
- Six implemented protection layers and four availability-labeled security
  services are visible without presenting roadmap services as active operations.
- The rebuilt Compose web/API stack is healthy. Workspace lint, strict typecheck,
  TypeScript tests and production builds pass; cross-browser E2E remains 10/10
  with zero serious/critical Axe findings and reduced-motion coverage.

## Phase 16 verification

- The Security Center exposes four explicit engagement packages: web/API,
  identity and multi-tenant, cloud/BYOC, and remediation retest.
- The service journey covers scope and ownership verification, written rules of
  engagement, controlled execution, reporting, remediation guidance and retest.
- The accessible scope builder prepares an engagement workspace. Its runner
  performs bounded reachability, transport, header, disclosure and error-path
  checks against the fixed Demo Store lab target and renders the evidence.
- The API accepts a registry identifier rather than a URL, requires owner/admin
  RBAC plus CSRF and written-authorization confirmation, rate limits execution,
  and records the result summary in the tenant audit trail.
- Public and authenticated surfaces identify pentesting as a design-partner
  service requiring written authorization, without claiming an automated attack
  engine, certification, managed SOC or 24/7 response.
- Playwright passes 10/10 in Chromium and Firefox, including creation of the
  engagement brief, reduced-motion coverage and zero serious/critical Axe
  findings.
- Workspace lint, strict typecheck, TypeScript tests and production builds pass;
  the PostgreSQL-backed .NET suite passes 26/26 and the rebuilt Compose web/API
  stack is healthy.

## Phase 17 verification

- `localhost:3000` serves the commercial site, authenticated control plane and
  `/demo-store`; port 3001 remains internal to Compose.
- Public Community and Team Cloud CTAs start account creation directly. Team
  intent, US$149 organization/month pricing and the remaining checkout step stay
  visible through registration and workspace selection.
- Registration issues no session before OTP verification. Codes are
  HMAC-SHA256-protected at rest, expire after 10 minutes, stop after five
  failures and enforce a one-minute resend cooldown.
- The file email sender exposes the generated code only as a labeled
  Development preview. Testing and production omit it; production startup
  requires Resend credentials and a verified sender.
- Billing is owner-only and CSRF-protected. Card collection stays in Stripe
  Checkout, while a timestamped signed/idempotent webhook is the only path that
  activates the persisted subscription and appends billing audit evidence.
- Workspace lint, strict typecheck, TypeScript/SDK tests and both Next.js
  production builds pass. The PostgreSQL-backed .NET suite passes 28/28 and an
  idempotent 746-line migration script is generated successfully.
- The rebuilt Colima Compose stack is healthy. Playwright passes 14/14 across
  Chromium and Firefox, including OTP delivery/preview, Team signup intent,
  billing, the unified store, reduced motion and zero serious/critical Axe
  findings.

## Phase 18 verification

- The public experience now uses a calm, conversation-led product narrative with
  an original Switchyard identity and a deterministic evaluation preview.
- Community (US$0), Pro (US$49/org/month) and Business
  (US$149/org/month) have distinct audiences and capabilities on both public and
  authenticated billing surfaces. Pro and Business use separate Stripe price
  identifiers and fail closed until configured.
- Registration preserves Pro/Business intent and the native one-time-code input
  now renders six animated, accessible progress cells with a reduced-motion path.
- The flag editor includes a suggest-only AI targeting copilot. The server sends
  bounded release intent through the Responses API, validates strict structured
  output against the flag type and targeting allowlists, and never publishes a
  change without the normal human-reviewed immutable-version workflow.
- AI credentials stay server-side; tenant membership, RBAC, CSRF, rate limiting,
  request bounds and audit evidence protect the endpoint. Runtime flag decisions
  remain deterministic and never depend on the model provider.
- Workspace format, lint, strict typecheck, TypeScript/SDK tests and both Next.js
  production builds pass. The PostgreSQL-backed .NET suite passes 33/33.
- The rebuilt Colima Compose stack is healthy. Playwright passes 14/14 across
  Chromium and Firefox, including OTP, subscription intent, AI configuration
  boundaries, authenticated product journeys, reduced motion and zero
  serious/critical Axe findings.

## Phase 19 verification

- The exposed top-bar sign-out button is replaced by a reusable account command
  menu on organization selection and every authenticated workspace page.
- The identity trigger shows initials, name and email; the popover groups Plans &
  subscription, Account security, Switch workspace and Sign out with animated,
  keyboard-accessible behavior and restored focus on Escape.
- Subscription intent continues through OTP and organization selection. The
  destination Billing page now starts the selected Pro/Business Stripe Checkout
  exactly once when that plan is configured.
- Without Stripe credentials, Billing renders a specific final-step status and
  keeps checkout disabled instead of creating a fake payment experience.
- Workspace lint, strict typecheck, SDK tests, production builds and the
  PostgreSQL-backed .NET suite (33/33) pass.
- The rebuilt Colima Compose stack is healthy. Playwright passes 14/14 across
  Chromium and Firefox with the menu open, checkout progress, reduced motion and
  zero serious/critical Axe findings.

## Phase 20 verification

- `/organizations?subscribe=pro` now renders Community, Pro and Business from the
  API plan catalog rather than only repeating the incoming plan intent.
- Each option includes price, audience and key capabilities. The current choice
  has a visible selected state and `aria-pressed` semantics.
- Plan changes update the URL in place. Community explicitly skips payment and
  opens the selected workspace; Pro and Business retain the existing Billing and
  hosted-checkout handoff.
- Existing and newly created organization links derive their destination from
  the active plan, so changing the card immediately changes the next step.
- Workspace lint, strict typecheck, SDK tests, production builds and the
  PostgreSQL-backed .NET suite (33/33) pass.
- The rebuilt Colima Compose stack is healthy. Playwright passes 14/14 across
  Chromium and Firefox with plan switching, URL persistence, reduced motion and
  zero serious/critical Axe findings.

## Phase 21 verification

- The base `/organizations` route now renders the API-backed Community, Pro and
  Business selector without requiring a subscription query string. Community is
  the explicit safe default and continues directly to the product without checkout.
- The premium account menu now opens an accessible profile editor with a live
  identity preview, editable display name and read-only verified email boundary.
- `PATCH /api/auth/me` authenticates the session, enforces CSRF, trims and validates
  the display name, persists the change and emits `user.profile.updated` audit
  evidence for every active organization membership.
- Successful updates refresh the account identity in place; malformed and anonymous
  requests fail closed. The email identity remains deliberately non-editable until a
  separate reverification workflow exists.
- Workspace lint, strict typecheck, SDK tests, production builds, .NET formatting and
  the PostgreSQL-backed .NET suite (34/34) pass.
- The rebuilt Colima Compose stack is healthy. Playwright passes 14/14 across
  Chromium and Firefox with default plan discovery, profile editing, reduced-motion
  handling and zero serious/critical Axe findings.

## Phase 22 provider activation — partial verification

- The operator-owned Stripe account now contains test-mode Switchyard Pro and
  Business products with recurring monthly prices of US$49 and US$149.
- Stripe secret material, price identifiers and the local listener signing secret
  exist only in the Git-ignored `.env`, whose local permissions are restricted to
  the owner.
- The rebuilt API reports checkout availability for both paid plans. An
  authenticated owner created a real hosted session at `checkout.stripe.com`.
- A Stripe CLI `checkout.session.completed` delivery reached the local webhook
  with a valid signature, activated the verification workspace as Pro, appended
  billing audit evidence and stored the provider event. Replays returned the
  duplicate result and did not apply another subscription mutation.
- API, PostgreSQL and Redis are healthy after provider activation.
- The current Stripe key is suitable only for this temporary test activation. It
  was delivered through conversation text and therefore must be rotated; the
  hardened state requires a newly generated restricted key with only Checkout
  Sessions and Customer Portal write access.
- AI inference now defaults to local Ollama `0.24.0` with `qwen3:4b` on the
  Apple M2 host. The model uses Metal, requires no hosted inference account,
  credits, quota or provider credential, and remains outside the evaluation hot
  path.
- The API uses Ollama's native structured-output contract over the
  `host.docker.internal` development bridge. The host keeps Ollama on its
  default loopback binding; the API container successfully resolved the model
  registry and completed inference.
- A real authenticated targeting request produced a schema-valid boolean
  proposal for `plan=pro AND country=mx` in 9.4 seconds on a warm call. The
  response identified `ollama`/`qwen3:4b`, returned `applied:false`, appended
  `ai.targeting.suggested` audit evidence and left development, staging and
  production at version 1 with no published rules.
- OpenAI remains an optional provider-neutral adapter. The
  conversation-disclosed OpenAI credential was removed from the local
  environment; managed inference requires a fresh secret and active provider
  quota if an operator chooses it later.
- The post-adapter PostgreSQL-backed .NET suite passes 36/36. Full monorepo
  lint, TypeScript checks, SDK tests and production builds pass; .NET build,
  Compose configuration and rebuilt local API/web health checks also pass.

## Phase 23 GitHub repository integration — verified locally

- The organization dashboard now has a dedicated GitHub destination with
  premium configured, empty, connected, syncing, failure and disconnect states.
  When the deployment has no GitHub App credentials it explains the operator
  boundary instead of offering a fake connection.
- Installation setup uses a 256-bit random state stored only as a SHA-256 hash,
  expires after ten minutes and is bound to both the Switchyard user and
  organization. Callback state is single-use.
- Completion exchanges the authorization code server-side, proves the GitHub
  user can access the supplied installation, inspects the app installation and
  synchronizes repositories with temporary app/installation credentials. No
  GitHub token is persisted or sent to the browser.
- Repository rows and optional project mappings are tenant-qualified. Owner/admin
  authorization is enforced in the API for setup, synchronization, mapping and
  disconnect; foreign-tenant access returns not-found.
- Webhooks require `X-Hub-Signature-256`, use a fixed-time HMAC comparison and
  deduplicate `X-GitHub-Delivery`. Accepted installation/repository activity
  updates metadata and appends bounded organization audit evidence.
- A reproducible EF Core migration adds installations, repositories, setup
  states and webhook deliveries with foreign keys and uniqueness constraints.
  Compose and both environment templates expose only server-side configuration.
- The PostgreSQL-backed .NET suite passes 39/39, including the published GitHub
  webhook signature vector, state replay rejection, installation ownership,
  synchronization, mapping, tenant denial and webhook idempotency.
- Monorepo lint, strict TypeScript, SDK tests, optimized builds, .NET formatting,
  Compose configuration and `git diff --check` pass. Cross-browser Playwright
  passes 14/14 sequential executions with the GitHub route, reduced-motion
  behavior and zero serious/critical Axe findings.
- The rebuilt local API and web containers are healthy. The authenticated
  browser validation shows the GitHub route with no console errors.

## Phase 24 post-auth workspace routing — verified locally

- Normal sign-in now resolves the user's organizations and opens an organization
  Overview directly instead of replaying workspace and subscription onboarding.
- The last organization opened in that browser is preferred only when it remains
  in the authenticated user's accessible organization set; otherwise the first
  authorized organization is used. A stale or foreign local identifier cannot
  cross the API tenant boundary.
- Accounts with no organizations still land on workspace creation. A Pro or
  Business acquisition intent routes an existing organization to its Billing
  handoff and remains attached to a newly created organization when none exists.
- `/organizations` is now an explicit switch/create/invitation surface. The
  duplicated Community, Pro and Business cards were removed; plan management
  remains in Billing and the account menu.
- The rebuilt web image passes its production Next.js build. Browser validation
  confirms direct `/overview` routing, the simplified selector and zero console
  errors. Playwright passes 14/14 in Chromium and Firefox with accessibility and
  reduced-motion coverage.

## Phase 25 single-port sharing — verified locally

- Browser API configuration now defaults to relative `/api` requests. Next.js
  proxies those requests to the server-only `SWITCHYARD_API_INTERNAL_URL`, which
  resolves to `http://api:8080` inside Compose.
- The production browser assets contain no `localhost:8080` reference. Port 8080
  remains useful for local diagnostics and provider webhooks but is no longer
  required by a dashboard visitor.
- CSRF initialization through `http://localhost:3000/api/auth/csrf` returns
  `204` and forwards the session-compatible cookie. A real browser login through
  port 3000 reaches the authenticated Overview with no console errors.
- Docker and environment templates document same-origin as the default while
  retaining an explicit split-origin escape hatch.
- Playwright passes 14/14 in Chromium and Firefox and now asserts that every
  authenticated dashboard API request has the same origin as the page. Web lint,
  strict TypeScript and both local and container production builds pass.

## Phase 26 secure checkout-return recovery — verified locally

- A real Stripe Checkout completed and its signed webhook activated the intended
  organization as Pro. The browser subsequently returned while authenticated as
  a different user, so the tenant-scoped organization and Billing endpoints
  correctly returned not-found; payment processing itself did not fail.
- Hosted-checkout returns now hold organization content behind an explicit
  access check. An accessible organization renders normal Billing, while a
  foreign or stale organization renders a dedicated recovery experience instead
  of an indefinite skeleton and raw API error.
- The recovery experience names only the currently authenticated account. It
  does not reveal the foreign organization's name, existence, plan or provider
  state, and makes clear that the untrusted `checkout` query cannot activate a
  subscription; the signed, idempotent webhook remains authoritative.
- Users can continue to an authorized workspace, open the workspace selector or
  securely end the current session and authenticate with the account that
  started Checkout.
- The browser API helper now preserves HTTP status in a typed `ApiError`, so
  recovery is based on an authenticated `404` boundary rather than localized
  display text.
- Web lint, strict TypeScript and local/container production builds pass.
  Workspace SDK/OpenFeature tests pass, and Playwright passes 14/14 in Chromium
  and Firefox with the mismatch path, keyboard semantics, reduced motion and
  zero serious/critical Axe findings.

## Phase 27 tenant-aware onboarding and integration recovery — verified locally

- The application shell now verifies organization, project and flag access
  before rendering nested product routes. A stale or foreign deep link keeps the
  backend's indistinguishable not-found boundary but replaces the generic error
  with account-safe recovery to an authorized workspace, workspace selection or
  a fresh sign-in.
- Empty paid workspaces now explain and guide the real Project → Flag →
  Switchyard AI path. Project creation enters the project, flag creation enters
  the flag editor, and an AI onboarding marker scrolls users to the suggest-only
  targeting copilot instead of requiring prior product knowledge.
- A real Demo Store project and `new-checkout` flag were created through the
  authenticated local product flow in the current paid workspace. The copilot
  visibly identifies local Ollama and `qwen3:4b`; it proposes validated rules
  for review and never publishes configuration without a separate explicit
  product action.
- The same-origin Next.js proxy now permits the API's bounded 120-second
  inference window. Before this fix, Next.js terminated a cold local Ollama
  request at its 30-second proxy default and the browser displayed a generic
  failure. A post-fix request through port 3000 returned HTTP 200 from Ollama
  with one validated targeting rule and no automatic configuration change.
- Opening the GitHub callback directly or returning without a valid, unexpired
  setup state now explains the missing authorization context and returns the
  authenticated account to its organization's GitHub setup. Tokens remain
  server-side. At this phase boundary, real installation remained an
  operator-owned prerequisite; Phase 28 records its subsequent local activation.
- Web lint, strict TypeScript, production build, workspace tests and
  `git diff --check` pass. Playwright passes 14/14 in Chromium and Firefox,
  covering the empty-workspace onboarding, AI discovery, incomplete GitHub
  callback and foreign project recovery.
- A full local disk temporarily corrupted a Docker build layer. Only explicit,
  regenerable Colima, Go, node-gyp, Homebrew and Docker build caches were
  removed; no database volume or application data was deleted. The web image
  was rebuilt without cache, 11.38 GB of Docker build cache was reclaimed, and
  the web, API, PostgreSQL and Redis services returned healthy/running.

## Phase 28 live GitHub App activation — verified locally

- A real local GitHub App installation for the authenticated operator now
  completes through the same state-bound server flow used by the product. App
  ID, client secret, private key and webhook secret remain in ignored local
  server configuration and are never returned to the browser.
- Existing installations can be recovered through the GitHub user authorization
  flow. When GitHub omits `installation_id`, the API resolves the accessible
  installation only after exchanging the short-lived user code and requires one
  unambiguous match for the configured app.
- GitHub metadata permission is read-only. Installation-token creation inherits
  that registered permission; it does not send an invalid explicit metadata
  narrowing that GitHub rejects.
- The first live repository synchronization exposed and fixed an EF Core state
  classification defect: repositories discovered for an already tracked
  installation are now explicitly marked as new rows. The same fix applies to
  signed repository webhooks.
- Authenticated browser validation imported 25 authorized repositories, updated
  the last-synchronized state and rendered the mapping controls without API
  errors. No unrelated repository was automatically mapped to Demo Store.
- The PostgreSQL-backed .NET suite passes 39/39. Its GitHub journey now deletes
  the initial repository rows and proves that a later sync recreates them for an
  existing installation. The rebuilt Compose API reports healthy.
- Localhost cannot receive GitHub webhooks without a public HTTPS tunnel.
  Manual synchronization is live; signed webhook delivery remains an explicit
  deployment prerequisite rather than a claimed local capability.

## Phase 29 production operations — publication slice in progress

- The complete initial publication candidate contains 183 source,
  infrastructure, documentation and portfolio files. Generated .NET/Python
  artifacts and local provider configuration are excluded. Gitleaks 8.28.0
  scanned the exact Git index with no findings before publication.
- The public repository `Juanexgo/Switchyard` now exists with `main` at commit
  `e93ad7a`. The local checkout tracks its HTTPS origin.
- The installed metadata-only GitHub App synchronized the new repository and
  Switchyard maps it explicitly to the existing Demo Store project.
- The first remote CI run proved .NET 39/39, Python 3.11/3.14 and Gitleaks, but
  failed the TypeScript job on a newly published high-severity
  `brace-expansion` advisory inherited through ESLint plugins. The compatible
  mitigation keeps supported ESLint 9 and resolves legacy `minimatch@3.1.5` to
  patched `minimatch@10.2.6`; local lint and `pnpm audit --audit-level high`
  both pass after the change.
- The next clean Linux CI run passed CodeQL, dependency audit, containers,
  Gitleaks, .NET, Python, TypeScript and the load test. E2E then exposed two
  environment assumptions: the non-root API could not write a host bind-mounted
  mail outbox, and billing tests assumed Stripe secrets existed in CI.
- The development outbox is now a Docker-managed volume owned for the non-root
  API user, the worker waits for the migration-owning API health check, and E2E
  validates both configured and fail-closed Stripe/GitHub states. Local
  Playwright passes 14/14 in Chromium and Firefox, the API suite passes 39/39,
  all workspace lint/typecheck/tests/builds pass and the dependency audit has no
  known vulnerability.
- Published commit `b2c599d` passed GitHub Actions run `30591110573`, including
  clean-clone container builds, basic load and cross-browser E2E. CodeQL run
  `30591110578` passed for JavaScript/TypeScript, C# and Python.
- Provider-side revocation of the disclosed Stripe/OpenAI keys is not claimed:
  OpenAI is already absent from local configuration, but the authenticated
  provider dashboards are not available to the integrated browser and API keys
  cannot revoke themselves. A replacement Stripe key is required before the
  configured test billing credential can be removed without breaking checkout.

## Phase 29C-1 account MFA — verified locally

- Account security now supports TOTP enrollment after password
  reauthentication. The pending secret expires after 10 minutes and activation
  requires the current authenticator code; setup does not silently enable an
  unverified factor.
- Authenticator secrets use AES-256-GCM with authenticated context before
  PostgreSQL storage. Production startup requires `MFA_ENCRYPTION_KEY` to decode
  to exactly 32 bytes; Development/Testing derive an isolated local key only so
  a clean clone remains demonstrable.
- A valid password for an MFA-enabled account returns a hashed, single-use
  five-minute challenge and no session cookie. TOTP login rejects time-step
  replay. Recovery codes are displayed only on issuance, HMAC-hashed at rest and
  atomically consumed once.
- Replacing recovery codes and disabling MFA require password plus a second
  factor, revoke other sessions and emit audit events for each organization
  membership. The settings UI exposes enrollment, manual authenticator setup,
  one-time recovery-code export, replacement and disable operations.
- Migration `20260731015210_AccountMfa` is applied to the local Compose
  PostgreSQL database and the API reports healthy. The .NET suite passes 40/40;
  workspace lint, strict typecheck, tests, production builds, dependency audit,
  formatting and Compose validation pass. Playwright passes 14/14 in Chromium
  and Firefox, including the full email OTP → workspace → TOTP enrollment →
  recovery-code login journey.
- This phase deliberately does not call TOTP phishing-resistant. Enterprise
  OIDC/SSO, WebAuthn/passkeys and PostgreSQL RLS remain separate controls so
  their issuer, tenant-binding and database-role boundaries can be tested
  independently.

## Phase 29C-2 enterprise OIDC/SSO — verified locally

- An organization owner can configure one generic OIDC provider from Settings.
  Switchyard verifies discovery before persistence and never returns the client
  secret after submission; AES-256-GCM protects both that secret and pending
  PKCE verifiers with purpose-separated authenticated contexts.
- Login uses Authorization Code plus PKCE S256, random hashed state and nonce,
  a five-minute expiry and atomic state consumption. The API exchanges the code
  server-side and accepts identity only after signature, issuer, audience,
  lifetime, nonce, verified-email and allowed-domain checks.
- Discovery/JWKS are cached for 15 minutes. A signing-key miss forces one safe
  refresh, and the integration suite exercises a real RSA key rotation rather
  than bypassing token validation.
- Verified identities link by provider subject and email. Optional JIT creates
  password-disabled accounts and memberships; explicit claim values map admin
  or developer, the configured viewer/developer fallback applies otherwise,
  and OIDC can never grant or demote owner.
- Required mode is enforced at the backend membership boundary. It rejects
  password sessions for that tenant while preserving a listed owner only when
  that owner has TOTP MFA. OIDC sessions are provider-bound and foreign resource
  identifiers keep the existing non-disclosing 404 response.
- Migration `20260801012501_EnterpriseOidcSso` is reproducible. The .NET suite
  passes 41/41, including encrypted storage, PKCE, state replay, forbidden
  domains, key rotation, role synchronization and required-policy isolation.
  The dashboard exposes the provider policy and the login page exposes the
  organization-key SSO entry point. Playwright passes 14/14 in Chromium and
  Firefox, including the existing OTP/MFA journey and the new enterprise-login
  and provider-policy surfaces with Axe accessibility checks.

## Development CSP compatibility fix — verified locally

- Dashboard and demo-store CSP now add `unsafe-eval` only while Next.js runs in
  development, removing the React diagnostic console error without weakening
  deployed builds.
- Development responses include the required exception. Fresh production builds
  for both applications omit it; lint, strict typecheck and all workspace builds
  pass. Production E2E assertions now guard against accidentally shipping the
  development-only directive.

## Remaining limitations, not incomplete phases

- The public repository and GitHub-hosted CI now exist and the clean-clone gate
  passes. A signed version tag and package/image release remain separate release
  operations.
- The local repository integration now contacts the registered GitHub App and
  synchronizes repository metadata. A public HTTPS webhook endpoint is still
  required for provider-pushed local updates. Source scanning, checks and
  pull-request automation remain follow-on features because the current App
  requests metadata permission only.
- Production still requires an operator-provided orchestrator, TLS, private networking,
  secret manager, alert routing and isolated backup retention.
- PostgreSQL RLS, WebAuthn/passkeys, SAML/SCIM, upstream OpenFeature catalog endorsement, edge snapshots,
  SDK languages beyond Node/React/Python and an external penetration test are
  roadmap/operational items rather than current claims.
- Generally available Managed Cloud operations, automated BYOC provisioning and a staffed
  commercial support SLA remain go-to-market work, not missing local application
  behavior.
- Real email delivery and hosted payment activation require operator-provided
  Resend/Stripe credentials plus active provider accounts. Live model inference
  works locally through Ollama without hosted quota; optional OpenAI inference
  still requires a fresh provider key and active quota. Missing-provider states
  remain explicit and both response shapes are covered by tests.
