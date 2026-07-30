"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { useParams, useSearchParams } from "next/navigation";
import Link from "next/link";
import { AppShell } from "../../../../components/AppShell";
import { api, ApiError, BillingPlan, BillingSummary, CurrentUser, Organization } from "../../../../components/api";

type CheckoutRecovery = {
  organizations: Organization[];
  user: CurrentUser;
};

export default function BillingPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const searchParams = useSearchParams();
  const checkoutReturn = searchParams.get("checkout") === "success"
    ? "success"
    : searchParams.get("checkout") === "cancelled"
      ? "cancelled"
      : null;
  const requestedPlan = searchParams.get("plan");
  const signupPlan = requestedPlan === "pro" ? "pro" : requestedPlan === "business" ? "business" : null;
  const fromSignup = searchParams.get("source") === "signup";
  const automaticCheckoutHandled = useRef(false);
  const [plans, setPlans] = useState<BillingPlan[] | null>(null);
  const [billing, setBilling] = useState<BillingSummary | null>(null);
  const [busy, setBusy] = useState("");
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");
  const [recovery, setRecovery] = useState<CheckoutRecovery | null>(null);
  const selectedSignupPlan = plans?.find(plan => plan.id === signupPlan);
  const signupStatusMessage = fromSignup && signupPlan && billing && selectedSignupPlan
    ? billing.plan === signupPlan
      ? `${selectedSignupPlan.name} is already active for this organization.`
      : !selectedSignupPlan.checkoutAvailable
        ? `Your workspace is ready and ${selectedSignupPlan.name} is selected. Hosted payment will open automatically after this plan's Stripe credentials are configured.`
        : ""
    : "";

  const load = useCallback(() => Promise.all([
    api<BillingPlan[]>("/api/billing/plans"),
    api<BillingSummary>(`/api/organizations/${organizationId}/billing`),
  ]).then(([nextPlans, nextBilling]) => {
      setPlans(nextPlans);
      setBilling(nextBilling);
      if (checkoutReturn === "success") setMessage("Checkout returned successfully. The subscription shown here reflects signed provider webhook processing.");
      if (checkoutReturn === "cancelled") setMessage("Checkout cancelled. No subscription change was made.");
    }).catch((reason: unknown) => {
      if (checkoutReturn && reason instanceof ApiError && reason.status === 404) return Promise.all([
          api<Organization[]>("/api/organizations"),
          api<CurrentUser>("/api/auth/me"),
        ]).then(([organizations, user]) => {
          setRecovery({ organizations, user });
        }).catch((recoveryReason: unknown) => {
          setError(recoveryReason instanceof Error ? recoveryReason.message : "Checkout return could not be recovered.");
        });
      setError(reason instanceof Error ? reason.message : "Billing could not be loaded.");
    }), [checkoutReturn, organizationId]);

  const checkout = useCallback(async (plan: "pro" | "business") => {
    setBusy(plan); setError(""); setMessage("");
    try {
      const result = await api<{ url: string }>(`/api/organizations/${organizationId}/billing/checkout`, {
        method: "POST",
        body: JSON.stringify({ plan }),
      });
      window.location.assign(result.url);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Hosted checkout could not start.");
      setBusy("");
    }
  }, [organizationId]);

  useEffect(() => { void load(); }, [load]);

  useEffect(() => {
    if (!fromSignup || !signupPlan || !plans || !billing || automaticCheckoutHandled.current) return;
    automaticCheckoutHandled.current = true;
    if (billing.plan === signupPlan) return;
    const selected = plans.find(plan => plan.id === signupPlan);
    if (!selected?.checkoutAvailable) return;
    const timer = window.setTimeout(() => void checkout(signupPlan), 0);
    return () => window.clearTimeout(timer);
  }, [billing, checkout, fromSignup, plans, signupPlan]);

  async function portal() {
    setBusy("portal"); setError("");
    try {
      const result = await api<{ url: string }>(`/api/organizations/${organizationId}/billing/portal`, { method: "POST", body: "{}" });
      window.location.assign(result.url);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Billing portal could not open.");
      setBusy("");
    }
  }

  async function reauthenticate() {
    setBusy("reauthenticate");
    setError("");
    try {
      await api("/api/auth/logout", { method: "POST", body: "{}" });
      window.location.assign("/login");
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Could not securely end this session.");
      setBusy("");
    }
  }

  if (checkoutReturn && billing === null) {
    const continueOrganization = recovery?.organizations[0];
    return <main className="checkout-return-shell">
      <header className="checkout-return-bar">
        <Link className="portal-brand" href="/"><span className="brand-mark">S</span><span>Switchyard</span></Link>
        <span><i aria-hidden="true"/>SECURE CHECKOUT RETURN</span>
      </header>
      <section className={`checkout-return-card${recovery ? "" : " loading"}`} aria-labelledby="checkout-return-title">
        {recovery ? <>
          <div className="checkout-return-signal" aria-hidden="true"><span>↗</span><i/></div>
          <div className="eyebrow">Account boundary protected</div>
          <h1 id="checkout-return-title">This checkout belongs to another workspace</h1>
          <p>You are signed in as <strong>{recovery.user.email}</strong>, but this account cannot access the organization in the Checkout return URL. Switchyard did not expose its name, plan or billing data.</p>
          <div className="checkout-return-facts" aria-label="Checkout recovery details">
            <article><span>01</span><div><strong>Payment state stays authoritative</strong><small>A URL parameter never activates a plan. Only a verified, idempotent Stripe webhook can do that.</small></div></article>
            <article><span>02</span><div><strong>Your current session is intact</strong><small>You can continue safely to one of this account&apos;s authorized workspaces.</small></div></article>
            <article><span>03</span><div><strong>Use the original account to confirm</strong><small>Sign in with the account that opened Checkout to view its subscription status.</small></div></article>
          </div>
          {checkoutReturn === "success" && <p className="notice success-notice" role="status">Stripe returned the browser to Switchyard. Sign in with the original account to confirm the webhook-backed subscription.</p>}
          {checkoutReturn === "cancelled" && <p className="notice" role="status">The hosted Checkout flow was cancelled; this return does not change a subscription.</p>}
          {error && <p className="notice error" role="alert">{error}</p>}
          <div className="checkout-return-actions">
            <Link className="button" href={continueOrganization ? `/organizations/${continueOrganization.id}/overview` : "/organizations"}>
              {continueOrganization ? `Continue to ${continueOrganization.name}` : "Choose a workspace"}
            </Link>
            <button className="button secondary" type="button" onClick={() => void reauthenticate()} disabled={busy === "reauthenticate"}>
              {busy === "reauthenticate" ? <><i className="button-spinner" aria-hidden="true"/>Ending current session…</> : "Sign in with another account"}
            </button>
            {continueOrganization && <Link className="checkout-return-link" href="/organizations">Choose another workspace</Link>}
          </div>
        </> : <>
          <div className="checkout-return-signal" aria-hidden="true"><span>S</span><i/></div>
          <div className="eyebrow">Verifying workspace access</div>
          <h1 id="checkout-return-title">Returning from secure Checkout</h1>
          <p>Switchyard is validating the current session before showing any organization or subscription details.</p>
          {error ? <>
            <p className="notice error" role="alert">{error}</p>
            <div className="checkout-return-actions">
              <button className="button" type="button" onClick={() => { setError(""); void load(); }}>Try again</button>
              <Link className="button secondary" href="/organizations">Choose a workspace</Link>
            </div>
          </> : <div className="checkout-return-progress" role="status"><i className="button-spinner" aria-hidden="true"/>Checking tenant access…</div>}
        </>}
      </section>
      <footer className="checkout-return-footer"><span>TENANT ISOLATION</span><span>SIGNED WEBHOOKS</span><span>HOSTED PAYMENT</span></footer>
    </main>;
  }

  return <AppShell organizationId={organizationId}>
    <header className="page-header billing-header">
      <div><div className="eyebrow">Commercial workspace</div><h1>Billing & subscription</h1><p className="muted">A predictable organization plan, with payment details handled by a hosted provider instead of Switchyard.</p></div>
      <span className="billing-current"><small>Current plan</small><strong>{billing?.plan ?? "loading"}</strong><b>{billing?.status ?? "—"}</b></span>
    </header>

    {error && <p className="notice error" role="alert">{error}</p>}
    {message && <p className="notice success-notice" role="status">{message}</p>}
    {signupStatusMessage && <p className="notice success-notice" role="status">{signupStatusMessage}</p>}
    {fromSignup && signupPlan && <aside className="checkout-intent" aria-label="Subscription checkout progress">
      <span><i aria-hidden="true"/>ACCOUNT VERIFIED</span>
      <div><strong>{signupPlan === "pro" ? "Pro" : "Business"} checkout</strong><small>{busy === signupPlan ? "Opening Stripe's secure payment page…" : "Workspace created · subscription selected · payment is the final step"}</small></div>
      <b>{busy === signupPlan ? <i className="button-spinner" aria-hidden="true"/> : "3 of 3"}</b>
    </aside>}

    <section className="billing-trust" aria-label="Billing guarantees">
      <article><span>01</span><div><strong>No card data in Switchyard</strong><small>Hosted checkout handles payment details.</small></div></article>
      <article><span>02</span><div><strong>Signed activation</strong><small>Only verified provider webhooks change paid access.</small></div></article>
      <article><span>03</span><div><strong>Organization pricing</strong><small>No per-targeted-user billing surprise.</small></div></article>
    </section>

    {plans === null || billing === null ? <div className="billing-skeleton" aria-live="polite"><span/><span/><span/></div> : <section className="subscription-grid" aria-label="Subscription plans">
      {plans.map((plan, index) => <article key={plan.id} className={plan.id === "pro" ? "featured" : ""}>
        <header><span>0{index + 1}</span><b>{billing.plan === plan.id ? "Current" : plan.id === "pro" ? "Recommended" : "Available"}</b></header>
        <h2>{plan.name}</h2><small className="plan-audience">{plan.audience}</small><p>{plan.description}</p>
        <div className="plan-price"><strong>{plan.price}</strong><small>{plan.interval}</small></div>
        <ul>{plan.features.map(feature => <li key={feature}><span aria-hidden="true">✓</span>{feature}</li>)}</ul>
        {plan.id === "community" && <button className="button secondary" type="button" disabled>Included by default</button>}
        {plan.id !== "community" && billing.plan !== plan.id && <button className="button" type="button" onClick={() => void checkout(plan.id === "pro" ? "pro" : "business")} disabled={!billing.canManage || busy === plan.id || !plan.checkoutAvailable}>
          {busy === plan.id ? <><i className="button-spinner" aria-hidden="true"/>Opening secure checkout…</> : `Subscribe to ${plan.name}`}
        </button>}
        {plan.id !== "community" && billing.plan === plan.id && <button className="button" type="button" onClick={() => void portal()} disabled={!billing.portalAvailable || busy === "portal"}>{busy === "portal" ? "Opening billing portal…" : "Manage subscription"}</button>}
        {plan.id !== "community" && !plan.checkoutAvailable && <small className="plan-boundary">Hosted checkout is implemented but disabled until this plan&apos;s Stripe price and signing credentials are configured.</small>}
      </article>)}
    </section>}

    <p className="billing-boundary"><span aria-hidden="true">!</span><strong>Payment boundary:</strong> Switchyard creates a hosted checkout session; it never collects card numbers. A paid subscription becomes active only after a signed, idempotent provider webhook.</p>
  </AppShell>;
}
