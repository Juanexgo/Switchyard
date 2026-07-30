# Original brief compliance

Reviewed against the complete original Switchyard brief on 2026-07-23. Status
describes implemented, locally verified behavior rather than marketing intent.

| Area | Status | Evidence and notes |
| --- | --- | --- |
| Full-stack deployable product | Meets | Next.js dashboard/demo, ASP.NET API, durable worker, PostgreSQL, Redis and Compose run as one real stack. |
| Demonstrable ten-step flow | Exceeds | The seeded `new-checkout` flow evaluates real targeting, propagates through SSE/polling, records analytics/audit, and supports immutable rollback. |
| Authentication | Exceeds brief | Registration, login/logout, local reset, adaptive hashing, expiring hashed sessions, persistent lockout, password change, session inventory and revocation. |
| Multi-tenant organizations/RBAC | Meets | Owner/admin/developer/viewer checks execute in API queries; negative PostgreSQL-backed tests prove foreign-tenant IDs are not disclosed. |
| Projects/environments/API keys | Meets | Three default environments, archive/restore, environment-scoped create/rotate/revoke keys, HMAC storage and one-time secret display. |
| Typed feature flags | Meets | Boolean, string, number and JSON validation; tags, owner, lifecycle, environment states and immutable versions. |
| Targeting | Meets | ID, email/domain, country, plan, version, custom attributes, time, AND/OR and deterministic percentage rules with golden/broad tests. |
| Rollouts | Exceeds | Immediate, percentage, scheduled and gradual modes use persisted state, optimistic concurrency and an independent worker. |
| Versions/audit | Meets | Actor, UTC time, optional reason, environment and structured diff are persisted; restore appends a new version. |
| Node/React SDKs | Exceeds brief | The requested typed clients, context, cache, timeout, bounded retry, fallback, polling, SSE, logging, hooks/provider and reconnection tests are present; a dependency-free Python 3.11+ server SDK adds the same production-shaped behavior. |
| OpenFeature | Meets honestly | The Node provider runs through the official server SDK and has executable evidence for applicable Provider 0.8.0 requirements; upstream catalog endorsement is not claimed. |
| Demo store | Exceeds | Classic/express checkout, country promotion, text-ranked recommendations, visible context, decision receipts and connection state use the real SDK through a credential-hiding same-origin gateway. |
| Dashboard route inventory | Exceeds | Login/onboarding, organization portal, overview, projects/environments, flag inventory/detail/rules/rollouts/history/diff, metrics, keys, team, audit, authenticated Security Center and settings. Related project surfaces are intentionally consolidated. |
| Premium UX | Exceeds | Responsive dark/light enterprise UI, keyboard command palette, deep links, filters, skeletons, empty/error states, product dialogs/toasts, staged data/list/live feedback and a global reduced-motion contract. |
| Commercial positioning | Exceeds brief | The Spanish-first/English public surface targets startups and mid-sized teams around simplicity, predictable organization/project pricing, self-hosting and control; Cloud/BYOC/support are explicitly labeled by real availability rather than implied as launched services. Pentesting is a design-partner service with written-authorization boundaries, not a certification, managed SOC or SLA claim. |
| Required architecture | Meets | All requested apps/packages/infra/docs exist in the monorepo with strict TypeScript and supported locked versions. |
| Evaluation pipeline | Meets | SDK-key authentication, cached config, context normalization, priority evaluation, deterministic allocation, versioned response, OTel and non-blocking bounded analytics. |
| Observability | Meets | Traces, metrics and correlated logs; evaluation/cache/error/connection/propagation signals; local Prometheus/Grafana. |
| Security baseline | Exceeds brief | Adds persistent account lockout, session control, production fail-closed TLS/secret checks, protected metrics, non-root app containers, CodeQL, Dependabot and a bounded same-origin demo data-plane gateway to the requested controls. |
| Quality | Meets | xUnit/PostgreSQL integration suites, broad deterministic cases, SDK/API contracts, rollback/tenant/reconnection/fallback tests, cross-browser Axe E2E and load gate. Vitest runs TypeScript SDK/provider tests. |
| Documentation | Meets | Every named document, ADRs, Mermaid diagrams, operations, release narrative, screenshots and interview talking points are present. |
| CI/CD | Meets locally | Workflows cover TypeScript, .NET and Python lint/types/tests/builds, audits, Gitleaks, CodeQL, images, SBOM/provenance and E2E. Hosted execution awaits a GitHub remote. |

## Honest residual boundary

No finite application can claim “complete cybersecurity.” The locally
implemented controls satisfy and exceed the original brief, but a real production
launch still needs an operator-managed domain/TLS edge, private networks, managed
secret/KMS storage, alert routing, off-host backups and an external penetration
test. Enterprise SSO/MFA and PostgreSQL RLS remain explicit roadmap controls; they
were not required by the original brief and are not represented as implemented.
