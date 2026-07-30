# GitHub repository integration

Switchyard connects repositories through a GitHub App. Personal access tokens,
long-lived installation tokens and browser-side provider credentials are not
accepted.

## Implemented flow

```mermaid
sequenceDiagram
  actor Admin
  participant Web as Switchyard Web
  participant API as Switchyard API
  participant GitHub
  participant DB as PostgreSQL

  Admin->>API: Start setup (session + CSRF)
  API->>DB: Store hashed one-use state (10 minutes)
  API-->>Web: GitHub installation URL
  Web->>GitHub: Install app + authorize user
  GitHub-->>Web: code + installation_id + state
  Web->>API: Complete setup
  API->>GitHub: Exchange code for temporary user token
  API->>GitHub: Prove user can access installation
  API->>GitHub: App JWT → temporary installation token
  API->>GitHub: List accessible repository metadata
  API->>DB: Persist installation/repositories, consume state, audit
```

The temporary GitHub user token, app JWT and installation token exist only for
the provider request. They are not persisted, logged or returned to the browser.
Installation access tokens inherit the App's registered metadata-read permission
and expire at GitHub's boundary. Switchyard does not send an explicit
metadata-only permission object because GitHub treats metadata as an implicit App
permission and rejects that narrowing.

## GitHub App registration

Create a GitHub App owned by the account that will operate the Switchyard
deployment.

Development values:

- Homepage URL: `http://localhost:3000`
- Callback URL: `http://localhost:3000/integrations/github/callback`
- Request user authorization during installation: enabled
- Webhook URL: a temporary HTTPS tunnel forwarding to
  `http://localhost:8080/api/integrations/github/webhooks`
- Webhook content type: `application/json`
- Webhook secret: a high-entropy value also injected into the API
- Setup-on-update redirect: optional

Minimum repository permission for Phase 23:

- Metadata: read (GitHub grants metadata access to installed apps)

Subscribe to:

- `installation`;
- `installation_repositories`;
- `repository`.

The endpoint can safely consume `push` metadata when an operator later approves
Contents read and subscribes to `push`, but Phase 23 does not request that
permission. Checks, pull requests, deployments and repository contents are also
not requested.

## Environment

```env
GITHUB_APP_ID=
GITHUB_APP_SLUG=
GITHUB_CLIENT_ID=
GITHUB_CLIENT_SECRET=
GITHUB_PRIVATE_KEY_BASE64=
GITHUB_WEBHOOK_SECRET=
GITHUB_CALLBACK_URL=http://localhost:3000/integrations/github/callback
```

Encode the downloaded PEM without writing another plaintext copy into Compose:

```bash
base64 < switchyard-github-app.private-key.pem | tr -d '\n'
```

Inject the result through the deployment secret manager. Do not commit the PEM,
client secret or webhook secret. Production validates that the full integration
contract is present and that the callback uses HTTPS.

## Authorization and tenant boundary

- Any organization member may see connection/repository metadata.
- Only owner and admin roles may start/complete setup, synchronize, map or
  disconnect.
- Setup state is random, stored only as SHA-256, bound to the Switchyard user and
  organization, expires after ten minutes and is consumed once.
- The GitHub authorization code is exchanged server-side. Switchyard then calls
  the user-installation repository endpoint to prove the GitHub user can access
  the supplied installation ID; callback parameters are never trusted alone. If
  an existing-installation authorization omits `installation_id`, Switchyard
  resolves the configured App among the user's accessible installations and
  continues only when the result is unambiguous.
- A GitHub installation may belong to only one Switchyard organization.
- Repository-to-project mapping verifies both resources belong to the same
  organization.
- Disconnect removes Switchyard's local metadata. It does not silently uninstall
  the GitHub App; the UI links to GitHub installation management for that action.

## Webhooks

The API verifies `X-Hub-Signature-256` with HMAC-SHA256 over the unmodified
request body and a fixed-time comparison. `X-GitHub-Delivery` is unique in
PostgreSQL, so retries are idempotent. Unknown valid installations receive an
accepted response but cannot create tenant data.

Stored delivery evidence contains only the bounded event/action/installation and
repository identifiers. Audit evidence includes the delivery ID and sender
login, not the complete provider payload.

## Honest limitations

Phase 23 synchronizes repository identity, current metadata, access changes,
signed webhook activity and explicit project mappings. It does not clone source,
write commits, create pull requests, scan flag references or publish GitHub
Checks. Those capabilities require a separate permission review and should be
added incrementally instead of expanding the GitHub App's privileges in advance.

A local installation can synchronize on demand, but GitHub cannot deliver
webhooks to a `localhost` URL. Live local webhook testing requires a public HTTPS
tunnel whose target forwards the raw request body to
`/api/integrations/github/webhooks`.
