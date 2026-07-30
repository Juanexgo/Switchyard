"use client";

import Link from "next/link";
import { FormEvent, useCallback, useEffect, useMemo, useState } from "react";
import { useParams, useRouter, useSearchParams } from "next/navigation";
import { api, ApiKey, ApiKeySecret, FlagSummary, Project } from "../../../../../components/api";
import { AppShell } from "../../../../../components/AppShell";
import { ConfirmDialog, ConfirmRequest, ProductToast } from "../../../../../components/ProductUi";

function parseDefault(type: string, raw: string): unknown {
  if (type === "boolean") return raw === "true";
  if (type === "number") { const value = Number(raw); if (!Number.isFinite(value)) throw new Error("Enter a valid number."); return value; }
  if (type === "json") return JSON.parse(raw) as unknown;
  return raw;
}

export default function ProjectPage() {
  const { organizationId, projectId } = useParams<{ organizationId: string; projectId: string }>();
  const router = useRouter();
  const searchParams = useSearchParams();
  const flagOnboarding = searchParams.get("onboarding") === "flag";
  const [project, setProject] = useState<Project | null>(null); const [flags, setFlags] = useState<FlagSummary[] | null>(null);
  const [keys, setKeys] = useState<Record<string, ApiKey[]>>({}); const [secret, setSecret] = useState(""); const [error, setError] = useState("");
  const [query, setQuery] = useState(""); const [success, setSuccess] = useState(""); const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const load = useCallback(() => Promise.all([api<Project>(`/api/projects/${projectId}`), api<FlagSummary[]>(`/api/projects/${projectId}/flags`)]).then(async ([nextProject, nextFlags]) => { setProject(nextProject); setFlags(nextFlags); const entries = await Promise.all(nextProject.environments.map(async environment => [environment.id, await api<ApiKey[]>(`/api/environments/${environment.id}/api-keys`)] as const)); setKeys(Object.fromEntries(entries)); }).catch((reason: Error) => setError(reason.message)), [projectId]);
  useEffect(() => { void load(); }, [load]);
  const visibleFlags = useMemo(() => (flags ?? []).filter(flag => `${flag.name} ${flag.key} ${flag.type} ${flag.tags.join(" ")}`.toLowerCase().includes(query.toLowerCase())), [flags, query]);

  async function createFlag(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); const form = event.currentTarget; const data = new FormData(form); setError("");
    try { const type = String(data.get("type")); const created = await api<FlagSummary>(`/api/projects/${projectId}/flags`, { method: "POST", body: JSON.stringify({ key: data.get("key"), name: data.get("name"), description: data.get("description"), type, defaultValue: parseDefault(type, String(data.get("defaultValue"))), tags: String(data.get("tags") || "").split(",").map(x => x.trim()).filter(Boolean), reason: "Created from dashboard" }) }); router.push(`/organizations/${organizationId}/projects/${projectId}/flags/${created.id}?onboarding=ai`); }
    catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to create flag."); }
  }

  async function createKey(environmentId: string) {
    try { const created = await api<ApiKeySecret>(`/api/environments/${environmentId}/api-keys`, { method: "POST", body: JSON.stringify({ name: "SDK key" }) }); setSecret(created.secret); setSuccess("SDK key created. Copy the secret before leaving this page."); await load(); }
    catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to create key."); }
  }
  function rotateKey(environmentId: string, keyId: string) {
    setConfirm({ title: "Rotate this SDK key?", description: "The current secret will stop authenticating immediately. Connected applications must be updated with the newly generated secret.", confirmLabel: "Rotate key", tone: "danger", run: async () => {
      try { const created = await api<ApiKeySecret>(`/api/environments/${environmentId}/api-keys/${keyId}/rotate`, { method: "POST", body: "{}" }); setSecret(created.secret); setSuccess("SDK key rotated. Copy the new secret now."); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to rotate key."); }
    } });
  }
  function revokeKey(environmentId: string, keyId: string) {
    setConfirm({ title: "Revoke this SDK key?", description: "Applications using this key will lose access immediately. This action cannot reveal or restore the current secret.", confirmLabel: "Revoke key", tone: "danger", run: async () => {
      try { await api(`/api/environments/${environmentId}/api-keys/${keyId}`, { method: "DELETE" }); setSuccess("SDK key revoked."); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to revoke key."); }
    } });
  }
  function archiveProject() {
    setConfirm({ title: `Archive ${project?.name ?? "this project"}?`, description: "All project environments and flags will leave active management views. Historical versions and audit events remain available.", confirmLabel: "Archive project", tone: "danger", run: async () => {
      try { await api(`/api/projects/${projectId}`, { method: "PATCH", body: JSON.stringify({ status: "archived" }) }); setSuccess("Project archived."); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to archive project."); }
    } });
  }
  async function restoreProject() {
    setError("");
    try {
      await api(`/api/projects/${projectId}`, { method: "PATCH", body: JSON.stringify({ status: "active" }) });
      setSuccess("Project restored to active management.");
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to restore project.");
    }
  }
  async function toggleEnvironment(environmentId: string, status: string) {
    try { await api(`/api/environments/${environmentId}`, { method: "PATCH", body: JSON.stringify({ status: status === "active" ? "archived" : "active" }) }); setSuccess(`Environment ${status === "active" ? "archived" : "restored"}.`); await load(); } catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to update environment."); }
  }

  return <AppShell organizationId={organizationId} projectId={projectId}>
    <header className="page-header">
      <div><div className="eyebrow">Project</div><h1>{project?.name ?? "Loading project…"}</h1><p className="muted">{project?.description}</p></div>
      <div className="actions"><code className="key-chip">{project?.key}</code>{project?.status === "active" ? <button className="secondary button" onClick={archiveProject}>Archive project</button> : project && <button className="button" onClick={() => void restoreProject()}>Restore project</button>}</div>
    </header>
    {error && <p className="notice error" role="alert">{error}</p>}
    {flagOnboarding && <aside className="ai-onboarding-notice" aria-label="Feature flag onboarding">
      <span aria-hidden="true">02</span><div><strong>Project ready. Create the flag that AI will help target.</strong><small>Open the panel below, choose a type and default value, then Switchyard takes you directly to the copilot.</small></div><b>2 of 3</b>
    </aside>}
    <section className="section">
      <div className="section-heading flag-toolbar">
        <div><h2>Feature flags</h2><p className="muted">Typed configuration with one version stream per environment.</p></div>
        <label className="filter-field"><span className="sr-only">Search feature flags</span><input type="search" placeholder="Search flags…" value={query} onChange={event => setQuery(event.target.value)} /></label>
      </div>
      {flags === null ? <div className="skeleton">Loading flags…</div> : flags.length ? <div className="table-wrap">
        <table><thead><tr><th>Flag</th><th>Type</th><th>Status</th><th>Updated</th></tr></thead><tbody>{visibleFlags.map(flag => <tr key={flag.id}>
          <td><Link href={`/organizations/${organizationId}/projects/${projectId}/flags/${flag.id}`}><strong>{flag.name}</strong><br/><code>{flag.key}</code></Link>{flag.tags.length > 0 && <div className="tag-list">{flag.tags.map(tag => <span key={tag}>{tag}</span>)}</div>}</td>
          <td>{flag.type}</td><td><span className="status">{flag.status}</span></td><td>{new Date(flag.updatedAt).toLocaleDateString()}</td>
        </tr>)}</tbody></table>
        {visibleFlags.length === 0 && <div className="empty"><h3>No matching flags</h3><p className="muted">Try another name, key, type or tag.</p></div>}
      </div> : <div className="empty"><h3>No flags yet</h3><p className="muted">Create the first typed flag below.</p></div>}
      <details className="creation-panel" open={flagOnboarding}>
        <summary><span><strong>Create feature flag</strong><small>Add a typed flag to all three environments</small></span><span aria-hidden="true">+</span></summary>
        <form className="form-grid" onSubmit={createFlag}><label>Name<input name="name" required/></label><label>Key<input name="key" required pattern="[a-z][a-z0-9._-]+"/></label><label>Type<select name="type"><option value="boolean">Boolean</option><option value="string">Text</option><option value="number">Number</option><option value="json">JSON</option></select></label><label>Default value<input name="defaultValue" defaultValue="false" required/></label><label>Description<input name="description"/></label><label>Tags, comma separated<input name="tags"/></label><button className="button">Create flag</button></form>
      </details>
    </section>
    <section className="section"><h2>Environments & API keys</h2><p className="muted">The full SDK secret is shown only once. Switchyard stores a keyed hash.</p>{secret && <div className="secret" role="status"><strong>Copy this secret now</strong><code>{secret}</code><button className="secondary button" onClick={() => void navigator.clipboard.writeText(secret)}>Copy</button></div>}<div className="environment-grid">{project?.environments.map(environment => <article className="environment" key={environment.id}><div className="resource-heading"><h3>{environment.name}</h3><span className="status">{environment.status}</span></div><code>{environment.key}</code><ul className="key-list">{(keys[environment.id] ?? []).map(key => <li key={key.id}><span>{key.name}<br/><code>{key.prefix}••••</code></span><span className="key-actions">{key.revokedAt ? <span className="muted">revoked</span> : <><button className="link-button" onClick={() => rotateKey(environment.id, key.id)}>Rotate</button><button className="link-button danger" onClick={() => revokeKey(environment.id, key.id)}>Revoke</button></>}</span></li>)}</ul><div className="actions"><button className="secondary button" onClick={() => void createKey(environment.id)}>Create SDK key</button><button className="link-button" onClick={() => void toggleEnvironment(environment.id, environment.status)}>{environment.status === "active" ? "Archive" : "Restore"} environment</button></div></article>)}</div></section>
    <ConfirmDialog request={confirm} onClose={() => setConfirm(null)} />
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </AppShell>;
}
