# Testing

The authenticated cross-browser hardening journey also exercises the
Pentesting as a Service workspace. It creates a scope, launches the bounded
assessment against the fixed Demo Store lab target, renders per-check evidence
and confirms that an evidence identifier was created. No arbitrary URL or
executable payload is accepted.

The same journey registers a unique account, proves that no session exists
before email verification, confirms that the local message and development-only
preview contain the same OTP, verifies the account, preserves Pro subscription
intent, opens organization billing and runs the reactive store through the
unified `/demo-store` origin. Chromium and Firefox both cover these flows with
Axe serious/critical filtering.

Phase 18's final browser gate is 14/14 executions: seven scenarios in Chromium
and the same seven in Firefox. The new cases prove that the Development preview
matches the locally delivered OTP and that a Pro CTA opens account creation
with its plan and price intact. The .NET integration suite also validates all
three plans, signed/idempotent webhook activation, fail-closed checkout and the
AI suggestion schema/tenant boundary.
The final PostgreSQL-backed API suite passes 34/34.

Phase 19 keeps the gate at 14/14 and extends the authenticated management
journey with the account command menu, keyboard/Escape focus restoration,
subscription navigation, post-signup checkout progress and the fail-closed
missing-provider state. Axe scans the menu while open in both light/dark and
reduced-motion journeys.

Phase 20 keeps the gate at 14/14 and adds the API-backed plan picker to the
authenticated organization journey. Chromium and Firefox verify that Pro starts
selected from `?subscribe=pro`, Community can be chosen without checkout, the
query string updates and the workspace destination returns to the product.

Phase 21 keeps the gate at 14/14 and verifies that the same API-backed picker is
discoverable on the base `/organizations` route with Community selected. The OTP
registration journey opens the account menu, edits the display name through the
accessible modal and observes the live identity update. The API integration suite
adds persistence, validation, authentication and audit assertions for the profile
endpoint and now passes 34/34.

Phase 23 keeps the browser gate at 14/14 across Chromium and Firefox and adds the
authenticated GitHub integration surface, its honest unconfigured state, callback
URL, keyboard accessibility and Axe checks. The suite runs with one worker because
password hashing and the authorized assessment endpoint intentionally retain their
CPU cost and per-caller rate limit; serial browser projects make the gate
deterministic without weakening those controls.

The PostgreSQL-backed API suite now passes 39/39. GitHub coverage proves hashed,
single-use tenant/user-bound setup state, verified installation completion,
repository synchronization and same-tenant mapping, foreign-tenant not-found,
signed webhook acceptance, invalid-signature rejection and delivery idempotency.
The signature unit case includes GitHub's published HMAC-SHA256 test vector.

Phase 24 keeps the browser gate at 14/14 and changes the authenticated landing
contract. An account with organizations enters an organization Overview directly;
an account without memberships still reaches workspace creation. The management
journey opens the workspace switcher explicitly and proves that the plan catalog is
not duplicated there. Billing remains reachable from the account menu and
organization navigation.

Phase 25 keeps the gate at 14/14 and records every dashboard `/api` request during
the authenticated management journey. Chromium and Firefox prove that login, CSRF,
organization loading and navigation use the current web origin instead of
`localhost:8080`. A direct port-3000 CSRF smoke check also returns `204` with the
proxied cookie contract.

Phase 26 keeps the gate at 14/14 and adds a hosted-checkout return to a stale or
foreign organization while another account is authenticated. Both browsers prove
that no foreign tenant or billing data is rendered, the raw not-found response is
replaced with account recovery, and all recovery actions remain keyboard
accessible and reduced-motion safe.

Phase 27 keeps the gate at 14/14 and extends the account journey from an empty
workspace through project and flag creation into the local Ollama targeting
copilot. Chromium and Firefox also prove that an incomplete GitHub callback
returns to the authorized integration setup and that a foreign project deep link
shows tenant-safe recovery instead of raw not-found text. A same-origin AI
contract additionally verifies that cold local inference can use the API's
bounded timeout and returns HTTP 200 with a validated suggestion without
publishing it.

Phase 28 retains 39/39 PostgreSQL-backed API tests and strengthens the GitHub
contract with a provider-shaped recovery callback that omits `installation_id`.
The repository journey removes the rows created during connection, synchronizes
the already persisted installation again and proves that newly discovered
repositories are inserted correctly. Live authenticated validation against the
locally registered metadata-only GitHub App synchronized 25 repositories.

## Foundation commands

```bash
pnpm lint
pnpm typecheck
pnpm test
pnpm build
dotnet format Switchyard.slnx --verify-no-changes --no-restore
dotnet build Switchyard.slnx -c Release
dotnet test Switchyard.slnx -c Release --no-build --collect:"XPlat Code Coverage"
docker compose build
```

API integration tests require the Compose PostgreSQL service:

```bash
docker compose up -d postgres redis
dotnet test Switchyard.slnx -c Release
```

The integration suite migrates a real `switchyard_test` PostgreSQL database. It covers
session revocation, tenant isolation, RBAC denial, default environments, all four
flag value types, API-key one-time disclosure/hash/rotation, immutable versions,
rollback and audit creation. Test reset uses only the dedicated test database.

Phase 29C-1 expands the PostgreSQL-backed suite to 40 tests. MFA coverage proves
password reauthentication for enrollment, encrypted-secret storage, TOTP
activation, password-only login denial, session issuance only after a second
factor, atomic one-use recovery codes, replacement, disable, other-session
revocation and tenant audit events. Chromium and Firefox also exercise the
complete email verification → workspace → authenticator enrollment → sign-out →
MFA recovery login journey.

Phase 29C-2 expands the PostgreSQL-backed suite to 41 tests. Its in-process OIDC
provider publishes real discovery metadata and rotating RSA JWKS, signs ID
tokens, and records the token exchange. The integration path proves PKCE S256,
hashed one-use state, encrypted client-secret/verifier storage, issuer/audience/
nonce/signature validation, key rotation refresh, domain denial, verified-email
account linking, just-in-time membership creation, role-claim synchronization,
password-disabled SSO-only accounts and required-SSO tenant enforcement with an
MFA-protected owner break-glass path.

Phase 3 expanded the suite to 15 tests. Evaluation coverage includes hash golden
vectors, deterministic distribution over 10,000 identities, AND/OR conditions,
domain/country/plan/custom/semver/date operators, SDK-key isolation, response
contracts, cache hit/invalidation/stale fallback, throwing analytics, and the
parallel baseline recorded in `docs/performance-baseline.md`.

Phase 4 adds Node/Vitest suites for typed API contracts, cache hits, bounded
retry, outage fallback, stale cache, SSE reconnection, and the official
OpenFeature server SDK integration. Phase 11 adds the applicable Provider 0.8.0
requirement matrix plus a dependency-free Python suite for typed contracts,
cache, retry, fallback, polling, SSE refresh, connection state and shutdown.
Opt-in live contracts run the built Node or Python clients against the Compose
API and seeded key. Browser QA also exercises both targeting contexts and a
no-redeploy SSE configuration update. The dashboard also has committed
Playwright E2E.

Phase 12 extends the browser contract for the premium live store. Chromium and
Firefox assert same-origin evaluation/SSE traffic, CSP and frame protections,
415 rejection for non-JSON input, 413 rejection above 32 KiB, real
recommendation ranking, visible targeting decisions and zero serious/critical
Axe findings. A build-artifact check also fails if an `sy_sdk_` credential
appears in the browser bundle or container image configuration.

Phase 5 expands the PostgreSQL-backed .NET suite to 21 tests. Rollout coverage
includes processor reconstruction after a step, missed schedules, idempotent due
checks, UTC normalization, cancellation, stale version/revision conflicts,
foreign-tenant denial, rollback version/audit creation, Redis failure retry, and
the empty-outbox reader regression. Run the Compose propagation contract with:

```bash
pnpm test:rollout-propagation
```

It creates an immediate rollout against seeded data, waits on an authenticated
SDK stream, verifies the worker-persisted version, and reports end-to-end delay.
The final Phase 5 local result was 625.2 ms with the default 500 ms worker poll interval.

Phase 6 added the 22nd PostgreSQL integration test for real evaluation aggregates,
the 168-hour query ceiling, error counts, tenant isolation, and the Prometheus
scrape contract. Local smoke verification also asserts Prometheus reports the API
target as `up=1`, Grafana provisions `switchyard-overview`, and the dashboard has
no console errors at desktop or 390 px mobile width.

Phase 7 adds the 23rd .NET test for fail-closed production configuration. Four
Playwright scenarios run on Chromium and Firefox, cover keyboard login, the seeded
organization/project/flag journey, real metrics and the live SDK storefront, and fail
on serious/critical Axe findings:

```bash
pnpm exec playwright install chromium firefox
pnpm test:e2e
```

The container-network load gate uses 500 requests at concurrency 20 and requires zero
failures plus p95 below 250 ms:

```bash
pnpm test:load
```

The verified Phase 11 result was 500 HTTP 200 responses, p95 15.6 ms and 1,423.5
requests/second on the existing local stack. The backup/restore procedure was also
executed against the Compose database and returned API health. CI starts services
with `--wait`, archives browser reports/logs on failure, and retains dependency,
secret and image-build gates.
