"use client";

import { useCallback, useEffect, useState } from "react";
import { useParams } from "next/navigation";
import { AppShell } from "../../../../../components/AppShell";
import { api, GitHubConnection, GitHubIntegration, GitHubRepository } from "../../../../../components/api";
import { ConfirmDialog, ConfirmRequest, ProductToast } from "../../../../../components/ProductUi";

function relativeTime(value?: string) {
  if (!value) return "Never synchronized";
  return new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" }).format(new Date(value));
}

export default function GitHubIntegrationPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const [integration, setIntegration] = useState<GitHubIntegration | null>(null);
  const [busy, setBusy] = useState("");
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  const load = useCallback(() => api<GitHubIntegration>(
    `/api/organizations/${organizationId}/integrations/github`,
  ).then(value => {
    setIntegration(value);
    setError("");
  }).catch((reason: Error) => setError(reason.message)), [organizationId]);

  useEffect(() => { void load(); }, [load]);
  useEffect(() => {
    const query = new URLSearchParams(window.location.search);
    if (query.get("connected") === "true")
      window.setTimeout(() => setSuccess("GitHub installation verified and repositories synchronized."), 0);
  }, []);

  async function connect(mode: "install" | "recover" = "install") {
    setBusy("connect");
    setError("");
    try {
      const setup = await api<{ installUrl: string; authorizeUrl: string; expiresAt: string }>(
        `/api/organizations/${organizationId}/integrations/github/setup`,
        { method: "POST", body: "{}" },
      );
      window.localStorage.setItem("switchyard.github.organization", organizationId);
      window.location.assign(mode === "recover" ? setup.authorizeUrl : setup.installUrl);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "GitHub setup could not start.");
      setBusy("");
    }
  }

  async function sync(connection: GitHubConnection) {
    setBusy(`sync-${connection.id}`);
    setError("");
    try {
      await api(`/api/organizations/${organizationId}/integrations/github/installations/${connection.id}/sync`, {
        method: "POST",
        body: "{}",
      });
      setSuccess(`${connection.accountLogin} repositories synchronized.`);
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Repositories could not be synchronized.");
    } finally {
      setBusy("");
    }
  }

  async function mapRepository(repository: GitHubRepository, projectId: string) {
    setBusy(`map-${repository.id}`);
    setError("");
    try {
      await api(`/api/organizations/${organizationId}/integrations/github/repositories/${repository.id}`, {
        method: "PATCH",
        body: JSON.stringify({ projectId: projectId || null }),
      });
      setSuccess(projectId ? `${repository.fullName} mapped to a Switchyard project.` : `${repository.fullName} mapping removed.`);
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Repository mapping could not be updated.");
    } finally {
      setBusy("");
    }
  }

  function disconnect(connection: GitHubConnection) {
    setConfirm({
      title: `Disconnect ${connection.accountLogin}?`,
      description: "Switchyard will remove its local repository metadata and project mappings. The GitHub App installation remains in GitHub until you uninstall it there.",
      confirmLabel: "Disconnect GitHub",
      tone: "danger",
      run: async () => {
        await api(`/api/organizations/${organizationId}/integrations/github/installations/${connection.id}`, { method: "DELETE" });
        setSuccess(`${connection.accountLogin} disconnected from Switchyard.`);
        await load();
      },
    });
  }

  return <AppShell organizationId={organizationId}>
    <header className="page-header github-page-header">
      <div><div className="eyebrow">Developer platform / repositories</div><h1>GitHub repositories</h1><p className="muted">Connect source control through a least-privilege GitHub App, then map each repository to the Switchyard project it delivers.</p></div>
      {integration?.configured && integration.canManage && <button className="button github-connect-button" type="button" onClick={() => void connect("install")} disabled={busy === "connect"}>{busy === "connect" ? <><i className="button-spinner" aria-hidden="true"/>Opening GitHub…</> : <><span aria-hidden="true">◆</span>Connect GitHub</>}</button>}
    </header>

    {error && <p className="notice error" role="alert">{error}</p>}
    {!integration && !error && <div className="section skeleton">Loading repository integration…</div>}

    {integration && !integration.configured && <section className="github-setup-boundary">
      <div className="github-mark" aria-hidden="true">GH</div>
      <div><span className="status">operator setup required</span><h2>Register the Switchyard GitHub App</h2><p>The product integration is implemented, but this deployment has no GitHub App credentials. Personal access tokens are intentionally unsupported.</p></div>
      <ol>
        <li><span>01</span><div><strong>Create a GitHub App</strong><small>Use the documented callback and webhook URLs.</small></div></li>
        <li><span>02</span><div><strong>Grant metadata read only</strong><small>Contents and Checks are not requested in this phase.</small></div></li>
        <li><span>03</span><div><strong>Inject server secrets</strong><small>App/client IDs, private key and webhook secret stay in the API.</small></div></li>
      </ol>
      <code>{integration.callbackUrl ?? "http://localhost:3000/integrations/github/callback"}</code>
    </section>}

    {integration?.configured && <section className="github-trust-strip" aria-label="GitHub App security boundaries">
      <div><i aria-hidden="true"/>GitHub App</div>
      <span>Short-lived installation tokens</span><span>Signed, idempotent webhooks</span><span>Tenant-scoped mappings</span><span>No personal access tokens</span>
    </section>}

    {integration?.configured && integration.connections.length === 0 && <section className="github-empty">
      <div className="github-empty-orbit" aria-hidden="true"><i/><b>◆</b></div>
      <span className="eyebrow">No repositories connected</span>
      <h2>Bring release context into Switchyard.</h2>
      <p>Install the GitHub App, choose the repositories it may see, and return here to map them to projects. Switchyard verifies your GitHub access before saving anything.</p>
      {integration.canManage ? <div className="github-empty-actions">
        <button className="button" type="button" onClick={() => void connect("install")} disabled={busy === "connect"}>Install GitHub App <span aria-hidden="true">↗</span></button>
        <button className="secondary button" type="button" onClick={() => void connect("recover")} disabled={busy === "connect"}>Verify an existing installation</button>
      </div> : <small>An owner or admin must connect the GitHub App.</small>}
    </section>}

    <div className="github-connections">
      {integration?.connections.map(connection => <section className="section github-connection" key={connection.id}>
        <header>
          <div className="github-account-mark" aria-hidden="true">{connection.accountLogin.slice(0, 2).toUpperCase()}</div>
          <div><small>{connection.accountType} · installation {connection.installationId}</small><h2>{connection.accountLogin}</h2><p>{connection.repositories.filter(item => item.isActive).length} accessible repositories · {connection.repositorySelection} selection</p></div>
          <span className={`status ${connection.status === "active" ? "" : "warning"}`}>{connection.status}</span>
          {integration.canManage && <div className="github-connection-actions">
            <button className="secondary button" type="button" onClick={() => void sync(connection)} disabled={busy === `sync-${connection.id}`}>{busy === `sync-${connection.id}` ? "Syncing…" : "Sync repositories"}</button>
            <a className="link-button" href={connection.manageUrl} target="_blank" rel="noreferrer">Manage in GitHub ↗</a>
            <button className="link-button danger" type="button" onClick={() => disconnect(connection)}>Disconnect</button>
          </div>}
        </header>
        <div className="github-sync-line"><span>Last synchronized</span><strong>{relativeTime(connection.lastSyncedAt)}</strong><i/></div>
        <div className="github-repository-list" role="list">
          {connection.repositories.map(repository => <article className={!repository.isActive ? "inactive" : ""} key={repository.id} role="listitem">
            <div className="github-repository-icon" aria-hidden="true">{repository.isPrivate ? "◈" : "◇"}</div>
            <div className="github-repository-copy">
              <a href={repository.htmlUrl} target="_blank" rel="noreferrer">{repository.fullName} <span aria-hidden="true">↗</span></a>
              <p><code>{repository.defaultBranch}</code><span>{repository.isPrivate ? "Private" : "Public"}</span>{repository.isArchived && <span>Archived</span>}{!repository.isActive && <span>Access removed</span>}</p>
            </div>
            <label>Switchyard project
              <select value={repository.projectId ?? ""} onChange={event => void mapRepository(repository, event.target.value)} disabled={!integration.canManage || !repository.isActive || busy === `map-${repository.id}`}>
                <option value="">Not mapped</option>
                {integration.projects.map(project => <option value={project.id} key={project.id}>{project.name} · {project.key}</option>)}
              </select>
            </label>
            <small className="github-pushed">Last push<br/><strong>{repository.pushedAt ? new Date(repository.pushedAt).toLocaleDateString() : "Not reported"}</strong></small>
          </article>)}
        </div>
      </section>)}
    </div>

    {integration?.configured && <section className="github-roadmap">
      <div><span className="status">active now</span><h3>Repository identity and release mapping</h3><p>Verified installation, metadata synchronization, signed activity and project mapping.</p></div>
      <div><span className="status neutral">next capability</span><h3>Code references and PR checks</h3><p>Flag usage scanning, stale-flag detection and pull-request annotations require separately reviewed Contents/Checks permissions.</p></div>
    </section>}
    <ConfirmDialog request={confirm} onClose={() => setConfirm(null)} />
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </AppShell>;
}
