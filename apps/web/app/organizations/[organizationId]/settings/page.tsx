"use client";

import { FormEvent, useCallback, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { AppShell } from "../../../../components/AppShell";
import { api, CurrentUser, SessionSummary } from "../../../../components/api";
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
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const load = useCallback(() => Promise.all([
    api<CurrentUser>("/api/auth/me"),
    api<SessionSummary[]>("/api/auth/sessions"),
  ]).then(([nextUser, nextSessions]) => {
    setUser(nextUser);
    setSessions(nextSessions);
    setError("");
  }).catch((reason: Error) => setError(reason.message)), []);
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

  return <AppShell organizationId={organizationId}>
    <header className="page-header">
      <div><div className="eyebrow">Account protection</div><h1>Security settings</h1><p className="muted">Control credentials and every browser currently signed in as {user?.email ?? "this account"}.</p></div>
      <span className="security-score"><strong>4/4</strong><span>core controls active</span></span>
    </header>
    {error && <p className="notice error" role="alert">{error}</p>}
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
    </section>
    <ConfirmDialog request={confirm} onClose={() => setConfirm(null)} />
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </AppShell>;
}
