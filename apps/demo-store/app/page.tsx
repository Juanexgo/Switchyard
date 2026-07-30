"use client";

import { useMemo, useState } from "react";
import { createSwitchyardClient, type EvaluationContext } from "@switchyard/node";
import { SwitchyardProvider, useBooleanFlag, useFeatureFlag, useSwitchyard } from "@switchyard/react";

const products = [
  { id: "field-notes", name: "Field Notes Pack", price: "$24", note: "Three recycled notebooks", category: "Desk system" },
  { id: "transit-bottle", name: "Transit Bottle", price: "$38", note: "Double-wall steel, 750 ml", category: "Daily carry" },
  { id: "workshop-tote", name: "Workshop Tote", price: "$46", note: "Waxed canvas and brass", category: "Field gear" },
];

export default function Page() {
  const [country, setCountry] = useState("MX");
  const [plan, setPlan] = useState("pro");
  const [targetingKey, setTargetingKey] = useState("user-123");
  const context = useMemo<EvaluationContext>(() => ({ targetingKey, email: "juan@example.com", country, plan }), [country, plan, targetingKey]);
  const client = useMemo(() => createSwitchyardClient({
    apiKey: "same-origin-evaluation-gateway",
    baseUrl: "/demo-store/gateway",
    pollingIntervalMs: 15_000,
    cacheTtlMs: 5_000,
    logLevel: "warn",
  }), []);

  return <SwitchyardProvider client={client} context={context}>
    <Storefront country={country} plan={plan} targetingKey={targetingKey} onCountry={setCountry} onPlan={setPlan} onTargetingKey={setTargetingKey} />
  </SwitchyardProvider>;
}

function Storefront({ country, plan, targetingKey, onCountry, onPlan, onTargetingKey }: { country: string; plan: string; targetingKey: string; onCountry(value: string): void; onPlan(value: string): void; onTargetingKey(value: string): void }) {
  const checkout = useBooleanFlag("new-checkout", false);
  const promotion = useFeatureFlag("promo-banner", "");
  const recommendations = useFeatureFlag("recommendation-algorithm", "popular");
  const { connectionState, context } = useSwitchyard();
  const algorithm = String(recommendations.value || "popular").toLowerCase();
  const rankedProducts = useMemo(() => {
    const order = algorithm.includes("personal")
      ? ["workshop-tote", "transit-bottle", "field-notes"]
      : algorithm.includes("new")
        ? ["field-notes", "workshop-tote", "transit-bottle"]
        : ["transit-bottle", "field-notes", "workshop-tote"];
    return order.map(id => products.find(product => product.id === id)!).filter(Boolean);
  }, [algorithm]);
  const connectionLabel = {
    connecting: "Connecting",
    connected: "Live",
    degraded: "Cached",
    offline: "Fallback",
    closed: "Closed",
  }[connectionState];

  return <main>
    <header className="topbar">
      <a className="brand" href="#top" aria-label="Switchyard Live Store home"><span aria-hidden="true">S</span><strong>Switchyard</strong><small>Live Store</small></a>
      <nav aria-label="Store navigation"><a href="#catalog">Collection</a><a href="#delivery-system">How it changes</a><a href="#checkout">Checkout</a></nav>
      <a className="manage-link" href="/organizations" aria-label="Open the Switchyard control plane">Manage flags <span aria-hidden="true">→</span></a>
      <div className={`connection connection-${connectionState}`} title={`Switchyard SDK is ${connectionState}`} aria-label={`SDK ${connectionState}`}><span aria-hidden="true" /><strong>{connectionLabel}</strong><small>SDK</small></div>
    </header>

    {promotion.value && <div className="promotion" role="status"><span>Live promotion</span><strong>{promotion.value}</strong><small>Audience: {country}</small></div>}

    <section className="hero" id="top">
      <div className="hero-copy"><p className="eyebrow"><span /> Interactive release lab</p><h1>The storefront that changes <em>without a release.</em></h1><p>This commerce experience is evaluated live by Switchyard. Change the audience and watch targeting, recommendations and checkout behavior respond without refreshing the page.</p><div className="hero-actions"><a className="primary" href="#checkout">See active checkout <span aria-hidden="true">↓</span></a><a className="text-link" href="#delivery-system">Follow the signal</a></div><div className="hero-proof"><span>01</span><p><strong>Real SDK traffic</strong>No static toggle or mocked payload</p><span>02</span><p><strong>Safe degradation</strong>Cached values and caller fallbacks</p></div></div>
      <aside className="audience-console" aria-label="Live audience simulator">
        <div className="console-header"><div><span className="console-kicker">Audience simulator</span><strong>Change evaluation context</strong></div><span className="live-indicator"><i aria-hidden="true" /> No redeploy</span></div>
        <div className="console-field">
          <label htmlFor="targeting-key">User identity</label>
          <select id="targeting-key" value={targetingKey} onChange={event => onTargetingKey(event.target.value)}><option value="user-123">user-123 · targeted</option><option value="user-456">user-456 · baseline</option></select>
          <small>Deterministic targeting key</small>
        </div>
        <div className="console-row">
          <div className="console-field"><label htmlFor="country">Country</label><select id="country" value={country} onChange={event => onCountry(event.target.value)}><option value="MX">Mexico</option><option value="US">United States</option><option value="CA">Canada</option></select></div>
          <div className="console-field"><label htmlFor="plan">Plan</label><select id="plan" value={plan} onChange={event => onPlan(event.target.value)}><option value="pro">Pro</option><option value="free">Free</option></select></div>
        </div>
        <details><summary><span>Inspect normalized context</span><span aria-hidden="true">+</span></summary><pre>{JSON.stringify(context, null, 2)}</pre></details>
        <div className="console-footer"><span>Stream</span><strong>{connectionState === "connected" ? "SSE connected" : connectionLabel}</strong><span>Refresh</span><strong>15 seconds</strong></div>
      </aside>
    </section>

    <section className="signal-strip" aria-label="Current Switchyard evaluations">
      <article><span>Experience</span><strong>{checkout.isLoading ? "Evaluating…" : checkout.value ? "Express checkout" : "Classic checkout"}</strong><code>new-checkout</code></article>
      <article><span>Decision</span><strong>{checkout.details?.reason ?? "Waiting for SDK"}</strong><code>{checkout.details?.source ?? "connecting"}</code></article>
      <article><span>Configuration</span><strong>{checkout.details?.variant ?? "—"}</strong><code>version {checkout.details?.version ?? "—"}</code></article>
      <article><span>Recommendation</span><strong>{recommendations.value}</strong><code>live ranking</code></article>
    </section>

    <section className="catalog" id="catalog" aria-labelledby="recommendation-title">
      <div className="section-heading"><div><p className="eyebrow">Ranked for this audience</p><h2 id="recommendation-title">Useful objects,<br/>selected by a flag.</h2></div><div className="algorithm-note"><span>Active strategy</span><code>{recommendations.value}</code><small>Changing the text flag reorders this collection.</small></div></div>
      <div className="product-grid">{rankedProducts.map((product, index) => <article key={product.id}><div className={`product-art product-${product.id}`}><span className="product-rank">0{index + 1}</span><span className="product-category">{product.category}</span><i aria-hidden="true" /></div><div className="product-meta"><div><h3>{product.name}</h3><p>{product.note}</p></div><strong>{product.price}</strong></div><button type="button" aria-label={`Add ${product.name} to the demo order`}>Add to order <span aria-hidden="true">+</span></button></article>)}</div>
    </section>

    <section className="delivery-system" id="delivery-system" aria-labelledby="delivery-title">
      <div className="system-intro"><p className="eyebrow">From control plane to customer</p><h2 id="delivery-title">One decision.<br/>Three visible outcomes.</h2><p>The UI is the last link in a real delivery path. Switchyard evaluates each flag for the current audience, then pushes configuration changes through SSE while polling repairs missed signals.</p></div>
      <ol className="system-flow">
        <li><span>01</span><div><strong>Context enters</strong><p>{targetingKey} · {country} · {plan}</p></div><code>browser</code></li>
        <li><span>02</span><div><strong>Rules evaluate</strong><p>{checkout.details?.reason ?? "Connecting to data plane"}</p></div><code>{checkout.details?.source ?? "pending"}</code></li>
        <li><span>03</span><div><strong>Interface reacts</strong><p>{checkout.value ? "Express path delivered" : "Classic path delivered"}</p></div><code>v{checkout.details?.version ?? "—"}</code></li>
      </ol>
    </section>

    <section className={`checkout ${checkout.value ? "checkout-new" : "checkout-classic"}`} id="checkout" aria-busy={checkout.isLoading}>
      <div className="checkout-heading"><div><p className="eyebrow">Live experiment · new-checkout</p><h2>{checkout.value ? "Express checkout" : "Classic checkout"}</h2><p>{checkout.value ? "The targeted experience compresses contact, delivery and payment into one confident decision." : "The baseline experience keeps each customer detail visible before review."}</p></div><div className="variant"><span>Serving now</span><strong>{checkout.details?.variant ?? "loading"}</strong><code>v{checkout.details?.version ?? "—"}</code></div></div>
      <div className="checkout-layout"><div className="checkout-transition" key={checkout.value ? "express" : "classic"}>{checkout.value ? <ExpressCheckout /> : <ClassicCheckout />}</div><aside className="decision-receipt" aria-label="Switchyard decision receipt"><div><span className="receipt-label">Decision receipt</span><span className={`receipt-state state-${connectionState}`}>{connectionLabel}</span></div><dl><div><dt>Flag</dt><dd>new-checkout</dd></div><div><dt>Value</dt><dd>{String(checkout.value)}</dd></div><div><dt>Reason</dt><dd>{checkout.details?.reason ?? "—"}</dd></div><div><dt>Source</dt><dd>{checkout.details?.source ?? "—"}</dd></div><div><dt>Variant</dt><dd>{checkout.details?.variant ?? "—"}</dd></div><div><dt>Version</dt><dd>{checkout.details?.version ?? "—"}</dd></div></dl><a href="/organizations">Change in Switchyard <span aria-hidden="true">→</span></a><small>The next configuration event updates this receipt and checkout without rebuilding the store.</small></aside></div>
    </section>

    <footer><a className="brand footer-brand" href="#top"><span aria-hidden="true">S</span><strong>Switchyard</strong><small>Live Store</small></a><p>A real commerce surface powered by environment-scoped evaluation, deterministic targeting and reactive configuration.</p><div><span>Unified product</span><strong>localhost:3000/demo-store</strong><span>Data plane</span><strong>{connectionLabel}</strong></div></footer>
  </main>;
}

function ExpressCheckout() { return <div className="checkout-grid"><div className="payment-card"><span className="secure-note">Protected demo payment</span><p>Order total</p><strong>$108.00</strong><button type="button">Complete demo order <span aria-hidden="true">→</span></button><small>No charge is made. Address and payment are simulated.</small></div><ol><li><span>1</span><div><strong>Contact</strong><p>juan@example.com</p></div><b>Confirmed</b></li><li><span>2</span><div><strong>Delivery</strong><p>Standard · 3–5 business days</p></div><b>Free</b></li><li><span>3</span><div><strong>Payment</strong><p>Demo card · •••• 4242</p></div><b>Ready</b></li></ol></div>; }
function ClassicCheckout() { return <form className="classic-form"><div className="form-section"><span>01 · Contact and delivery</span><div><label>Email<input type="email" defaultValue="juan@example.com" autoComplete="email" /></label><label>Address<input placeholder="Street and number" autoComplete="street-address" /></label></div></div><div className="form-section"><span>02 · Demo payment</span><div><label>Card number<input inputMode="numeric" placeholder="4242 4242 4242 4242" autoComplete="cc-number" /></label><label>Expiration<input inputMode="numeric" placeholder="MM / YY" autoComplete="cc-exp" /></label></div></div><button type="button">Continue to review <span aria-hidden="true">→</span></button><small>No payment is processed in this demonstration.</small></form>; }
