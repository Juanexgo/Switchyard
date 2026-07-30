# Domain model

## Tenant hierarchy

```mermaid
erDiagram
  USER ||--o{ MEMBERSHIP : has
  USER ||--o{ EMAIL_VERIFICATION_CHALLENGE : verifies
  ORGANIZATION ||--o{ MEMBERSHIP : grants
  ORGANIZATION ||--o{ INVITATION : issues
  ORGANIZATION ||--o{ PROJECT : owns
  PROJECT ||--|{ ENVIRONMENT : contains
  ENVIRONMENT ||--o{ API_KEY : authenticates
  PROJECT ||--o{ FEATURE_FLAG : defines
  FEATURE_FLAG ||--o{ FLAG_VERSION : versions
  FLAG_VERSION ||--o{ TARGETING_RULE : contains
  TARGETING_RULE ||--o{ RULE_CONDITION : contains
  FEATURE_FLAG ||--o{ ROLLOUT : schedules
  ORGANIZATION ||--o{ AUDIT_EVENT : records
  ORGANIZATION ||--|| ORGANIZATION_SUBSCRIPTION : bills
  ENVIRONMENT ||--o{ EVALUATION_EVENT : emits
```

## Aggregate responsibilities

- **User**: normalized unique email, password hash, verified-email timestamp and
  session-security state.
- **EmailVerificationChallenge**: user, HMAC code digest, failure count,
  send/expiry/use timestamps.
- **Organization**: tenant boundary, name, unique slug, lifecycle status.
- **Membership**: `(OrganizationId, UserId)` unique pair and role `owner`, `admin`,
  `developer`, or `viewer`; an active organization must retain at least one owner.
- **Invitation**: organization, normalized email, role, one-time token hash,
  inviter, expiry, accepted/revoked timestamps.
- **Project**: organization, unique tenant-scoped key, name, description, status.
- **Environment**: project, unique project-scoped key, display order/status; project
  creation atomically creates development, staging, and production.
- **ApiKey**: environment, lookup prefix, secret hash, created/rotated/revoked
  metadata, last-used timestamp. Secret plaintext is transient.
- **FeatureFlag**: project-level identity and metadata: unique key, name,
  description, type, tags, owner, lifecycle state, and current version pointers per
  environment.
- **FlagVersion**: immutable environment-specific configuration snapshot with
  monotonic version, typed default/variants, actor, reason, timestamp, and
  structured diff from its predecessor.
- **TargetingRule / RuleCondition**: ordered rules and condition groups serialized
  into the immutable version. AND applies within a group and OR across groups;
  explicit structure avoids ambiguous precedence.
- **Rollout**: durable environment-scoped state machine with mode, starting
  version, target configuration, base rules, current/target/step percentages,
  UTC schedule, next transition, status, actor, reason, and monotonic `Revision`.
- **AuditEvent**: append-only actor/action/resource/environment record with a
  redacted structured diff and correlation ID.
- **EvaluationEvent**: append-oriented analytic fact containing tenant/project/
  environment/flag/version, variant, reason, duration, timestamp, and bounded
  metadata. Raw targeting attributes are excluded by default.
- **OrganizationSubscription**: unique organization billing state, plan/status,
  provider references and current period boundary.
- **BillingWebhookEvent**: unique provider event used to make subscription
  activation idempotent.
- **GitHubInstallation**: tenant-owned, verified GitHub App installation
  identity and synchronization state; the provider installation ID is globally
  unique.
- **GitHubRepository**: metadata visible to an installation, optionally mapped
  to a project in the same tenant. Removed provider access is retained as an
  inactive record until a later synchronization decision.
- **GitHubSetupState**: hashed, short-lived, single-use state binding a GitHub
  installation attempt to a Switchyard user and organization.
- **GitHubWebhookDelivery**: bounded, unique delivery evidence for idempotent
  signed-webhook handling; full payloads and provider tokens are not stored.

## Critical constraints and indexes

- Unique normalized user email.
- Unique organization subscription and unique provider webhook event.
- Unique GitHub installation ID, repository ID, setup-state hash and webhook
  delivery ID; repository-project mappings are authorized against the common
  organization before persistence.
- Unique organization slug and `(OrganizationId, Project.Key)`.
- Unique `(ProjectId, Environment.Key)` and `(ProjectId, FeatureFlag.Key)`.
- Unique `(EnvironmentId, ApiKey.Prefix)` and `(FeatureFlagId, EnvironmentId, Version)`.
- Foreign keys prevent attaching tenant-owned children to parents in another
  organization; command handlers also validate the full tenant path.
- Permit at most one scheduled/running rollout per `(FeatureFlagId, EnvironmentId)`;
  index due work by `(Status, NextStepAtUtc)` and history by flag/environment/time.
- Index active API keys by prefix/status,
  audit queries by `(OrganizationId, OccurredAt DESC)`, and evaluation aggregation
  by bounded time/tenant/environment/flag dimensions.
- Store all instants in UTC and preserve an IANA time-zone identifier only when a
  user's schedule semantics require it.

## Typed values and configuration

Flag values use a discriminated contract (`boolean`, `string`, `number`, `json`).
The API validates defaults and variants before a version can commit. JSON values
must be valid JSON with documented size/depth limits. Numeric behavior and JSON
canonicalization are fixed in the evaluation contract so .NET and TypeScript
clients cannot disagree.

Percentage allocation hashes a versioned canonical input containing algorithm
version, environment identity, flag key, and `targetingKey`. Phase 3 fixed this as
`switchyard-v1` using SHA-256; exact canonicalization and golden vectors are in
`docs/flag-evaluation.md`. Changing it requires an explicit migration because it
can reassign users.

## Authorization matrix baseline

| Capability | Owner | Admin | Developer | Viewer |
|---|---:|---:|---:|---:|
| View projects, flags, metrics, audit | yes | yes | yes | yes |
| Create/edit flags and rollouts | yes | yes | yes | no |
| Manage projects/environments/API keys | yes | yes | no | no |
| Invite or change non-owner members | yes | yes | no | no |
| Promote/demote owners or delete organization | yes | no | no | no |

This policy is encoded in backend handlers. Rollout tests include a foreign-tenant
lookup that returns the same not-found response as an absent resource.
