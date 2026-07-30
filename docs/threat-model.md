# Threat model

Reviewed again for the Phase 12 live-store release on 2026-07-23. The model covers
the dashboard, demo-store gateway, management/evaluation API, worker, PostgreSQL,
Redis, SDKs, and local mail sink.

## Assets and trust boundaries

The primary assets are user sessions, password/reset/invitation tokens, environment
SDK keys, tenant configuration, immutable version/audit history, targeting context,
and evaluation telemetry. Public browsers and SDK clients cross the API boundary;
the API and worker cross private database/Redis boundaries; telemetry crosses an
optional collector boundary. PostgreSQL is the system of record. Redis messages are
untrusted invalidation hints and never authorization evidence.

```mermaid
flowchart LR
  Browser[Dashboard browser] -->|session + CSRF, HTTPS| API[Management API]
  SDK[Application SDK] -->|environment key, HTTPS| API
  DemoBrowser[Demo-store browser] -->|same-origin evaluation + SSE| DemoGateway[Demo-store gateway]
  DemoGateway -->|server-held environment key| API
  API -->|tenant-qualified SQL| PG[(PostgreSQL)]
  API -->|invalidation subscription| Redis[(Redis)]
  Worker[Durable worker] -->|locked state transitions| PG
  Worker -->|configuration hints| Redis
  API -->|allowlisted telemetry| OTEL[OTel collector]
  Worker -->|allowlisted telemetry| OTEL
```

## STRIDE review and closure

| Threat | Control and verification | Residual risk |
| --- | --- | --- |
| Session or SDK-key spoofing | 256-bit random secrets; only hashes/HMACs persist; fixed-time comparisons; expiry/revocation; user-visible session control; API tests | A stolen live client secret works until revoked; TLS and secret storage are operator duties. |
| Credential stuffing/brute force | IP rate limit plus PostgreSQL-persisted account lockout; unknown accounts perform dummy hash verification; password policy rejects common/product/email phrases | Distributed attacks require an edge WAF/reputation service; enterprise MFA is roadmap. |
| Account creation with an unowned email | No session before six-digit OTP verification; HMAC-only code storage, 10-minute expiry, five-attempt lock and resend cooldown; production email provider is required | Email-account compromise remains outside Switchyard; authenticator MFA and SSO remain roadmap. |
| Forged paid subscription | Owner-only CSRF-protected checkout, hosted card collection, signed Stripe webhook with five-minute tolerance and unique event storage | Provider/account compromise and tax/commercial operations require separate controls. |
| Cross-tenant tampering | Central membership/RBAC checks and tenant-qualified resource traversal; foreign resources return 404; negative integration tests | PostgreSQL row-level security is not enabled; application query review remains required. |
| Change repudiation | Actor, environment, reason, diff, UTC time and immutable version/audit rows are transactional | Database superusers can alter records; production access must be restricted and exported logs retained. |
| Secret or context disclosure | Secrets shown once; no plaintext keys in list responses; the demo key stays behind a same-origin server gateway; OTel attribute allowlist excludes context/email/custom data | Audit reasons are operator-entered text and must not contain secrets; production runtime injection remains an operator duty. |
| Evaluation denial of service | Separate key-partitioned rate limit, bounded API/gateway input, cached reads, bounded analytics channel, SDK timeout/retry/fallback; load test | The public demo gateway is intentionally unauthenticated and shares one environment budget; distributed edge limits are a deployment responsibility. |
| Privilege escalation | Owner/admin/developer/viewer decisions occur in the API; admins cannot alter owners; last-owner guard; matrix tests | No enterprise identity provider or step-up authentication in v0.1.0. |
| Supply-chain compromise | Frozen pnpm/NuGet locks, npm/NuGet audit, Gitleaks, CodeQL, Dependabot, non-root images, SBOM and provenance on tagged releases | Actions use major-version tags rather than commit SHAs; pinning digests is a future hardening item. |

## Authorization matrix

| Capability | Owner | Admin | Developer | Viewer | SDK key |
| --- | :---: | :---: | :---: | :---: | :---: |
| Read tenant configuration/audit | yes | yes | yes | yes | no |
| Create/update flags and rollouts | yes | yes | yes | no | no |
| Manage projects/environments/keys | yes | yes | no | no | no |
| Invite/change non-owner members | yes | yes | no | no | no |
| Grant/demote owner | yes | no | no | no | no |
| Evaluate flags in one environment | no | no | no | no | yes |

## Security assumptions

Production terminates HTTPS, supplies private PostgreSQL/Redis networks, injects
non-default secrets, disables demo seed data, and restricts the metrics endpoint.
`Program.ValidateProductionConfiguration` refuses demo seeding, weak/default API-key
peppers, and non-HTTPS browser origins outside Development/Testing.
