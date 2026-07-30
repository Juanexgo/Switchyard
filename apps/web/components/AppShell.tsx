"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { ReactNode, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { api, ApiError, CurrentUser, Environment, Organization, Project } from "./api";
import { AccountMenu } from "./AccountMenu";

type AppShellProps = {
  organizationId: string;
  projectId?: string;
  accessPath?: string;
  environmentName?: string;
  children: ReactNode;
};

type Destination = { label: string; description: string; href: string; keywords: string };
type WorkspaceRecovery = { requestedId: string; organizations: Organization[]; user: CurrentUser };
type WorkspaceFailure = { requestedId: string; message: string };

export function AppShell({ organizationId, projectId, accessPath, environmentName, children }: AppShellProps) {
  const pathname = usePathname();
  const router = useRouter();
  const dialogRef = useRef<HTMLDialogElement>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const [organizationName, setOrganizationName] = useState("Organization");
  const [projectName, setProjectName] = useState("Project");
  const [environments, setEnvironments] = useState<Environment[]>([]);
  const [selectedEnvironmentId, setSelectedEnvironmentId] = useState("");
  const [query, setQuery] = useState("");
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null);
  const [validatedOrganizationId, setValidatedOrganizationId] = useState("");
  const [workspaceRecovery, setWorkspaceRecovery] = useState<WorkspaceRecovery | null>(null);
  const [workspaceFailure, setWorkspaceFailure] = useState<WorkspaceFailure | null>(null);
  const [sessionBusy, setSessionBusy] = useState(false);

  useEffect(() => {
    void api<CurrentUser>("/api/auth/me").then(setCurrentUser).catch(() => undefined);
    void Promise.all([
      api<Organization>(`/api/organizations/${organizationId}`),
      projectId ? api<Project>(`/api/projects/${projectId}`) : Promise.resolve(null),
      accessPath ? api<unknown>(accessPath) : Promise.resolve(null),
    ]).then(([organization, project]) => {
      if (project && project.organizationId !== organizationId) throw new ApiError("Resource not found.", 404);
      setOrganizationName(organization.name);
      setValidatedOrganizationId(organizationId);
      setWorkspaceRecovery(null);
      setWorkspaceFailure(null);
      window.localStorage.setItem("switchyard.lastOrganization", organizationId);
      if (project) {
        setProjectName(project.name);
        setEnvironments(project.environments);
        setSelectedEnvironmentId(project.environments[0]?.id || "");
      }
    }).catch((reason: unknown) => {
      if (reason instanceof ApiError && reason.status === 401) {
        router.replace("/login");
        return;
      }
      if (reason instanceof ApiError && reason.status === 404) {
        void Promise.all([
          api<Organization[]>("/api/organizations"),
          api<CurrentUser>("/api/auth/me"),
        ]).then(([organizations, user]) => {
          setCurrentUser(user);
          setWorkspaceRecovery({ requestedId: organizationId, organizations, user });
        }).catch((recoveryReason: unknown) => setWorkspaceFailure({
          requestedId: organizationId,
          message: recoveryReason instanceof Error ? recoveryReason.message : "Workspace access could not be verified.",
        }));
        return;
      }
      setWorkspaceFailure({
        requestedId: organizationId,
        message: reason instanceof Error ? reason.message : "Workspace access could not be verified.",
      });
    });
  }, [accessPath, organizationId, projectId, router]);

  useEffect(() => {
    const stored = window.localStorage.getItem("switchyard.theme");
    const next = stored === "dark" || stored === "light" ? stored : window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
    document.documentElement.dataset.theme = next;
  }, []);

  const openPalette = useCallback(() => {
    setQuery("");
    if (!dialogRef.current?.open) dialogRef.current?.showModal();
    window.requestAnimationFrame(() => searchRef.current?.focus());
  }, []);

  useEffect(() => {
    function shortcut(event: KeyboardEvent) {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
        event.preventDefault();
        openPalette();
      }
    }
    window.addEventListener("keydown", shortcut);
    return () => window.removeEventListener("keydown", shortcut);
  }, [openPalette]);

  const destinations = useMemo<Destination[]>(() => {
    const items: Destination[] = [
      { label: "Overview", description: "Organization health and delivery summary", href: `/organizations/${organizationId}/overview`, keywords: "overview home organization health" },
      { label: "Projects", description: "All projects in this organization", href: `/organizations/${organizationId}/projects`, keywords: "projects organization" },
      { label: "Audit log & metrics", description: "Evaluation traffic and configuration history", href: `/organizations/${organizationId}/audit`, keywords: "audit metrics evaluations history" },
      { label: "Team members", description: "People, roles and organization invitations", href: `/organizations/${organizationId}/team`, keywords: "team members people invitations roles access" },
      { label: "Security center", description: "Live posture, controls and security services", href: `/organizations/${organizationId}/security`, keywords: "security cybersecurity posture services hardening sessions audit" },
      { label: "GitHub repositories", description: "Connect repositories and map them to projects", href: `/organizations/${organizationId}/integrations/github`, keywords: "github repositories integration source code app install" },
      { label: "Billing & subscription", description: "Plan, subscription and hosted checkout", href: `/organizations/${organizationId}/billing`, keywords: "billing subscription plan payment checkout invoice" },
      { label: "Security settings", description: "Password and active sessions", href: `/organizations/${organizationId}/settings`, keywords: "settings security password sessions account" },
      { label: "Switch organization", description: "Choose another workspace", href: "/organizations", keywords: "organization workspace switch" },
    ];
    if (projectId) items.splice(1, 0, { label: "Feature flags", description: `Flags in ${projectName}`, href: `/organizations/${organizationId}/projects/${projectId}`, keywords: "flags project features" });
    const currentEnvironment = environmentName ?? environments.find(item => item.id === selectedEnvironmentId)?.name;
    if (currentEnvironment) items.splice(2, 0, { label: "Change environment", description: `Current: ${currentEnvironment}`, href: "#context-environment", keywords: "environment development staging production" });
    return items;
  }, [environmentName, environments, organizationId, projectId, projectName, selectedEnvironmentId]);

  const visibleDestinations = destinations.filter(item => `${item.label} ${item.description} ${item.keywords}`.toLowerCase().includes(query.trim().toLowerCase()));

  function goTo(href: string) {
    dialogRef.current?.close();
    if (href.startsWith("#")) {
      const target = document.querySelector<HTMLElement>(href);
      target?.scrollIntoView({ behavior: "smooth", block: "start" });
      target?.querySelector<HTMLElement>("select, button, input")?.focus();
      return;
    }
    router.push(href);
  }

  function toggleTheme() {
    const next = document.documentElement.dataset.theme === "dark" ? "light" : "dark";
    document.documentElement.dataset.theme = next;
    window.localStorage.setItem("switchyard.theme", next);
  }

  function changeEnvironment(environmentId: string) {
    setSelectedEnvironmentId(environmentId);
    const selected = environments.find(item => item.id === environmentId);
    if (!selected) return;
    const tab = Array.from(document.querySelectorAll<HTMLButtonElement>('[role="tab"]')).find(item => item.textContent?.toLowerCase().includes(selected.name.toLowerCase()));
    if (tab) { tab.click(); tab.focus(); return; }
    const heading = Array.from(document.querySelectorAll<HTMLHeadingElement>("h2, h3")).find(item => item.textContent?.trim() === selected.name);
    heading?.closest("article")?.scrollIntoView({ behavior: "smooth", block: "center" });
  }

  async function signInWithAnotherAccount() {
    setSessionBusy(true);
    try {
      await api("/api/auth/logout", { method: "POST", body: "{}" });
      window.location.assign("/login");
    } catch (reason) {
      setWorkspaceFailure({
        requestedId: organizationId,
        message: reason instanceof Error ? reason.message : "Could not securely end this session.",
      });
      setSessionBusy(false);
    }
  }

  const projectsHref = `/organizations/${organizationId}/projects`;
  const overviewHref = `/organizations/${organizationId}/overview`;
  const projectHref = projectId ? `/organizations/${organizationId}/projects/${projectId}` : undefined;
  const auditHref = `/organizations/${organizationId}/audit`;
  const teamHref = `/organizations/${organizationId}/team`;
  const securityHref = `/organizations/${organizationId}/security`;
  const githubHref = `/organizations/${organizationId}/integrations/github`;
  const billingHref = `/organizations/${organizationId}/billing`;
  const settingsHref = `/organizations/${organizationId}/settings`;

  if (validatedOrganizationId !== organizationId) {
    const recovery = workspaceRecovery?.requestedId === organizationId ? workspaceRecovery : null;
    const failure = workspaceFailure?.requestedId === organizationId ? workspaceFailure : null;
    const continueOrganization = recovery?.organizations[0];
    return <main className="checkout-return-shell">
      <header className="checkout-return-bar">
        <Link className="portal-brand" href="/"><span className="brand-mark">S</span><span>Switchyard</span></Link>
        <span><i aria-hidden="true"/>TENANT ACCESS CHECK</span>
      </header>
      <section className={`checkout-return-card${recovery ? "" : " loading"}`} aria-labelledby="workspace-access-title">
        {recovery ? <>
          <div className="checkout-return-signal" aria-hidden="true"><span>↗</span><i/></div>
          <div className="eyebrow">Account boundary protected</div>
          <h1 id="workspace-access-title">This workspace is unavailable to this account</h1>
          <p>You are signed in as <strong>{recovery.user.email}</strong>. The workspace or resource in this link is not part of this account&apos;s authorized access, so Switchyard did not expose any of its data.</p>
          <div className="checkout-return-facts" aria-label="Workspace recovery details">
            <article><span>01</span><div><strong>Foreign resources stay private</strong><small>Missing and unauthorized resources intentionally share the same backend response.</small></div></article>
            <article><span>02</span><div><strong>Your session remains safe</strong><small>No membership, project, flag or billing detail was disclosed by this link.</small></div></article>
            <article><span>03</span><div><strong>Continue with authorized access</strong><small>Open one of this account&apos;s workspaces or authenticate with a different account.</small></div></article>
          </div>
          {failure && <p className="notice error" role="alert">{failure.message}</p>}
          <div className="checkout-return-actions">
            <Link className="button" href={continueOrganization ? `/organizations/${continueOrganization.id}/overview` : "/organizations"}>
              {continueOrganization ? `Continue to ${continueOrganization.name}` : "Choose a workspace"}
            </Link>
            <button className="button secondary" type="button" onClick={() => void signInWithAnotherAccount()} disabled={sessionBusy}>
              {sessionBusy ? <><i className="button-spinner" aria-hidden="true"/>Ending current session…</> : "Sign in with another account"}
            </button>
            {continueOrganization && <Link className="checkout-return-link" href="/organizations">Choose another workspace</Link>}
          </div>
        </> : <>
          <div className="checkout-return-signal" aria-hidden="true"><span>S</span><i/></div>
          <div className="eyebrow">Verifying workspace access</div>
          <h1 id="workspace-access-title">{failure ? "Workspace verification needs attention" : "Opening your secure workspace"}</h1>
          <p>{failure ? "Switchyard could not complete the access check. No organization content was rendered." : "Switchyard is validating the current account before rendering organization data."}</p>
          {failure ? <>
            <p className="notice error" role="alert">{failure.message}</p>
            <div className="checkout-return-actions">
              <button className="button" type="button" onClick={() => window.location.reload()}>Try again</button>
              <Link className="button secondary" href="/organizations">Choose a workspace</Link>
            </div>
          </> : <div className="checkout-return-progress" role="status"><i className="button-spinner" aria-hidden="true"/>Checking tenant membership…</div>}
        </>}
      </section>
      <footer className="checkout-return-footer"><span>NO RESOURCE ENUMERATION</span><span>BACKEND RBAC</span><span>SESSION ISOLATION</span></footer>
    </main>;
  }

  return <div className="app-shell">
    <aside className="sidebar">
      <Link className="brand" href="/organizations"><span className="brand-mark">S</span>Switchyard</Link>
      <nav aria-label="Primary navigation">
        <span className="nav-label">Build</span>
        <Link aria-current={pathname === overviewHref ? "page" : undefined} href={overviewHref}>Overview</Link>
        <Link aria-current={pathname === projectsHref ? "page" : undefined} href={projectsHref}>Projects</Link>
        {projectHref && <Link aria-current={pathname.startsWith(`${projectHref}/flags`) || pathname === projectHref ? "page" : undefined} href={projectHref}>Feature flags</Link>}
        <span className="nav-label">Manage</span>
        <Link aria-current={pathname === auditHref ? "page" : undefined} href={auditHref}>Audit log</Link>
        <Link aria-current={pathname === teamHref ? "page" : undefined} href={teamHref}>Team members</Link>
        <Link aria-current={pathname === securityHref ? "page" : undefined} href={securityHref}>Security center</Link>
        <Link aria-current={pathname === githubHref ? "page" : undefined} href={githubHref}>GitHub</Link>
        <Link aria-current={pathname === billingHref ? "page" : undefined} href={billingHref}>Billing</Link>
        <Link aria-current={pathname === settingsHref ? "page" : undefined} href={settingsHref}>Settings</Link>
      </nav>
      <div className="sidebar-footer"><span className="system-live"><i aria-hidden="true"/>All systems local</span><Link className="switcher" href="/organizations">Switch organization</Link></div>
    </aside>

    <div className="workspace-frame">
      <header className="context-bar">
        <nav className="context-trail" aria-label="Current context">
          <Link href="/organizations"><span>Organization</span><strong>{organizationName}</strong></Link>
          {projectHref && <><span className="context-separator" aria-hidden="true">/</span><Link href={projectHref}><span>Project</span><strong>{projectName}</strong></Link></>}
          {!!environments.length && <><span className="context-separator" aria-hidden="true">/</span><label className="context-environment" id="context-environment"><span>Environment</span><select aria-label="Current environment" value={selectedEnvironmentId} onChange={event => changeEnvironment(event.target.value)}>{environments.map(environment => <option key={environment.id} value={environment.id}>{environment.name}</option>)}</select></label></>}
        </nav>
        <div className="context-actions">
          <button className="command-trigger" type="button" onClick={openPalette} aria-label="Open command palette"><span>Search or jump</span><kbd>⌘ K</kbd></button>
          <button className="icon-button" type="button" onClick={toggleTheme} aria-label="Toggle color theme" title="Toggle color theme"><span className="theme-light-icon" aria-hidden="true">☀</span><span className="theme-dark-icon" aria-hidden="true">☾</span></button>
          <AccountMenu user={currentUser} organizationId={organizationId} compact onProfileUpdated={setCurrentUser}/>
        </div>
      </header>
      <main className="workspace">{children}</main>
    </div>

    <dialog className="command-dialog" ref={dialogRef} onClose={() => setQuery("")}>
      <div className="command-header">
        <div><strong>Go anywhere</strong><span>Search Switchyard navigation</span></div>
        <button className="dialog-close" type="button" onClick={() => dialogRef.current?.close()} aria-label="Close command palette">Esc</button>
      </div>
      <label className="command-search"><span className="sr-only">Search destinations</span><input ref={searchRef} value={query} onChange={event => setQuery(event.target.value)} placeholder="Search projects, flags, team, audit…" /></label>
      <div className="command-results" aria-label="Destinations">
        {visibleDestinations.map(item => <button type="button" key={item.href} onClick={() => goTo(item.href)}><span><strong>{item.label}</strong><small>{item.description}</small></span><span aria-hidden="true">→</span></button>)}
        {!visibleDestinations.length && <p className="command-empty">No matching destinations.</p>}
      </div>
      <footer className="command-footer"><span>Type to filter</span><span><kbd>Esc</kbd> close</span></footer>
    </dialog>
  </div>;
}
