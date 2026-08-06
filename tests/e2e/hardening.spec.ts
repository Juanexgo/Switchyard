import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { createHmac } from "node:crypto";
import { readFileSync } from "node:fs";

const email = process.env.SWITCHYARD_DEMO_EMAIL ?? "demo@example.test";
function localSetting(name: string, fallback: string) {
  if (process.env[name]) return process.env[name]!;
  try {
    const line = readFileSync(".env", "utf8").split(/\r?\n/).find(item => item.startsWith(`${name}=`));
    return line ? line.slice(name.length + 1).trim() : fallback;
  } catch {
    return fallback;
  }
}
const password = localSetting("DEMO_PASSWORD", "demo-switchyard-2026");

function totp(base32Secret: string) {
  const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
  let buffer = 0;
  let bitsLeft = 0;
  const bytes: number[] = [];
  for (const character of base32Secret) {
    buffer = (buffer << 5) | alphabet.indexOf(character);
    bitsLeft += 5;
    if (bitsLeft < 8) continue;
    bytes.push((buffer >> (bitsLeft - 8)) & 0xff);
    bitsLeft -= 8;
    buffer &= (1 << bitsLeft) - 1;
  }
  const counter = Buffer.alloc(8);
  counter.writeBigInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
  const digest = createHmac("sha1", Buffer.from(bytes)).update(counter).digest();
  const offset = digest[digest.length - 1]! & 0x0f;
  const value = ((digest[offset]! & 0x7f) << 24)
    | (digest[offset + 1]! << 16)
    | (digest[offset + 2]! << 8)
    | digest[offset + 3]!;
  return String(value % 1_000_000).padStart(6, "0");
}

async function expectNoSeriousAccessibilityViolations(page: Page) {
  const result = await new AxeBuilder({ page }).analyze();
  const violations = result.violations.filter(({ impact }) => impact === "critical" || impact === "serious");
  expect(violations, violations.map(({ id, help, nodes }) => `${id}: ${help} (${nodes.length})`).join("\n")).toEqual([]);
}

async function signIn(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByText("Control plane healthy")).toBeVisible({ timeout: 25_000 });
  await expect(page).toHaveURL(/\/organizations\/[^/]+\/overview$/);
}

async function openDemoWorkspace(page: Page) {
  await page.getByRole("link", { name: "Switch organization" }).click();
  await expect(page.getByRole("heading", { name: "Choose your workspace" })).toBeVisible();
  await page.getByRole("link", { name: /Switchyard Demo/ }).click();
  await expect(page.getByRole("heading", { name: "Projects" })).toBeVisible();
}

test("public positioning is bilingual, honest and accessible", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  const response = await page.goto("/");

  expect(response?.headers()["content-security-policy"]).toContain("frame-ancestors 'none'");
  expect(response?.headers()["content-security-policy"]).not.toContain("'unsafe-eval'");
  expect(response?.headers()["x-frame-options"]).toBe("DENY");
  await expect(page.getByRole("heading", { name: /Describe el cambio/ })).toBeVisible();
  await expect(page.getByLabel("¿Qué quieres lanzar?")).toBeVisible();
  await expect(page.getByText("Self-hosted", { exact: true }).first()).toBeVisible();
  await expect(page.locator("#deployment").getByText("Acceso anticipado", { exact: true })).toBeVisible();
  await expect(page.locator("#deployment").getByText("Design partner", { exact: true })).toBeVisible();
  await expect(page.getByText("US$149", { exact: true })).toBeVisible();
  await expect(page.getByText("US$49", { exact: true })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Reduce riesgo desde la flag hasta la infraestructura." })).toBeVisible();
  await expect(page.getByText("Aislamiento tenant", { exact: true })).toBeVisible();
  await expect(page.getByText("Roadmap", { exact: true })).toBeVisible();
  await expect(page.getByText(/requiere autorización escrita/i)).toBeVisible();
  await expect(page.getByRole("navigation", { name: "Navegación comercial" })).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "es");
  const animationDuration = await page.locator(".marketing-hero-copy").evaluate(element => getComputedStyle(element).animationDuration);
  expect(Number.parseFloat(animationDuration)).toBeLessThanOrEqual(0.001);
  await expectNoSeriousAccessibilityViolations(page);

  await page.getByRole("button", { name: "EN" }).click();
  await expect(page.getByRole("heading", { name: /Describe the change/ })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Reduce risk from the flag to the infrastructure." })).toBeVisible();
  await expect(page.getByRole("navigation", { name: "Commercial navigation" })).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "en");
  await expectNoSeriousAccessibilityViolations(page);
});

test("new account requires the emailed OTP before a session is issued", async ({ page }, testInfo) => {
  test.slow();
  const email = `otp-${testInfo.project.name}-${Date.now()}@example.test`;
  await page.goto("/login");
  await page.getByRole("button", { name: "Create an account" }).click();
  await page.getByLabel("Display name").fill("Premium Operator");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill("Premium-Account-2026!");
  await page.getByLabel("Confirm password").fill("Premium-Account-2026!");
  await page.getByRole("button", { name: /Create secure account/ }).click();
  await expect(page.getByRole("heading", { name: "Verify your email" })).toBeVisible({ timeout: 25_000 });
  await expect(page.getByText(`Enter the one-time code sent to ${email}.`, { exact: false })).toBeVisible();
  await expect(page.getByRole("button", { name: /Use this code/ })).toBeVisible();
  await page.getByRole("button", { name: /Use this code/ }).click();
  await expect(page.getByLabel("Six-digit code")).toHaveValue(/^\d{6}$/);
  await expect(page.locator(".otp-entry")).toHaveClass(/complete/);
  await expect(page.locator(".otp-cells > span[data-filled=true]")).toHaveCount(6);
  await page.getByRole("button", { name: /Verify and continue/ }).click();
  await expect(page.getByRole("heading", { name: "Choose your workspace" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Your plan, before your workspace." })).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Build a clean workspace" })).toBeVisible();
  await page.getByRole("button", { name: /Open account menu for Premium Operator/ }).click();
  await page.getByRole("menuitem", { name: /Edit profile/ }).click();
  await expect(page.getByRole("dialog", { name: "Edit profile" })).toBeVisible();
  await page.getByLabel("Display name").fill("Premium Operator Updated");
  await expectNoSeriousAccessibilityViolations(page);
  await page.getByRole("button", { name: "Save profile" }).click();
  await expect(page.getByRole("status")).toContainText("Profile updated");
  await page.getByRole("button", { name: "Close profile editor" }).click();
  await expect(page.getByRole("button", { name: /Open account menu for Premium Operator Updated/ })).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);

  const workspaceKey = `ai-onboarding-${testInfo.project.name}-${Date.now()}`;
  await page.getByLabel("Organization name").fill("AI Onboarding Lab");
  await page.getByLabel("Workspace key").fill(workspaceKey);
  await page.getByRole("button", { name: /Create workspace/ }).click();
  await expect(page.getByRole("heading", { name: "AI starts with a real feature flag." })).toBeVisible();
  await expect(page.getByText("AI proposes rules; you review and publish a deterministic version.")).toBeVisible();
  await page.getByRole("link", { name: "Settings" }).click();
  await expect(page.getByRole("heading", { name: "Authenticator MFA" })).toBeVisible();
  const mfaSettings = page.locator(".mfa-settings");
  await mfaSettings.getByLabel("Current password").fill("Premium-Account-2026!");
  await mfaSettings.getByRole("button", { name: "Set up authenticator" }).click();
  const setupKey = (await mfaSettings.locator(".mfa-secret code").textContent())?.trim() ?? "";
  expect(setupKey).toMatch(/^[A-Z2-7]{32}$/);
  await mfaSettings.getByLabel("Current six-digit code").fill(totp(setupKey));
  await mfaSettings.getByRole("button", { name: "Verify and enable MFA" }).click();
  await expect(mfaSettings.getByText("Second factor enforced")).toBeVisible();
  const recoveryCode = (await mfaSettings.locator(".recovery-codes li code").first().textContent())?.trim() ?? "";
  expect(recoveryCode).toMatch(/^[A-Z2-9]{5}-[A-Z2-9]{5}$/);
  await page.getByRole("button", { name: /Open account menu for Premium Operator Updated/ }).click();
  await page.getByRole("menuitem", { name: /Sign out/ }).click();
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password").fill("Premium-Account-2026!");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByRole("heading", { name: "Verify it’s you" })).toBeVisible();
  await page.getByLabel("Authenticator or recovery code").fill(recoveryCode);
  await page.getByRole("button", { name: "Complete secure sign in" }).click();
  await expect(page.getByText("Control plane healthy")).toBeVisible({ timeout: 25_000 });
  await page.getByRole("link", { name: "Projects" }).click();
  await expect(page.getByRole("heading", { name: "AI starts with a real feature flag." })).toBeVisible();
  const projectForm = page.locator("#create-project");
  await projectForm.getByLabel("Name").fill("Demo Store");
  await projectForm.getByLabel("Project key").fill("demo-store");
  await projectForm.getByLabel("Description").fill("Onboarding project for the local AI targeting copilot.");
  await projectForm.getByRole("button", { name: "Create project and continue" }).click();
  await expect(page).toHaveURL(/onboarding=flag/);
  await expect(page.getByLabel("Feature flag onboarding")).toContainText("Project ready");
  const flagForm = page.locator(".creation-panel");
  await expect(flagForm).toHaveAttribute("open", "");
  await flagForm.getByLabel("Name").fill("New checkout");
  await flagForm.getByLabel("Key").fill("new-checkout");
  await flagForm.getByLabel("Description").fill("Controls the premium checkout experience.");
  await flagForm.getByLabel("Tags, comma separated").fill("checkout, onboarding");
  await flagForm.getByRole("button", { name: "Create flag" }).click();
  await expect(page).toHaveURL(/onboarding=ai/);
  await expect(page.getByLabel("AI targeting onboarding")).toContainText("Switchyard AI is directly below");
  await expect(page.getByRole("heading", { name: "Describe the audience. Review the rules." })).toBeVisible();
  await expect(page.getByLabel("Targeting intent for AI copilot")).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);
});

test("Pro CTA preserves subscription intent through account creation", async ({ page }) => {
  await page.goto("/login?mode=register&plan=pro");
  await expect(page.getByRole("heading", { name: "Create your account" })).toBeVisible();
  await expect(page.getByLabel("Selected subscription")).toContainText("Pro");
  await expect(page.getByLabel("Selected subscription")).toContainText("US$49");
  await expectNoSeriousAccessibilityViolations(page);
});

test("seeded management journey is keyboard reachable and accessible", async ({ page }) => {
  test.slow();
  const errors: string[] = [];
  const managementApiRequests: string[] = [];
  page.on("console", message => { if (message.type() === "error") errors.push(message.text()); });
  page.on("pageerror", error => errors.push(error.message));
  page.on("request", request => {
    if (new URL(request.url()).pathname.startsWith("/api/")) managementApiRequests.push(request.url());
  });

  await page.goto("/login");
  await expectNoSeriousAccessibilityViolations(page);
  await expect(page.getByRole("button", { name: /Continue with SSO/ })).toBeVisible();
  await expect(page.getByLabel("Organization key")).toBeVisible();
  await page.keyboard.press("Tab");
  await expect(page.getByRole("link", { name: "Switchyard" })).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(page.getByLabel("Email")).toBeFocused();
  await page.getByLabel("Email").fill(email);
  await page.keyboard.press("Tab");
  await expect(page.getByLabel("Password")).toBeFocused();
  await page.getByLabel("Password").fill(password);
  await page.keyboard.press("Enter");

  await expect(page.getByText("Control plane healthy")).toBeVisible({ timeout: 25_000 });
  await expect(page).toHaveURL(/\/organizations\/[^/]+\/overview$/);
  expect(managementApiRequests.some(url => new URL(url).pathname === "/api/auth/login")).toBe(true);
  expect(managementApiRequests.every(url => new URL(url).origin === new URL(page.url()).origin)).toBe(true);
  await page.getByRole("link", { name: "Switch organization" }).click();
  await expect(page.getByRole("heading", { name: "Choose your workspace" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Your plan, before your workspace." })).toHaveCount(0);
  await expect(page.getByRole("link", { name: /Switchyard Demo/ })).toHaveAttribute("href", /\/projects$/);
  const accountMenuTrigger = page.getByRole("button", { name: /Open account menu for/ });
  await expect(accountMenuTrigger).toBeVisible();
  await expect(page.getByRole("button", { name: "Sign out" })).toHaveCount(0);
  await accountMenuTrigger.click();
  await expect(page.getByRole("menu", { name: "Account options" })).toBeVisible();
  await expect(page.getByRole("menuitem", { name: /Plans & subscription/ })).toHaveAttribute("href", /\/billing$/);
  await expect(page.getByRole("menuitem", { name: /Account security/ })).toBeVisible();
  await expect(page.getByRole("menuitem", { name: /Switch workspace/ })).toBeVisible();
  await expect(page.getByRole("menuitem", { name: /Sign out/ })).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("menu", { name: "Account options" })).toBeHidden();
  await expect(accountMenuTrigger).toBeFocused();
  await expectNoSeriousAccessibilityViolations(page);
  await page.getByRole("link", { name: /Switchyard Demo/ }).click();
  await expect(page.getByRole("heading", { name: "Projects" })).toBeVisible();
  await page.getByRole("link", { name: /Demo Store/ }).click();
  await expect(page.getByRole("heading", { name: "Demo Store" })).toBeVisible();
  await expect(page.getByRole("link", { name: /New checkout/ })).toBeVisible();
  await expect(page.getByText(/demo00000001••••/)).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);

  await page.getByRole("link", { name: /New checkout/ }).click();
  await expect(page.getByRole("heading", { name: "New checkout" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Development configuration" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Version history" })).toBeVisible();
  await expect(page.getByRole("button", { name: "+ Add rule" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Describe the audience. Review the rules." })).toBeVisible();
  await expect(page.getByRole("button", { name: "Generate proposal" })).toBeDisabled();

  await page.getByLabel("Current environment").selectOption({ label: "Staging" });
  await expect(page.getByRole("heading", { name: "Staging configuration" })).toBeVisible();

  await page.keyboard.press("Control+K");
  await expect(page.getByRole("dialog")).toBeVisible();
  await expect(page.getByPlaceholder("Search projects, flags, team, audit…")).toBeFocused();
  await page.getByPlaceholder("Search projects, flags, team, audit…").fill("audit");
  await expect(page.getByRole("button", { name: /Audit log & metrics/ })).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);
  await page.keyboard.press("Escape");

  const initialTheme = await page.locator("html").getAttribute("data-theme");
  await page.getByRole("button", { name: "Toggle color theme" }).click();
  await expect.poll(() => page.locator("html").getAttribute("data-theme")).not.toBe(initialTheme);
  await expectNoSeriousAccessibilityViolations(page);
  expect(errors).toEqual([]);
});

test("commercial team surface exposes real roles and remains accessible", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Team members" }).click();
  await expect(page.getByRole("heading", { name: "Team members" })).toBeVisible();
  await expect(page.getByText("Demo Owner", { exact: false }).first()).toBeVisible();
  await expect(page.getByLabel("Role for Demo Owner")).toHaveValue("owner");
  await expect(page.getByRole("heading", { name: "Invite a teammate" })).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);
});

test("overview and security settings expose real account controls with reduced motion", async ({ page }) => {
  test.slow();
  await page.emulateMedia({ reducedMotion: "reduce" });
  await signIn(page);
  await openDemoWorkspace(page);
  await page.getByRole("link", { name: "Security center" }).click();
  await expect(page.getByRole("heading", { name: "Security center" })).toBeVisible();
  await expect(page.getByLabel("Live organization security posture")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Cybersecurity services" })).toBeVisible();
  await expect(page.getByText(/does not replace an independent penetration test/i)).toBeVisible();
  await expect(page.getByRole("link", { name: /Sessions and passwords/ })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Pentesting as a service" })).toBeVisible();
  await page.getByLabel("Engagement name").fill("Demo Store assessment");
  await page.getByLabel("Target type").selectOption({ label: "Web application and API" });
  await page.getByLabel("Testing mode").selectOption({ label: "Gray box" });
  await page.getByLabel("Requested window").fill("2026-08-15");
  await page.getByLabel(/I confirm the target/).check();
  await page.getByRole("button", { name: "Prepare assessment workspace" }).click();
  await expect(page.getByRole("status")).toContainText("Demo Store assessment");
  await expect(page.getByRole("status")).toContainText("Ready for verified lab");
  await page.getByRole("button", { name: "Run authorized assessment" }).click();
  await expect(page.getByRole("heading", { name: "Assessment evidence" })).toBeVisible();
  await expect(page.getByText(/Evidence ID/)).toBeVisible();
  await expect(page.getByText("Target responds", { exact: true })).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);
  await page.getByRole("link", { name: "Overview" }).click();
  await expect(page.getByRole("heading", { name: "Switchyard Demo" })).toBeVisible();
  await expect(page.getByText("Control plane healthy")).toBeVisible();
  await page.getByRole("link", { name: "Settings" }).click();
  await expect(page.getByRole("heading", { name: "Security settings" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Enterprise OIDC / SSO" })).toBeVisible();
  await expect(page.getByText("PKCE S256", { exact: false })).toBeVisible();
  await expect(page.getByText("http://localhost:3000/api/auth/oidc/callback")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Active sessions" })).toBeVisible();
  await expect(page.getByText("Current", { exact: true })).toBeVisible();
  const billingLink = page.getByRole("link", { name: "Billing" });
  const billingPath = await billingLink.getAttribute("href");
  await billingLink.click();
  await expect(page.getByRole("heading", { name: "Billing & subscription" })).toBeVisible();
  await expect(page.getByText("US$149", { exact: true })).toBeVisible();
  await expect(page.getByText("US$49", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Subscribe to Pro" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Subscribe to Business" })).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);
  await page.getByRole("link", { name: "GitHub" }).click();
  await expect(page.getByRole("heading", { name: "GitHub repositories" })).toBeVisible();
  const githubSetupHeading = page.getByRole("heading", { name: "Register the Switchyard GitHub App" });
  const githubTrustBoundaries = page.getByLabel("GitHub App security boundaries");
  await expect(githubSetupHeading.or(githubTrustBoundaries).first()).toBeVisible();
  if (await githubSetupHeading.count()) {
    await expect(githubSetupHeading).toBeVisible();
    await expect(page.getByText("Personal access tokens are intentionally unsupported.")).toBeVisible();
    await expect(page.getByText("http://localhost:3000/integrations/github/callback")).toBeVisible();
  } else {
    await expect(githubTrustBoundaries).toBeVisible();
    await expect(page.getByText("Short-lived installation tokens")).toBeVisible();
    await expect(page.getByText("No personal access tokens")).toBeVisible();
  }
  await expectNoSeriousAccessibilityViolations(page);
  await page.goto("/integrations/github/callback");
  await expect(page.getByRole("heading", { name: "Connection not completed" })).toBeVisible();
  await expect(page.getByText(/opened without a valid GitHub installation response/)).toBeVisible();
  await expect(page.getByRole("link", { name: "Return to GitHub setup" })).toHaveAttribute("href", /\/organizations\/[^/]+\/integrations\/github$/);
  await expectNoSeriousAccessibilityViolations(page);
  let releaseCheckout = () => {};
  const checkoutGate = new Promise<void>(resolve => { releaseCheckout = resolve; });
  const checkoutCancelledUrl = new URL(`${billingPath}?checkout=cancelled`, page.url()).toString();
  await page.route("**/api/organizations/*/billing/checkout", async route => {
    await checkoutGate;
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ url: checkoutCancelledUrl }),
    });
  });
  await page.goto(`${billingPath}?source=signup&plan=pro`);
  await expect(page.getByLabel("Subscription checkout progress")).toContainText("Pro checkout");
  const openingCheckout = page.getByRole("button", { name: /Opening secure checkout/ });
  const unavailableCheckout = page.getByText(/Hosted payment will open automatically after this plan's Stripe credentials are configured/);
  await expect(openingCheckout.or(unavailableCheckout).first()).toBeVisible();
  const hasHostedCheckout = await openingCheckout.isVisible();
  if (hasHostedCheckout) {
    await expect(openingCheckout).toBeDisabled();
  } else {
    await expect(unavailableCheckout).toBeVisible();
    await expect(page.getByRole("button", { name: "Subscribe to Pro" })).toBeDisabled();
  }
  const animationDuration = await page.locator(".page-header").evaluate(element => getComputedStyle(element).animationDuration);
  expect(Number.parseFloat(animationDuration)).toBeLessThanOrEqual(0.001);
  await expectNoSeriousAccessibilityViolations(page);
  if (hasHostedCheckout) {
    releaseCheckout();
    await expect(page).toHaveURL(/checkout=cancelled/);
    await expect(page.getByRole("status")).toContainText("Checkout cancelled");
  }

  await page.goto("/organizations/00000000-0000-0000-0000-000000000001/billing?checkout=success");
  await expect(page.getByRole("heading", { name: "This checkout belongs to another workspace" })).toBeVisible();
  await expect(page.getByText("demo@example.test", { exact: true })).toBeVisible();
  await expect(page.getByText("Switchyard did not expose its name, plan or billing data.")).toBeVisible();
  await expect(page.getByRole("link", { name: /^Continue to / })).toBeVisible();
  await expect(page.getByRole("button", { name: "Sign in with another account" })).toBeVisible();
  await expect(page.getByText(/Resource not found/i)).toHaveCount(0);
  await expectNoSeriousAccessibilityViolations(page);

  const authorizedOrganizationPath = new URL(billingPath ?? "", page.url()).pathname.replace(/\/billing$/, "");
  await page.goto(`${authorizedOrganizationPath}/projects/00000000-0000-0000-0000-000000000002`);
  await expect(page.getByRole("heading", { name: "This workspace is unavailable to this account" })).toBeVisible();
  await expect(page.getByText("demo@example.test", { exact: true })).toBeVisible();
  await expect(page.getByText(/Resource not found/i)).toHaveCount(0);
  await expectNoSeriousAccessibilityViolations(page);
});

test("audit metrics and live SDK demo render real seeded data", async ({ page }) => {
  await signIn(page);
  await openDemoWorkspace(page);
  await expect(page.getByRole("link", { name: "Audit log" })).toBeVisible();
  await page.getByRole("link", { name: "Audit log" }).click();
  await expect(page.getByRole("heading", { name: "Audit log & metrics" })).toBeVisible();
  await expect(page.getByLabel("Operational summary")).toBeVisible();
  await expectNoSeriousAccessibilityViolations(page);

  const sdkRequests: string[] = [];
  page.on("request", request => {
    if (request.url().includes("/api/sdk/")) sdkRequests.push(request.url());
  });
  const demoUrl = process.env.SWITCHYARD_DEMO_URL ?? "http://localhost:3000/demo-store";
  const demoOrigin = new URL(demoUrl).origin;
  const demoResponse = await page.goto(demoUrl);
  expect(demoResponse?.headers()["content-security-policy"]).toContain("connect-src 'self'");
  expect(demoResponse?.headers()["content-security-policy"]).not.toContain("'unsafe-eval'");
  expect(demoResponse?.headers()["x-frame-options"]).toBe("DENY");
  const unsupportedEvaluation = await page.request.post(`${demoOrigin}/demo-store/gateway/api/sdk/evaluate`, {
    headers: { "Content-Type": "text/plain" },
    data: "{}",
  });
  expect(unsupportedEvaluation.status()).toBe(415);
  const oversizedEvaluation = await page.request.post(`${demoOrigin}/demo-store/gateway/api/sdk/evaluate`, {
    data: { flagKey: "new-checkout", context: { payload: "x".repeat(33_000) } },
  });
  expect(oversizedEvaluation.status()).toBe(413);
  await expect(page.getByRole("heading", { name: /storefront that changes/i })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Express checkout" })).toBeVisible();
  await expect(page.getByLabel(/SDK (connected|degraded)/)).toBeVisible();
  await expect(page.getByText("Envío gratis en pedidos mayores a $900")).toBeVisible();
  await expect(page.getByLabel("Switchyard decision receipt")).toContainText("TARGETING_MATCH");
  const strategy = (await page.locator(".algorithm-note code").textContent())?.toLowerCase() ?? "popular";
  const expectedFirstProduct = strategy.includes("personal")
    ? "Workshop Tote"
    : strategy.includes("new")
      ? "Field Notes Pack"
      : "Transit Bottle";
  await expect(page.locator(".product-grid article").first()).toContainText(expectedFirstProduct);
  await expect.poll(() => sdkRequests.length).toBeGreaterThan(0);
  expect(sdkRequests.every(url => url.startsWith(`${demoOrigin}/demo-store/gateway/api/sdk/`))).toBe(true);
  await expectNoSeriousAccessibilityViolations(page);
});
