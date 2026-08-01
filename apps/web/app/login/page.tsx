"use client";

import { FormEvent, Suspense, useState, useSyncExternalStore } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { api, Organization } from "../../components/api";

const subscribeToHydration = () => () => {};

function isTransientTransportFailure(reason: unknown) {
  return reason instanceof TypeError
    || reason instanceof DOMException && ["AbortError", "TimeoutError"].includes(reason.name);
}

async function signInWithRecovery(body: string) {
  let lastFailure: unknown;
  for (let attempt = 0; attempt < 2; attempt += 1) {
    try {
      return await api<{ requiresMfa?: boolean; challengeToken?: string; expiresAt?: string }>("/api/auth/login", {
        method: "POST",
        body,
        signal: AbortSignal.timeout(20_000),
      });
      return;
    } catch (reason) {
      lastFailure = reason;
      if (!isTransientTransportFailure(reason) || attempt === 1) throw reason;
    }
  }
  throw lastFailure;
}

async function productDestination(selectedPlan: "pro" | "business" | null) {
  const fallback = selectedPlan ? `/organizations?subscribe=${selectedPlan}` : "/organizations";
  try {
    const organizations = await api<Organization[]>("/api/organizations");
    if (!organizations.length) return fallback;
    const lastOrganizationId = window.localStorage.getItem("switchyard.lastOrganization");
    const organization = organizations.find(item => item.id === lastOrganizationId) ?? organizations[0]!;
    return selectedPlan
      ? `/organizations/${organization.id}/billing?source=signup&plan=${selectedPlan}`
      : `/organizations/${organization.id}/overview`;
  } catch {
    return fallback;
  }
}

function LoginExperience() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const [mode, setMode] = useState<"login" | "register" | "verify" | "mfa" | "forgot" | "reset">(
    searchParams.get("mode") === "register" ? "register" : "login");
  const requestedPlan = searchParams.get("plan");
  const [selectedPlan] = useState<"pro" | "business" | null>(
    requestedPlan === "pro" ? "pro" : requestedPlan === "business" || requestedPlan === "team" ? "business" : null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [passwordValue, setPasswordValue] = useState("");
  const [pendingEmail, setPendingEmail] = useState("");
  const [developmentCode, setDevelopmentCode] = useState("");
  const [otpValue, setOtpValue] = useState("");
  const [mfaChallenge, setMfaChallenge] = useState("");
  const [ssoOrganization, setSsoOrganization] = useState("");
  const ready = useSyncExternalStore(subscribeToHydration, () => true, () => false);
  const planIntent = selectedPlan === "pro"
    ? { name: "Pro", price: "US$49", detail: "AI-assisted targeting and guided adoption" }
    : selectedPlan === "business"
      ? { name: "Business", price: "US$149", detail: "Release governance and security guidance" }
      : null;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setError(""); setMessage("");
    const data = new FormData(event.currentTarget);
    try {
      if (mode === "forgot") {
        await api("/api/auth/password/forgot", { method: "POST", body: JSON.stringify({ email: data.get("email") }) });
        setMessage("If the account exists, a reset message is ready in the local mail outbox.");
        setMode("reset");
        return;
      }
      if (mode === "reset") {
        if (data.get("password") !== data.get("confirmPassword")) throw new Error("Password confirmation does not match.");
        await api("/api/auth/password/reset", { method: "POST", body: JSON.stringify({ token: data.get("token"), password: data.get("password") }) });
        setMessage("Password updated. Sign in with your new credentials.");
        setMode("login");
        return;
      }
      if (mode === "verify") {
        await api("/api/auth/email/verify", { method: "POST", body: JSON.stringify({ email: pendingEmail, code: data.get("code") }) });
        setMessage("Email verified. Your secure workspace is ready.");
        router.push(await productDestination(selectedPlan));
        return;
      }
      if (mode === "mfa") {
        await api("/api/auth/mfa/verify", {
          method: "POST",
          body: JSON.stringify({ challengeToken: mfaChallenge, code: data.get("code") }),
        });
        setMessage("Second factor verified. Opening your workspace.");
        router.push(await productDestination(selectedPlan));
        return;
      }
      if (mode === "register" && data.get("password") !== data.get("confirmPassword")) throw new Error("Password confirmation does not match.");
      const body = JSON.stringify({ email: data.get("email"), password: data.get("password"), displayName: data.get("displayName") });
      if (mode === "login") {
        const result = await signInWithRecovery(body);
        if (result?.requiresMfa && result.challengeToken) {
          setMfaChallenge(result.challengeToken);
          setOtpValue("");
          setMode("mfa");
          setMessage("Password accepted. Complete the second factor to create a session.");
          return;
        }
      }
      else {
        const result = await api<{ email: string; verificationRequired: boolean; delivery: "email" | "local-preview"; developmentCode?: string }>("/api/auth/register", { method: "POST", body });
        setPendingEmail(result.email);
        setDevelopmentCode(result.developmentCode ?? "");
        setOtpValue("");
        setMode("verify");
        setMessage(result.delivery === "local-preview"
          ? "Local development inbox ready. Use the preview code below; production sends the same challenge by email."
          : `We sent a six-digit code to ${result.email}. It expires in 10 minutes.`);
        return;
      }
      router.push(await productDestination(selectedPlan));
    } catch (reason) {
      const text = reason instanceof Error ? reason.message : "Unable to continue.";
      if (mode === "login" && text.toLowerCase().includes("verify")) {
        setPendingEmail(String(data.get("email")));
        setMode("verify");
        setMessage("This account is waiting for email verification.");
      } else setError(text);
    }
    finally { setBusy(false); }
  }

  async function resendCode() {
    setBusy(true); setError(""); setMessage("");
    try {
      const result = await api<{ delivery?: "email" | "local-preview"; developmentCode?: string }>("/api/auth/email/resend", { method: "POST", body: JSON.stringify({ email: pendingEmail }) });
      setDevelopmentCode(result.developmentCode ?? "");
      setOtpValue("");
      setMessage(result.delivery === "local-preview"
        ? "A fresh code is available in the local development inbox below."
        : `A new code was sent to ${pendingEmail}.`);
    } catch (reason) { setError(reason instanceof Error ? reason.message : "A new code could not be sent."); }
    finally { setBusy(false); }
  }

  async function startSso(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true); setError(""); setMessage("");
    try {
      const result = await api<{ authorizationUrl: string; providerName: string }>("/api/auth/oidc/start", {
        method: "POST",
        body: JSON.stringify({ organizationSlug: ssoOrganization }),
      });
      setMessage(`Redirecting securely to ${result.providerName}…`);
      window.location.assign(result.authorizationUrl);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Enterprise sign-in is unavailable.");
      setBusy(false);
    }
  }

  const title = mode === "login" ? "Sign in" : mode === "register" ? "Create your account" : mode === "verify" ? "Verify your email" : mode === "mfa" ? "Verify it’s you" : mode === "forgot" ? "Recover access" : "Set a new password";
  const action = mode === "login" ? "Sign in" : mode === "register" ? "Create secure account" : mode === "verify" ? "Verify and continue" : mode === "mfa" ? "Complete secure sign in" : mode === "forgot" ? "Send reset message" : "Reset password";
  const passwordScore = [passwordValue.length >= 12, /[a-z]/.test(passwordValue) && /[A-Z]/.test(passwordValue), /\d/.test(passwordValue), /[^a-zA-Z0-9]/.test(passwordValue)].filter(Boolean).length;

  function changeMode(nextMode: typeof mode) {
    setMode(nextMode);
    setError("");
    setMessage("");
    setPasswordValue("");
    setDevelopmentCode("");
    setOtpValue("");
    setMfaChallenge("");
    setShowPassword(false);
  }

  return <main className="auth-shell">
    <section className="auth-story" aria-label="Switchyard product introduction">
      <Link className="auth-brand" href="/"><span className="brand-mark">S</span>Switchyard</Link>
      <div><div className="eyebrow">Feature management under your control</div><h2>Ship safely.<br/>Pay predictably.</h2><p>Self-hosted feature delivery for growing teams, with clear SDKs, audit and rollback included.</p></div>
      <ul><li><span>01</span>Simple adoption and OpenFeature compatibility</li><li><span>02</span>Organization and project-based pricing direction</li><li><span>03</span>Built in LATAM with Spanish-first onboarding</li></ul>
      <small>Open-source · Self-hosted · Built in Latin America</small>
    </section>
    <section className="auth-panel auth-mode" aria-labelledby="title" key={mode}>
    <div className="eyebrow">Secure workspace</div>
    <h1 id="title">{title}</h1>
    {planIntent && mode !== "forgot" && mode !== "reset" && <div className="auth-plan-intent" aria-label="Selected subscription">
      <span>{planIntent.name}</span><strong>{planIntent.price} <small>/ organization / month</small></strong><i>{planIntent.detail} · hosted checkout after workspace setup</i>
    </div>}
    <p className="muted">{mode === "forgot" ? "Enter the email attached to your workspace." : mode === "reset" ? "Use the one-time token from the local mail provider." : mode === "verify" ? `Enter the one-time code sent to ${pendingEmail}. The code is hashed at rest and expires after 10 minutes.` : mode === "mfa" ? "Enter the current code from your authenticator, or one unused recovery code. No browser session exists until this succeeds." : "Manage feature delivery with explicit ownership and an immutable audit trail."}</p>
    <form className="stack" onSubmit={submit}>
      {mode === "register" && <label>Display name<input name="displayName" autoComplete="name" required maxLength={120} /></label>}
      {mode !== "reset" && mode !== "verify" && mode !== "mfa" && <label>Email<input name="email" type="email" autoComplete="email" required /></label>}
      {mode === "verify" && <label className="otp-field"><span>Six-digit code</span><div className={`otp-entry ${otpValue.length === 6 ? "complete" : ""}`}><input className="otp-native-input" name="code" inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{6}" minLength={6} maxLength={6} required autoFocus aria-describedby="otp-help otp-progress" value={otpValue} onChange={event => setOtpValue(event.target.value.replace(/\D/g, "").slice(0, 6))} /><div className="otp-cells" aria-hidden="true">{Array.from({ length: 6 }, (_, index) => <span key={index} data-filled={index < otpValue.length} data-current={index === otpValue.length && otpValue.length < 6}>{otpValue[index] || "·"}</span>)}</div><i className="otp-complete-mark" aria-hidden="true">✓</i></div><small id="otp-help">Five attempts · ten-minute expiry · one-minute resend cooldown</small><span className="sr-only" id="otp-progress" aria-live="polite">{otpValue.length === 6 ? "Code complete." : `${otpValue.length} of 6 digits entered.`}</span></label>}
      {mode === "mfa" && <label className="otp-field"><span>Authenticator or recovery code</span><div className="password-field mfa-code-field"><input name="code" inputMode="text" autoComplete="one-time-code" minLength={6} maxLength={11} required autoFocus placeholder="123456 or XXXXX-XXXXX" /></div><small>Five attempts · five-minute challenge · recovery codes work once</small></label>}
      {mode === "verify" && developmentCode && <aside className="development-otp" aria-label="Local development email preview">
        <div><small>LOCAL EMAIL PREVIEW</small><strong>{developmentCode}</strong></div>
        <button type="button" onClick={() => setOtpValue(developmentCode)}>Use this code <span aria-hidden="true">→</span></button>
        <p>This shortcut exists only with the local file provider. Production never returns an OTP to the browser.</p>
      </aside>}
      {mode === "reset" && <label>Reset token<input name="token" autoComplete="one-time-code" required /></label>}
      {(mode === "login" || mode === "register" || mode === "reset") && <div className="auth-password-control"><label htmlFor="auth-password">Password</label><div className="password-field"><input id="auth-password" name="password" type={showPassword ? "text" : "password"} autoComplete={mode === "login" ? "current-password" : "new-password"} minLength={12} required value={passwordValue} onChange={event => setPasswordValue(event.target.value)} /><button type="button" onClick={() => setShowPassword(value => !value)} aria-label={showPassword ? "Conceal credential" : "Reveal credential"}>{showPassword ? "Hide" : "Show"}</button></div></div>}
      {(mode === "register" || mode === "reset") && <><label>Confirm password<input name="confirmPassword" type={showPassword ? "text" : "password"} autoComplete="new-password" minLength={12} required /></label><div className="password-strength" aria-label={`Password strength ${passwordScore} of 4`}><span className={passwordScore > 0 ? "active" : ""}/><span className={passwordScore > 1 ? "active" : ""}/><span className={passwordScore > 2 ? "active" : ""}/><span className={passwordScore > 3 ? "active" : ""}/><small>12+ characters; avoid your email and common phrases</small></div></>}
      {error && <p className="error" role="alert">{error}</p>}
      {message && <p className="notice success-notice" role="status">{message}</p>}
      <button className="button auth-submit" disabled={busy || !ready}>{busy ? <><i className="button-spinner" aria-hidden="true"/>Securing your request…</> : <>{action}<span aria-hidden="true">→</span></>}</button>
      {mode === "login" && <div className="auth-links"><button className="link-button" type="button" onClick={() => changeMode("register")}>Create an account</button><button className="link-button" type="button" onClick={() => changeMode("forgot")}>Forgot password?</button></div>}
      {mode === "verify" && <div className="auth-links"><button className="link-button" type="button" disabled={busy} onClick={() => void resendCode()}>Send another code</button><button className="link-button" type="button" onClick={() => changeMode("login")}>Use another account</button></div>}
      {mode === "mfa" && <div className="auth-links"><button className="link-button" type="button" onClick={() => changeMode("login")}>Cancel and use another account</button></div>}
      {mode !== "login" && mode !== "verify" && mode !== "mfa" && <button className="button secondary" type="button" onClick={() => changeMode("login")}>Back to sign in</button>}
    </form>
    {mode === "login" && <div className="enterprise-login">
      <div className="auth-divider"><span>or use company identity</span></div>
      <form onSubmit={startSso}>
        <label>Organization key<input value={ssoOrganization} onChange={event => setSsoOrganization(event.target.value.toLowerCase().replace(/[^a-z0-9-]/g, ""))} placeholder="acme-engineering" autoComplete="organization" required maxLength={80}/></label>
        <button className="button secondary" disabled={busy}>Continue with SSO <span aria-hidden="true">↗</span></button>
      </form>
      <small>Authorization Code + PKCE · signed identity tokens · organization-bound access</small>
    </div>}
    <div className="auth-assurance"><span><i aria-hidden="true"/>Protected sessions</span><span>CSRF defense</span><span>Tenant isolation</span></div>
  </section></main>;
}

export default function LoginPage() {
  return <Suspense fallback={<main className="auth-shell" aria-label="Loading secure account experience"><section className="auth-story"/><section className="auth-panel"><div className="portal-skeleton" aria-live="polite"><span/><span/><span/></div></section></main>}>
    <LoginExperience/>
  </Suspense>;
}
