"use client";

import { FormEvent, useCallback, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { AppShell } from "../../../../components/AppShell";
import { api, CurrentUser, EnterpriseOidcProvider, EnterpriseOidcStatus, MfaEnrollment, MfaStatus, Organization, SessionSummary } from "../../../../components/api";
import { ConfirmDialog, ConfirmRequest, ProductToast } from "../../../../components/ProductUi";

function sessionName(userAgent: string) {
  if (/Firefox/i.test(userAgent)) return "Firefox";
  if (/Edg/i.test(userAgent)) return "Microsoft Edge";
  if (/Chrome|Chromium/i.test(userAgent)) return "Chrome";
  if (/Safari/i.test(userAgent)) return "Safari";
  return userAgent === "Existing session" ? "Existing session" : "Unknown browser";
}

export default function SecuritySettingsPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const router = useRouter();
  const [user, setUser] = useState<CurrentUser | null>(null);
  const [sessions, setSessions] = useState<SessionSummary[] | null>(null);
  const [mfa, setMfa] = useState<MfaStatus | null>(null);
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [oidc, setOidc] = useState<EnterpriseOidcProvider | null>(null);
  const [oidcCallbackUrl, setOidcCallbackUrl] = useState("http://localhost:3000/api/auth/oidc/callback");
  const [mfaEnrollment, setMfaEnrollment] = useState<MfaEnrollment | null>(null);
  const [recoveryCodes, setRecoveryCodes] = useState<string[]>([]);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const load = useCallback(() => Promise.all([
    api<CurrentUser>("/api/auth/me"),
    api<SessionSummary[]>("/api/auth/sessions"),
    api<MfaStatus>("/api/auth/mfa"),
    api<Organization>(`/api/organizations/${organizationId}`),
    api<EnterpriseOidcStatus>(`/api/organizations/${organizationId}/sso`),
  ]).then(([nextUser, nextSessions, nextMfa, nextOrganization, nextOidc]) => {
    setUser(nextUser);
    setSessions(nextSessions);
    setMfa(nextMfa);
    setOrganization(nextOrganization);
    setOidc(nextOidc.configured ? nextOidc : null);
    setOidcCallbackUrl(nextOidc.callbackUrl);
    setError("");
  }).catch((reason: Error) => setError(reason.message)), [organizationId]);
  useEffect(() => { void load(); }, [load]);

  async function changePassword(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    const nextPassword = String(data.get("newPassword"));
    if (nextPassword !== String(data.get("confirmPassword"))) {
      setError("New password confirmation does not match.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      await api("/api/auth/password/change", { method: "POST", body: JSON.stringify({ currentPassword: data.get("currentPassword"), newPassword: nextPassword }) });
      form.reset();
      setSuccess("Password changed. Other active sessions were revoked.");
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to change password.");
    } finally {
      setBusy(false);
    }
  }

  function revoke(session: SessionSummary) {
    setConfirm({
      title: session.current ? "Sign out this session?" : `Revoke ${sessionName(session.userAgent)}?`,
      description: session.current ? "You will return to the sign-in screen immediately." : "That browser will lose access on its next request.",
      confirmLabel: session.current ? "Sign out" : "Revoke session",
      tone: "danger",
      run: async () => {
        await api(`/api/auth/sessions/${session.id}`, { method: "DELETE" });
        if (session.current) router.push("/login");
        else {
          setSuccess("Session revoked.");
          await load();
        }
      },
    });
  }

  async function revokeOthers() {
    setError("");
    try {
      await api("/api/auth/sessions/revoke-others", { method: "POST", body: "{}" });
      setSuccess("All other sessions were revoked.");
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to revoke other sessions.");
    }
  }

  async function beginMfa(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    setBusy(true); setError(""); setSuccess(""); setRecoveryCodes([]);
    try {
      const enrollment = await api<MfaEnrollment>("/api/auth/mfa/enrollment", {
        method: "POST",
        body: JSON.stringify({ currentPassword: data.get("currentPassword") }),
      });
      setMfaEnrollment(enrollment);
      form.reset();
      setSuccess("Authenticator enrollment started. Confirm the current code before it expires.");
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to start MFA enrollment.");
    } finally { setBusy(false); }
  }

  async function confirmMfa(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    setBusy(true); setError(""); setSuccess("");
    try {
      const result = await api<{ recoveryCodes: string[]; notice: string }>("/api/auth/mfa/enrollment/confirm", {
        method: "POST",
        body: JSON.stringify({ code: data.get("code") }),
      });
      setRecoveryCodes(result.recoveryCodes);
      setMfaEnrollment(null);
      form.reset();
      setSuccess(result.notice);
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to confirm MFA.");
    } finally { setBusy(false); }
  }

  async function manageMfa(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    const action = String((event.nativeEvent as SubmitEvent).submitter?.getAttribute("value") ?? "");
    setBusy(true); setError(""); setSuccess("");
    try {
      const body = JSON.stringify({ currentPassword: data.get("currentPassword"), code: data.get("code") });
      if (action === "regenerate") {
        const result = await api<{ recoveryCodes: string[]; notice: string }>("/api/auth/mfa/recovery-codes", { method: "POST", body });
        setRecoveryCodes(result.recoveryCodes);
        setSuccess(result.notice);
      } else {
        await api("/api/auth/mfa", { method: "DELETE", body });
        setRecoveryCodes([]);
        setSuccess("Multi-factor authentication disabled. Other sessions were revoked.");
      }
      form.reset();
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to update MFA.");
    } finally { setBusy(false); }
  }

  async function saveOidc(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    const list = (name: string) => String(data.get(name) ?? "").split(",").map(value => value.trim()).filter(Boolean);
    setBusy(true); setError(""); setSuccess("");
    try {
      const next = await api<EnterpriseOidcProvider>(`/api/organizations/${organizationId}/sso`, {
        method: "PUT",
        body: JSON.stringify({
          displayName: data.get("displayName"), issuer: data.get("issuer"), clientId: data.get("clientId"), clientSecret: data.get("clientSecret"),
          tokenEndpointAuthMethod: data.get("tokenEndpointAuthMethod"), allowedDomains: list("allowedDomains"), accessMode: data.get("accessMode"),
          autoProvision: data.get("autoProvision") === "on", defaultRole: data.get("defaultRole"), roleClaim: data.get("roleClaim"),
          adminClaimValues: list("adminClaimValues"), developerClaimValues: list("developerClaimValues"), breakGlassEmails: list("breakGlassEmails"),
        }),
      });
      setOidc(next);
      setOidcCallbackUrl(next.callbackUrl);
      form.querySelector<HTMLInputElement>('input[name="clientSecret"]')!.value = "";
      setSuccess("Enterprise OIDC policy verified and saved.");
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to save enterprise SSO.");
    } finally { setBusy(false); }
  }

  function disableOidc() {
    setConfirm({
      title: "Disable enterprise SSO?",
      description: "New OIDC sign-ins will stop and required-SSO enforcement will be removed. Existing sessions remain individually revocable.",
      confirmLabel: "Disable SSO",
      tone: "danger",
      run: async () => {
        await api(`/api/organizations/${organizationId}/sso`, { method: "DELETE" });
        setOidc(null);
        setSuccess("Enterprise SSO disabled.");
      },
    });
  }

  return <AppShell organizationId={organizationId}>
    <header className="page-header">
      <div><div className="eyebrow">Account protection</div><h1>Security settings</h1><p className="muted">Control credentials and every browser currently signed in as {user?.email ?? "this account"}.</p></div>
      <span className="security-score"><strong>{mfa?.enabled ? "5/5" : "4/5"}</strong><span>{mfa?.enabled ? "MFA active" : "core controls active"}</span></span>
    </header>
    {error && <p className="notice error" role="alert">{error}</p>}
    <section className="section enterprise-sso" aria-labelledby="sso-heading">
      <div className="section-heading"><div><div className="eyebrow">Organization identity</div><h2 id="sso-heading">Enterprise OIDC / SSO</h2><p className="muted">Bind {organization?.name ?? "this organization"} to one verified identity provider with PKCE, signed tokens and explicit access policy.</p></div><span className={`status ${oidc?.enabled ? "" : "neutral"}`}>{oidc?.enabled ? oidc.accessMode : "not configured"}</span></div>
      {organization?.role !== "owner" ? <p className="muted">Only an organization owner can change identity-provider credentials and enforcement.</p> : <form className="sso-configuration" key={oidc?.updatedAt ?? "new"} onSubmit={saveOidc}>
        <div className="sso-assurance"><span><strong>01</strong>Discovery verified</span><span><strong>02</strong>PKCE S256</span><span><strong>03</strong>Issuer + audience + nonce</span><span><strong>04</strong>JWKS rotation</span></div>
        <div className="sso-form-grid">
          <label>Provider name<input name="displayName" defaultValue={oidc?.displayName ?? "Company identity"} required maxLength={80}/></label>
          <label>Issuer URL<input name="issuer" type="url" defaultValue={oidc?.issuer ?? ""} placeholder="https://login.example.com/tenant/v2.0" required/></label>
          <label>Client ID<input name="clientId" defaultValue={oidc?.clientId ?? ""} autoComplete="off" required maxLength={300}/></label>
          <label>Client secret<input name="clientSecret" type="password" autoComplete="new-password" required={!oidc?.clientSecretConfigured} placeholder={oidc?.clientSecretConfigured ? "Stored encrypted · leave blank to retain" : "Required once"}/></label>
          <label>Token authentication<select name="tokenEndpointAuthMethod" defaultValue={oidc?.tokenEndpointAuthMethod ?? "client_secret_basic"}><option value="client_secret_basic">client_secret_basic</option><option value="client_secret_post">client_secret_post</option></select></label>
          <label>Allowed domains<input name="allowedDomains" defaultValue={oidc?.allowedDomains.join(", ") ?? user?.email.split("@")[1] ?? ""} placeholder="company.com, subsidiary.com" required/></label>
          <label>Access policy<select name="accessMode" defaultValue={oidc?.accessMode ?? "optional"}><option value="optional">Optional alongside password</option><option value="required">Required for organization</option></select></label>
          <label>Default provisioned role<select name="defaultRole" defaultValue={oidc?.defaultRole ?? "viewer"}><option value="viewer">Viewer</option><option value="developer">Developer</option></select></label>
          <label>Role claim<input name="roleClaim" defaultValue={oidc?.roleClaim ?? "groups"} placeholder="groups" required/></label>
          <label>Admin claim values<input name="adminClaimValues" defaultValue={oidc?.adminClaimValues.join(", ") ?? "switchyard-admins"}/></label>
          <label>Developer claim values<input name="developerClaimValues" defaultValue={oidc?.developerClaimValues.join(", ") ?? "switchyard-developers"}/></label>
          <label>Break-glass owner emails<input name="breakGlassEmails" type="text" defaultValue={oidc?.breakGlassEmails.join(", ") ?? user?.email ?? ""} placeholder="owner@company.com" aria-describedby="break-glass-help"/></label>
        </div>
        <label className="sso-check"><input name="autoProvision" type="checkbox" defaultChecked={oidc?.autoProvision ?? false}/><span><strong>Just-in-time provisioning</strong><small>Create verified accounts and memberships only after a valid provider token.</small></span></label>
        <div className="sso-callback"><span>Registered callback URL</span><code>{oidcCallbackUrl}</code></div>
        <p className="field-help muted" id="break-glass-help">Required SSO needs MFA on the owner account and keeps only listed owners as password break-glass access. OIDC can never grant the owner role.</p>
        <div className="button-row"><button className="button" disabled={busy}>{busy ? "Validating provider…" : oidc ? "Verify and update SSO" : "Verify and connect SSO"}</button>{oidc?.enabled && <button className="button danger" type="button" onClick={disableOidc}>Disable SSO</button>}</div>
      </form>}
    </section>
    <section className="section mfa-settings" aria-labelledby="mfa-heading">
      <div className="section-heading"><div><h2 id="mfa-heading">Authenticator MFA</h2><p className="muted">Require a time-based authenticator or one unused recovery code after every successful password check.</p></div><span className={`status ${mfa?.enabled ? "" : "warning"}`}>{mfa?.enabled ? "enabled" : "available"}</span></div>
      {!mfa?.enabled && !mfaEnrollment && <form className="stack security-form" onSubmit={beginMfa}>
        <label>Current password<input type="password" name="currentPassword" autoComplete="current-password" required /></label>
        <button className="button" disabled={busy}>{busy ? "Preparing…" : "Set up authenticator"}</button>
      </form>}
      {!mfa?.enabled && mfaEnrollment && <div className="mfa-enrollment">
        <div className="mfa-secret"><span>Manual setup key</span><code>{mfaEnrollment.secret}</code><small>Use this key in 1Password, Bitwarden, Google Authenticator, Microsoft Authenticator or another TOTP application.</small></div>
        <details><summary>Authenticator provisioning URI</summary><code>{mfaEnrollment.provisioningUri}</code></details>
        <form className="stack security-form" onSubmit={confirmMfa}>
          <label>Current six-digit code<input name="code" inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{6}" minLength={6} maxLength={6} required /></label>
          <button className="button" disabled={busy}>{busy ? "Verifying…" : "Verify and enable MFA"}</button>
        </form>
      </div>}
      {mfa?.enabled && <div className="mfa-enabled">
        <p><strong>Second factor enforced</strong><span className="muted">Enabled {mfa.mfaEnabledAt ? new Date(mfa.mfaEnabledAt).toLocaleDateString() : "for this account"} · {mfa.recoveryCodesRemaining} recovery codes remaining</span></p>
        <form className="stack security-form" onSubmit={manageMfa}>
          <label>Current password<input type="password" name="currentPassword" autoComplete="current-password" required /></label>
          <label>Authenticator or recovery code<input name="code" autoComplete="one-time-code" minLength={6} maxLength={11} required /></label>
          <div className="button-row"><button className="button secondary" name="action" value="regenerate" disabled={busy}>Replace recovery codes</button><button className="button danger" name="action" value="disable" disabled={busy}>Disable MFA</button></div>
        </form>
      </div>}
      {recoveryCodes.length > 0 && <aside className="recovery-codes" aria-live="polite">
        <div><strong>Save these recovery codes now</strong><small>Each code works once. They are not stored in recoverable form and will not be displayed again.</small></div>
        <ul>{recoveryCodes.map(code => <li key={code}><code>{code}</code></li>)}</ul>
        <button className="button secondary" type="button" onClick={() => void navigator.clipboard.writeText(recoveryCodes.join("\n"))}>Copy codes</button>
      </aside>}
    </section>
    <div className="settings-grid">
      <section className="section">
        <div className="section-heading"><div><h2>Change password</h2><p className="muted">Confirm your current credential before rotating it.</p></div><span className="status">protected</span></div>
        <form className="stack security-form" onSubmit={changePassword}>
          <label>Current password<input type="password" name="currentPassword" autoComplete="current-password" required /></label>
          <label>New password<input type="password" name="newPassword" autoComplete="new-password" minLength={12} required aria-describedby="password-policy" /></label>
          <label>Confirm new password<input type="password" name="confirmPassword" autoComplete="new-password" minLength={12} required /></label>
          <p className="field-help muted" id="password-policy">Use 12–256 characters. Avoid your email, common phrases and the product name.</p>
          <button className="button" disabled={busy}>{busy ? "Updating…" : "Update password"}</button>
        </form>
      </section>
      <section className="section">
        <div className="section-heading"><div><h2>Active sessions</h2><p className="muted">Session secrets are hashed, expiring and individually revocable.</p></div>{(sessions?.length ?? 0) > 1 && <button className="link-button danger" type="button" onClick={() => void revokeOthers()}>Revoke others</button>}</div>
        {sessions === null ? <div className="skeleton">Loading sessions…</div> : <div className="session-list">{sessions.map(session => <article key={session.id}>
          <span className={`session-icon ${session.current ? "current" : ""}`} aria-hidden="true">{session.current ? "●" : "◌"}</span>
          <div><strong>{sessionName(session.userAgent)} {session.current && <span className="you-label">Current</span>}</strong><p className="muted">Last active {new Date(session.lastSeenAt).toLocaleString()}</p><small className="muted">Expires {new Date(session.expiresAt).toLocaleDateString()}</small></div>
          <button className="link-button danger" type="button" onClick={() => revoke(session)}>{session.current ? "Sign out" : "Revoke"}</button>
        </article>)}</div>}
      </section>
    </div>
    <section className="security-controls" aria-label="Implemented security controls">
      <article><span>01</span><strong>Brute-force defense</strong><small>Persistent account lockout plus IP rate limits</small></article>
      <article><span>02</span><strong>CSRF protection</strong><small>Fixed-time double-submit validation</small></article>
      <article><span>03</span><strong>Tenant authorization</strong><small>Backend membership and role checks</small></article>
      <article><span>04</span><strong>Secret hygiene</strong><small>Hashed sessions and environment keys</small></article>
      <article><span>05</span><strong>Authenticator MFA</strong><small>{mfa?.enabled ? "TOTP enforced with one-use recovery codes" : "Available for account enrollment"}</small></article>
      <article><span>06</span><strong>Enterprise SSO</strong><small>{oidc?.enabled ? `${oidc.displayName} · ${oidc.accessMode}` : "OIDC provider ready to configure"}</small></article>
    </section>
    <ConfirmDialog request={confirm} onClose={() => setConfirm(null)} />
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </AppShell>;
}
