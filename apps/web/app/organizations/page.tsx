"use client";

import { FormEvent, Suspense, useCallback, useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import Link from "next/link";
import { api, CurrentUser, Organization } from "../../components/api";
import { AccountMenu } from "../../components/AccountMenu";
import { ProductToast } from "../../components/ProductUi";

function initials(name: string) {
  return name.split(/\s+/).slice(0, 2).map(part => part[0]).join("").toUpperCase();
}

function OrganizationsExperience() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const requestedPlan = searchParams.get("subscribe");
  const selectedPaidPlan = requestedPlan === "pro"
    ? "pro"
    : requestedPlan === "business" || requestedPlan === "team"
      ? "business"
      : null;
  const planName = selectedPaidPlan === "pro" ? "Pro" : selectedPaidPlan === "business" ? "Business" : null;
  const planPrice = selectedPaidPlan === "pro" ? "US$49" : selectedPaidPlan === "business" ? "US$149" : null;
  const [organizations, setOrganizations] = useState<Organization[] | null>(null);
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");
  const [name, setName] = useState("");
  const [slug, setSlug] = useState("");
  const [slugEdited, setSlugEdited] = useState(false);
  const load = useCallback(() => Promise.all([
    api<Organization[]>("/api/organizations"),
    api<CurrentUser>("/api/auth/me"),
  ]).then(([nextOrganizations, user]) => {
    setOrganizations(nextOrganizations);
    setCurrentUser(user);
  }).catch((reason: Error) => {
    if (reason.message.includes("Authentication")) router.push("/login");
    else setError(reason.message);
  }), [router]);
  useEffect(() => {
    void load();
  }, [load]);

  function updateName(value: string) {
    setName(value);
    if (!slugEdited) setSlug(value.toLowerCase().trim().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, ""));
  }

  async function create(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");
    try {
      const organization = await api<Organization>("/api/organizations", {
        method: "POST",
        body: JSON.stringify({ name, slug }),
      });
      router.push(selectedPaidPlan
        ? `/organizations/${organization.id}/billing?source=signup&plan=${selectedPaidPlan}`
        : `/organizations/${organization.id}/projects`);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to create organization.");
    }
  }

  async function acceptInvitation(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");
    const form = event.currentTarget;
    const data = new FormData(form);
    try {
      await api("/api/invitations/accept", { method: "POST", body: JSON.stringify({ token: data.get("token") }) });
      form.reset();
      setSuccess("Invitation accepted. Your new workspace is ready.");
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to accept this invitation.");
    }
  }

  return <main className="workspace-portal">
    <header className="portal-bar">
      <Link className="portal-brand" href="/organizations"><span className="brand-mark">S</span><span>Switchyard</span></Link>
      <AccountMenu user={currentUser} organizationId={organizations?.[0]?.id} onProfileUpdated={setCurrentUser}/>
    </header>

    <div className="portal-layout">
      <section className="portal-main" aria-labelledby="workspace-title">
        {selectedPaidPlan && planName && <aside className="subscription-intent" aria-label={`${planName} subscription setup`}>
          <span>PLAN SELECTED</span>
          <div><strong>{planName}</strong><p>Choose the organization that will own this subscription, then continue to the {planPrice} monthly hosted checkout.</p></div>
          <b>2 of 3</b>
        </aside>}
        <div className="portal-intro">
          <div><div className="eyebrow">{planName ? `${planName} · billing workspace` : "Control plane"}</div><h1 id="workspace-title">{planName ? "Choose the billing workspace" : "Choose your workspace"}</h1><p className="muted">{planName ? "Subscriptions belong to an organization so invoices, ownership and audit history remain explicit." : "Switch workspaces, accept an invitation or create another isolated control plane."}</p></div>
          <span className="workspace-count"><strong>{organizations?.length ?? "—"}</strong> available</span>
        </div>
        {error && <p className="notice error" role="alert">{error}</p>}
        {organizations === null ? <div className="portal-skeleton" aria-live="polite"><span/><span/><span/></div> : organizations.length ? <div className="workspace-list">
          {organizations.map((organization, index) => <Link className="workspace-option" href={selectedPaidPlan ? `/organizations/${organization.id}/billing?source=signup&plan=${selectedPaidPlan}` : `/organizations/${organization.id}/projects`} key={organization.id}>
            <span className="workspace-glyph" aria-hidden="true">{initials(organization.name)}</span>
            <span className="workspace-copy"><strong>{organization.name}</strong><small>{organization.slug}</small></span>
            <span className="workspace-meta"><span className="status">{organization.role}</span><small>{index === 0 ? "Last active workspace" : "Organization workspace"}</small></span>
            <span className="workspace-arrow" aria-hidden="true">{selectedPaidPlan ? "$" : "→"}</span>
          </Link>)}
        </div> : <div className="empty portal-empty"><span className="empty-mark" aria-hidden="true">◇</span><h2>Your first control plane starts here</h2><p className="muted">Create a workspace to receive development, staging and production environments.</p></div>}

        <details className="invitation-entry">
          <summary><span><strong>Have an invitation token?</strong><small>Join an existing organization</small></span><span aria-hidden="true">+</span></summary>
          <form className="invitation-form" onSubmit={acceptInvitation}>
            <label>Invitation token<input name="token" autoComplete="off" required placeholder="Paste the token from your invitation" /></label>
            <button className="secondary button">Accept invitation</button>
          </form>
        </details>
      </section>

      <aside className="create-workspace" id="new-workspace">
        <div className="create-index">{selectedPaidPlan ? "02" : "01"}</div>
        <div><div className="eyebrow">{planName ? `New ${planName} workspace` : "New organization"}</div><h2>{planName ? "Create and continue" : "Build a clean workspace"}</h2><p>{planName ? `Create the organization that will own the ${planName} subscription. Payment follows on the next screen.` : "Switchyard provisions a consistent environment topology and makes you the first owner."}</p></div>
        <form className="stack" onSubmit={create}>
          <label>Organization name<input name="name" value={name} onChange={event => updateName(event.target.value)} required maxLength={120} placeholder="Acme Engineering" /></label>
          <label>Workspace key<div className="slug-field"><span>switchyard.local/</span><input name="slug" value={slug} onChange={event => { setSlugEdited(true); setSlug(event.target.value.toLowerCase()); }} required pattern="[a-z0-9]+(?:-[a-z0-9]+)*" maxLength={80} placeholder="acme-engineering" /></div></label>
          <p className="field-help muted">Lowercase letters, numbers and hyphens. This key is permanent.</p>
          <button className="button">{selectedPaidPlan ? "Create and review subscription" : "Create workspace"} <span aria-hidden="true">→</span></button>
        </form>
        <div className="provision-list"><span><i/>Tenant isolation</span><span><i/>Three environments</span><span><i/>Immutable audit trail</span></div>
      </aside>
    </div>
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </main>;
}

export default function OrganizationsPage() {
  return <Suspense fallback={<main className="workspace-portal"><div className="portal-layout"><section className="portal-main"><div className="portal-skeleton" aria-live="polite"><span/><span/><span/></div></section></div></main>}>
    <OrganizationsExperience/>
  </Suspense>;
}
