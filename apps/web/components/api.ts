const API_URL = (process.env.NEXT_PUBLIC_API_URL ?? "").replace(/\/$/, "");

export class ApiError extends Error {
  constructor(message: string, public readonly status: number) {
    super(message);
    this.name = "ApiError";
  }
}

export type Organization = { id: string; name: string; slug: string; role: string };
export type CurrentUser = { id: string; displayName: string; email: string };
export type SessionSummary = { id: string; userAgent: string; createdAt: string; lastSeenAt: string; expiresAt: string; current: boolean };
export type MfaStatus = { enabled: boolean; mfaEnabledAt?: string; recoveryCodesRemaining: number };
export type MfaEnrollment = { secret: string; provisioningUri: string; expiresAt: string };
export type EnterpriseOidcProvider = { configured: true; id: string; displayName: string; issuer: string; clientId: string; tokenEndpointAuthMethod: "client_secret_basic" | "client_secret_post"; allowedDomains: string[]; accessMode: "optional" | "required"; autoProvision: boolean; defaultRole: "viewer" | "developer"; roleClaim: string; adminClaimValues: string[]; developerClaimValues: string[]; breakGlassEmails: string[]; enabled: boolean; clientSecretConfigured: boolean; callbackUrl: string; updatedAt: string };
export type EnterpriseOidcStatus = EnterpriseOidcProvider | { configured: false; callbackUrl: string };
export type Member = { id: string; displayName: string; email: string; role: "owner" | "admin" | "developer" | "viewer" };
export type Invitation = { id: string; email: string; role: "admin" | "developer" | "viewer"; expiresAt: string; createdAt: string; expired: boolean };
export type Environment = { id: string; name: string; key: string; status: string; sortOrder: number };
export type Project = { id: string; organizationId: string; name: string; key: string; description: string; status: string; role: string; environments: Environment[] };
export type FlagSummary = { id: string; key: string; name: string; description: string; type: "boolean" | "string" | "number" | "json"; status: string; tags: string[]; updatedAt: string };
export type RuleCondition = { attribute: string; operator: string; value: unknown };
export type TargetingRule = { priority: number; name: string; match: "all" | "any"; conditions: RuleCondition[]; value: unknown; variant: string; percentage?: number };
export type FlagEnvironment = { environmentId: string; environment: string; name: string; enabled: boolean; value: unknown; rules: TargetingRule[]; version: number; updatedAt: string };
export type FlagDetail = FlagSummary & { projectId: string; defaultValue: unknown; owner?: string; environments: FlagEnvironment[]; createdAt: string };
export type FlagVersion = { id: string; environmentId: string; environment: string; version: number; enabled: boolean; value: unknown; rules: TargetingRule[]; actor: string; reason?: string; diff: unknown; createdAt: string };
export type Rollout = { id: string; featureFlagId: string; environmentId: string; mode: "immediate" | "percentage" | "scheduled" | "gradual"; status: "scheduled" | "running" | "completed" | "cancelled" | "rolledback" | "failed"; startingVersion: number; revision: number; targetEnabled: boolean; targetValue: unknown; currentPercentage: number; targetPercentage: number; stepPercentage: number; stepIntervalSeconds?: number; startAtUtc: string; nextStepAtUtc?: string; reason?: string; lastError?: string; createdAt: string; completedAt?: string; cancelledAt?: string };
export type ApiKey = { id: string; name: string; prefix: string; createdAt: string; revokedAt?: string };
export type ApiKeySecret = ApiKey & { secret: string };
export type AuditEvent = { id: string; action: string; resourceType: string; actor: string; reason?: string; occurredAt: string };
export type OrganizationMetrics = { windowHours: number; generatedAt: string; evaluations: number; errors: number; p50LatencyMs: number; p95LatencyMs: number; configurationChanges: number; activeRollouts: number; errorSource: string; byFlag: Array<{ flagId: string; flagKey: string; evaluations: number; averageLatencyMs: number; targetingMatches: number; lastEvaluatedAt: string }> };
export type BillingPlan = { id: "community" | "pro" | "business"; name: string; price: string; interval: string; audience: string; description: string; features: string[]; checkoutAvailable: boolean };
export type BillingSummary = { plan: string; status: string; provider: string; currentPeriodEnd?: string; checkoutAvailable: boolean; checkoutPlans: Array<"pro" | "business">; canManage: boolean; portalAvailable?: boolean };
export type AiStatus = { provider: "ollama" | "openai"; configured: boolean; model: string; mode: "suggest-only"; dataPolicy: string };
export type AiTargetingSuggestion = { summary: string; rules: TargetingRule[]; provider: "ollama" | "openai"; model: string; applied: false; notice: string };
export type GitHubRepository = { id: string; repositoryId: number; ownerLogin: string; name: string; fullName: string; htmlUrl: string; defaultBranch: string; isPrivate: boolean; isArchived: boolean; isActive: boolean; projectId?: string; projectName?: string; pushedAt?: string; syncedAt: string };
export type GitHubConnection = { id: string; installationId: number; accountLogin: string; accountType: string; repositorySelection: string; status: string; lastSyncedAt?: string; createdAt: string; manageUrl: string; repositories: GitHubRepository[] };
export type GitHubIntegration = { configured: boolean; appSlug: string; callbackUrl?: string; canManage: boolean; permissions: string[]; connections: GitHubConnection[]; projects: Array<{ id: string; name: string; key: string }> };

function cookieValue(name: string): string | undefined {
  return document.cookie.split("; ").find((part) => part.startsWith(`${name}=`))?.split("=").slice(1).join("=");
}

export async function csrf(signal?: AbortSignal): Promise<string> {
  const response = await fetch(`${API_URL}/api/auth/csrf`, { credentials: "include", signal: signal ?? null });
  if (!response.ok) throw new Error("Security token could not be initialized.");
  const value = cookieValue("switchyard.csrf");
  if (!value) throw new Error("Security token could not be initialized.");
  return decodeURIComponent(value);
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const method = init.method?.toUpperCase() ?? "GET";
  const headers = new Headers(init.headers);
  if (!["GET", "HEAD", "OPTIONS"].includes(method)) headers.set("X-CSRF-Token", await csrf(init.signal ?? undefined));
  if (init.body) headers.set("Content-Type", "application/json");
  const response = await fetch(`${API_URL}${path}`, { ...init, headers, credentials: "include" });
  if (!response.ok) {
    const fallback = response.status === 504
      ? "The request timed out before the service completed. No configuration change was applied."
      : response.status >= 500
        ? "The service could not complete the request. No configuration change was applied."
        : "Request failed.";
    const problem = await response.json().catch(() => ({ detail: fallback })) as { detail?: string; title?: string };
    throw new ApiError(problem.detail ?? problem.title ?? fallback, response.status);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}
