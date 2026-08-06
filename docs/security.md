# Security

## Implemented product baseline

- ASP.NET Core `PasswordHasher` stores salted adaptive password hashes.
- Session secrets are 256-bit random values; PostgreSQL stores only SHA-256
  digests. Sessions expire, can be revoked, and are revoked after password reset.
- Cookies are `HttpOnly` for sessions, `SameSite=Lax`, path-scoped, and become
  `Secure` under HTTPS. State-changing API calls require a matching CSRF cookie
  and `X-CSRF-Token` header.
- Auth endpoints use fixed-window IP rate limiting. CORS allows one configured web
  origin with credentials; security headers deny framing and content sniffing.
- Failed login counts and lockout expiration persist in PostgreSQL, so process
  restarts do not reset account-level brute-force protection. Unknown accounts
  still execute password-hash verification to reduce timing disclosure.
- Users can inspect session creation/last-seen/expiration metadata, revoke sessions,
  revoke all other sessions, and change a password only after confirming the current
  credential. Password changes revoke every other session. Issuing a new login
  also caps the account at 10 active sessions by revoking the oldest entries.
- Every organization lookup includes the authenticated user's membership.
  Foreign-tenant resource IDs return the same 404 shape as missing resources.
- Owner/admin/developer/viewer decisions are made in the API. Admins cannot grant
  ownership or alter owners, and the last owner cannot be demoted.
- Password-reset and invitation tokens are high entropy, hashed at rest, expire,
  and are single use. The local mail outbox is excluded from Git.
- New accounts receive a six-digit email OTP. Only an HMAC-SHA256 digest is
  stored; codes expire after 10 minutes, lock after five failures and can be
  resent no more than once per minute. No session is issued before verification.
- Accounts can enroll RFC 6238-compatible TOTP MFA only after confirming the
  current password and an initial authenticator code. A successful password
  login creates a hashed, single-use, five-minute MFA challenge; it does not
  create a browser session until the second factor succeeds.
- TOTP secrets are encrypted with AES-256-GCM and authenticated context before
  storage. Production requires a stable, base64-encoded 32-byte
  `MFA_ENCRYPTION_KEY` supplied by the deployment secret manager. Recovery codes
  are shown only at issuance, HMAC-hashed independently, consumed atomically and
  cannot be recovered from PostgreSQL.
- Replacing recovery codes or disabling MFA requires the current password plus
  an active authenticator/recovery code. Enrollment, replacement and disabling
  revoke other sessions and append audit events to every organization where the
  user is a member. Numeric TOTP login codes cannot be replayed for the same time
  step.
- Each organization can bind one generic OpenID Connect provider. Provider
  discovery and JWKS are fetched server-side; authorization uses code flow with
  PKCE S256, random state and nonce. Login state is hashed, expires after five
  minutes and is consumed atomically before the code exchange.
- ID tokens require a trusted signature, exact issuer, configured audience,
  lifetime and nonce. Signing-key cache misses trigger one forced discovery/JWKS
  refresh so normal provider key rotation works without weakening validation.
  The browser never supplies an accepted email, subject, role or domain.
- OIDC client secrets and PKCE verifiers use AES-256-GCM with separate
  authenticated contexts. Production requires a stable 32-byte base64
  `OIDC_ENCRYPTION_KEY`; API responses never return the client secret.
- Organization owners configure exact allowed domains, optional just-in-time
  provisioning, a default viewer/developer role and explicit admin/developer
  claim values. OIDC cannot grant ownership. Existing owners are never demoted
  by claim synchronization.
- Required-SSO policy is enforced by the backend membership boundary. Password
  sessions lose access to that organization; only a listed owner with active MFA
  remains as break-glass access. OIDC sessions are bound to the provider and
  organization, while unrelated tenant IDs continue returning the same 404.
- Development email uses the ignored local outbox. Registration may return the
  freshly generated code only when the host is explicitly Development, the file
  sender is active and no fixed test code is configured; the UI labels this as a
  local preview. Testing and production responses omit it. Production startup
  requires the Resend HTTP provider, an injected API key and a verified sender.
- Environment API-key secrets contain 256 random bits and are returned only in the
  create/rotate response. PostgreSQL stores a short lookup prefix and an
  HMAC-SHA256 digest using `API_KEY_HASH_KEY`; list responses never expose either
  plaintext or digest. Rotation revokes the predecessor transactionally.
- Project, environment, flag, version, key and audit queries traverse the
  authenticated tenant path. Relevant mutations append structured audit records.
- CI audits npm/NuGet dependencies and runs Gitleaks. Container restore disables
  only NuGet's remote audit call because CI executes the explicit audit separately.
- CodeQL analyzes C# and TypeScript, Dependabot monitors package/action/container
  ecosystems, release images include SBOM/provenance, and runtime images execute
  as non-root users.
- The public demo store no longer compiles its environment SDK credential into
  client JavaScript or the container image. Its same-origin gateway exposes only
  evaluation and SSE, injects the key at runtime, caps evaluation bodies at
  32 KiB, does not cache results, and returns bounded upstream failures.
- Demo responses deny framing, sniffing, sensitive browser capabilities and
  cross-origin opener sharing; CSP restricts connections, images, forms, objects
  and base URLs to the store origin.
- Local Next.js development adds `unsafe-eval` only to `script-src` because
  React uses it for development diagnostics. Production builds omit that CSP
  exception and retain the stricter script policy.
- Billing never accepts card fields. Owner-only checkout creates a Stripe-hosted
  subscription session; subscription state changes only through a timestamped,
  signed and idempotently recorded webhook.
- AI targeting is an authenticated owner/admin/developer suggestion endpoint with
  CSRF and a dedicated rate limit. Provider credentials remain server-side. The
  request excludes evaluation events and stored user profiles, caps the written
  intent at 1,000 characters and sends only the flag key/type plus an allowlist of
  targeting capabilities. Structured output is checked again for flag value type,
  attribute/operator allowlists, bounded rule counts and values before the UI can
  load it. Viewer and foreign-tenant access is denied.
- AI suggestions are never published automatically. Use is recorded without the
  prompt content; a human must review and publish through the existing versioned
  endpoint. Runtime evaluations never call the model provider.
- Authentication uses a fixed-window IP limiter with a production default of 12
  requests per minute. `AUTH_RATE_LIMIT_PER_MINUTE` is bounded to 5–500; the
  local Compose profile uses 120 because parallel browser workers share one proxy
  IP, while the production example keeps the hardened default.

## Operational requirements

Production must provide HTTPS, non-default database/demo passwords, random
`API_KEY_HASH_KEY`, `MFA_ENCRYPTION_KEY` and `OIDC_ENCRYPTION_KEY` values, an explicit web origin,
configured email delivery, and secret injection outside the image.
The committed low-entropy `DEMO_SDK_KEY` is an explicitly local, replaceable test
credential and is never suitable for deployment. Disable demo seeding outside
local environments. Database and Redis ports should not be publicly exposed.

Evaluation keys are environment-scoped, context input is bounded, and the endpoint
has an independent rate limit. OpenTelemetry uses an attribute allowlist and does
not export targeting context, email, API keys, or custom attributes. The completed
threat review and authorization matrix are in `docs/threat-model.md`; executable
recovery and incident procedures are in `docs/operations.md`. Production startup
rejects demo seeding, automatic migrations, weak/default API-key peppers,
non-HTTPS origins, non-TLS PostgreSQL/Redis/OTLP endpoints and missing metrics
authentication. HSTS, no-store auth responses, capability restrictions,
one-megabyte request limits and always-secure production cookies are enforced.
`/internal/metrics` requires a bearer secret outside Development/Testing.

The demo gateway intentionally remains publicly callable because the storefront
is public; moving the key server-side prevents disclosure and direct reuse, not
traffic abuse by itself. The upstream evaluation limiter still applies. Production
should add an edge limiter/WAF and inject `SWITCHYARD_SDK_KEY` from a secret
manager rather than a plain container environment.

Residual controls are stated as roadmap rather than implemented: phishing-resistant
WebAuthn/passkeys, KMS-backed secret management,
PostgreSQL RLS, external penetration testing and digest-pinned GitHub Actions.
TOTP MFA is implemented, but it is not described as phishing-resistant. The
remaining controls require deployment identity/infrastructure decisions and are
not described as completed product controls.

## Commercial security boundary

The public offer separates implemented product controls from professional
services. The repository baseline and production checklist are included.

The optional GitHub repository integration uses a GitHub App rather than
personal access tokens. Setup callback state is random, hashed, expiring,
single-use and bound to a tenant/user. The API exchanges the authorization code
server-side and verifies that the GitHub user can access the installation before
persisting it. App JWTs and installation/user tokens are ephemeral. Webhooks use
HMAC-SHA256 verification, fixed-time comparison and persistent delivery-ID
idempotency. Phase 23 requests repository metadata only; source contents and
Checks remain outside the permission boundary.
Spanish-guided adoption is early access, customer-cloud hardening is a
design-partner service, and incident-readiness workshops remain roadmap.

None of those labels represents an independent penetration test, compliance
certification, managed SOC, vulnerability-management service or 24/7 incident
response. A production customer must define those responsibilities in a separate
operating agreement and use qualified external assessors where independence is
required.

The authenticated organization `Security center` consumes the protected
organization, current-user, session and audit APIs. It is an operational index
over existing controls rather than a fabricated scanner: password/session
actions, membership review, audit evidence and environment-key management route
to their real management surfaces.

### Pentesting as a Service

The Security Center presents a design-partner service for authorized web/API,
identity/multi-tenant and cloud/BYOC assessments, followed by reporting,
remediation support and retest. The engagement path requires proof of ownership,
written rules of engagement, test windows, exclusions, emergency contacts and
stop conditions before controlled execution.

The in-product workspace can execute a real non-destructive HTTP security
baseline against the fixed `demo-store` lab target. The API, rather than the
browser, performs bounded reachability, transport, security-header, disclosure
and unknown-route checks; applies organization RBAC, CSRF and rate limiting; and
writes the result identifier and summary to the tenant audit trail.

The runner accepts a registry identifier, never an arbitrary URL, so it cannot
be used as a browser-controlled SSRF or general attack proxy. It does not attack
the Switchyard dashboard and includes no exploit payloads, brute force or
destructive modules. Customer targets remain unavailable until ownership
verification, allowlisting and approved rules of engagement are implemented for
that target.
