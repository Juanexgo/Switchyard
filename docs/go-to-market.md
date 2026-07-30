# Commercial direction

## Positioning

Switchyard is feature management for startups and mid-sized teams that want
release control without enterprise-suite complexity or unpredictable
targeted-user billing.

The concise category statement is:

> LaunchDarkly-style release control for growing teams that prefer self-hosting,
> straightforward adoption and predictable organization/project pricing.

This is a category comparison, not a claim of feature parity. Switchyard does
not aim to win by matching the breadth of a mature enterprise platform. It wins
when simplicity, infrastructure control, transparent cost and time-to-adoption
matter more than a very large catalog of integrations.

## Ideal customer

- A startup or mid-sized product company with a small platform or DevOps team.
- A team already using feature flags but outgrowing environment variables or
  application-specific conditionals.
- An organization that needs audit and rollback without sending configuration
  and evaluation data to a mandatory vendor cloud.
- A Latin American engineering team that values Spanish onboarding and commercial
  communication.
- A regulated or infrastructure-conscious customer interested in a deployment
  inside its own cloud account.

## Differentiators

1. **Simplicity:** one understandable control plane, clear projects/environments,
   direct SDKs and a reproducible Docker Compose start.
2. **Predictable price:** the intended commercial unit is an organization,
   projects and included capacity—not every targeted end user.
3. **Control:** the open-source self-hosted edition keeps code, configuration and
   evaluation data in customer-controlled infrastructure.
4. **Adoption:** Node, React and Python SDKs, safe fallback behavior and an
   OpenFeature Node provider reduce migration risk and lock-in.

Audit, immutable versions and rollback are product fundamentals rather than
premium add-ons.

## Security and services

The product includes a security baseline: tenant-qualified authorization,
RBAC, protected session/API-key storage, rate limits, bounded inputs, audit,
production fail-closed checks, non-root containers and automated dependency,
code and secret scanning.

Additional services are separated by availability:

| Service | Availability | Scope |
| --- | --- | --- |
| Security baseline | Included | Threat model, production checklist and the implemented controls documented in this repository. |
| Web, API and cloud pentesting | Design partner | Authorized black-box/gray-box engagement, technical and executive reporting, remediation guidance and retest. |
| Adoption and migration | Early access | Spanish-guided SDK/OpenFeature integration, environment design and first rollout policy. |
| Deployment/BYOC hardening | Design partner | Joint review of TLS, secrets, private networking, observability, backup and operating boundaries. |
| Incident readiness | Roadmap | Runbook, credential-rotation and recovery workshop. |

Pentesting requires target ownership, written authorization and approved rules
of engagement. It does not imply a compliance certification, managed SOC or
24/7 incident response; those require separate qualified evidence and staffed
operating agreements.

## Offer and availability

| Offer | Availability | Commercial unit | Honest boundary |
| --- | --- | --- | --- |
| Community self-hosted | Available in this repository | Free/open source | The operator owns TLS, secrets, networking, monitoring and recovery. |
| Switchyard Cloud | Hosted checkout implemented; managed operations early access | US$149 per organization/month | Payment activation is real when Stripe is configured; public operations and SLA still require a staffed service. |
| Private Cloud / BYOC | Design-partner direction | Dedicated deployment | Automated provisioning and a supported production runbook require customer validation. |

Private Cloud/BYOC remains custom until capacity and support obligations are
exercised. “Spanish support” currently means the
product and planned onboarding direction; it does not claim a staffed 24/7 SLA.

## Adoption path

1. Run Community locally and connect `demo-store`.
2. Integrate one non-critical flag through a native SDK or the OpenFeature provider.
3. Validate targeting, fallback, audit and rollback in staging.
4. Move the control plane to customer-operated infrastructure.
5. Evaluate Cloud or BYOC only when its published availability and operational
   agreement fit the customer.

## Commercial non-goals

- Matching every LaunchDarkly capability or integration.
- Charging by an opaque combination of seats, targeted users and evaluation volume.
- Claiming globally distributed capacity, compliance certification or support
  coverage without external evidence.
- Making managed cloud mandatory to use the SDKs or retain access to audit/rollback.

## Evidence

The public route at `/` presents this position in Spanish and English. The
working product behind it demonstrates deterministic targeting, live propagation,
SDK fallback, immutable audit/version history and rollback. Technical evidence is
recorded in [testing](testing.md), [security](security.md) and
[OpenFeature conformance](openfeature-conformance.md).
