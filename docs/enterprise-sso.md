# Enterprise OIDC / SSO

Switchyard supports one OpenID Connect provider per organization. The integration
is intentionally generic so a deployment can use Microsoft Entra ID, Okta,
Auth0, Keycloak or another standards-compatible provider without giving the
browser authority over identity claims.

## Provider setup

1. Create a confidential web application in the identity provider.
2. Register the exact callback displayed in organization Settings. Local Compose
   uses `http://localhost:3000/api/auth/oidc/callback`; production must use HTTPS.
3. Enable Authorization Code and PKCE S256 with `openid email profile` scopes.
4. Copy the issuer, client ID and client secret into Switchyard. Prefer
   `client_secret_basic`; select `client_secret_post` only when required.
5. Configure allowed email domains, provisioning, role claims and access mode.

Switchyard loads `/.well-known/openid-configuration` and JWKS before accepting
the configuration. The discovered issuer must exactly equal the configured
issuer. Authorization, token and JWKS URLs must use HTTPS outside local/testing
environments.

## Login and validation

The login page asks for the organization key and then redirects to the provider.
Switchyard generates random state, nonce and PKCE verifier values. PostgreSQL
stores only the state and nonce hashes; the verifier is encrypted and the state
expires after five minutes. Callback state is consumed atomically before the
authorization code is exchanged.

The API validates the ID-token signature, exact issuer, client-ID audience,
expiration and nonce. A signing-key mismatch triggers one forced discovery/JWKS
refresh for provider key rotation. Email must be provider-verified and match an
allowed domain. Subject, email, display name and roles are read only from the
validated token.

## Account and role policy

- Existing accounts link only through the same verified email.
- New accounts and memberships are created only when JIT provisioning is enabled.
- JIT accounts have password login disabled.
- Admin and developer claim values are explicit and case-insensitive; otherwise
  the configured viewer/developer default applies.
- OIDC never grants owner. Existing owners are not changed by role synchronization.
- Optional mode permits password/MFA and OIDC sessions.
- Required mode permits organization access only from that provider. A listed
  owner with active TOTP MFA remains as the break-glass path.

Configuration changes and logins produce tenant audit events. Client secrets are
encrypted with AES-256-GCM using `OIDC_ENCRYPTION_KEY` and are never returned by
the API after submission.

## Current limits

Switchyard does not yet implement SAML, SCIM, multiple providers per organization,
front-channel logout, WebAuthn/passkeys or provider-specific admin APIs. Required
SSO protects organization access; the account can still belong to other
organizations with different policies. PostgreSQL RLS remains the next separate
defense-in-depth phase.
