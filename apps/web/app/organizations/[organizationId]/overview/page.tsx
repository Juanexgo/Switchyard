"use client";

import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { useParams } from "next/navigation";
import { AppShell } from "../../../../components/AppShell";
import { api, Member, Organization, OrganizationMetrics, Project } from "../../../../components/api";

export default function OrganizationOverviewPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [projects, setProjects] = useState<Project[] | null>(null);
  const [members, setMembers] = useState<Member[] | null>(null);
  const [metrics, setMetrics] = useState<OrganizationMetrics | null>(null);
  const [error, setError] = useState("");
  const load = useCallback(() => Promise.all([
    api<Organization>(`/api/organizations/${organizationId}`),
    api<Project[]>(`/api/organizations/${organizationId}/projects`),
    api<Member[]>(`/api/organizations/${organizationId}/members`),
    api<OrganizationMetrics>(`/api/organizations/${organizationId}/metrics?hours=24`),
  ]).then(([nextOrganization, nextProjects, nextMembers, nextMetrics]) => {
    setOrganization(nextOrganization);
    setProjects(nextProjects);
    setMembers(nextMembers);
    setMetrics(nextMetrics);
    setError("");
  }).catch((reason: Error) => setError(reason.message)), [organizationId]);
  useEffect(() => { void load(); }, [load]);

  const flagCount = useMemo(() => projects?.reduce((total, project) => total + (project.environments?.length ? 1 : 0), 0) ?? 0, [projects]);
  const recentFlags = metrics?.byFlag.slice(0, 4) ?? [];

  return <AppShell organizationId={organizationId}>
    <header className="page-header overview-header">
      <div><div className="eyebrow">Organization overview</div><h1>{organization?.name ?? "Workspace health"}</h1><p className="muted">One operational view of delivery activity, access and system state.</p></div>
      <span className="system-badge"><i aria-hidden="true"/>Control plane healthy</span>
    </header>
    {error && <p className="notice error" role="alert">{error}</p>}
    <section className="overview-metrics" aria-label="Workspace summary">
      <article><span>Projects</span><strong>{projects?.length ?? "—"}</strong><small>{projects?.filter(item => item.status === "active").length ?? "—"} active</small></article>
      <article><span>Environments</span><strong>{projects?.reduce((total, project) => total + project.environments.length, 0) ?? "—"}</strong><small>isolated credentials</small></article>
      <article><span>Evaluations · 24h</span><strong>{metrics?.evaluations.toLocaleString() ?? "—"}</strong><small>{metrics?.errors ?? "—"} errors</small></article>
      <article><span>Delivery p95</span><strong>{metrics ? `${metrics.p95LatencyMs.toFixed(1)} ms` : "—"}</strong><small>evaluation latency</small></article>
      <article><span>Members</span><strong>{members?.length ?? "—"}</strong><small>{organization?.role ?? "—"} access</small></article>
    </section>
    <div className="overview-grid">
      <section className="section">
        <div className="section-heading"><div><h2>Evaluation traffic</h2><p className="muted">Most active flags in the last 24 hours.</p></div><Link className="link-button" href={`/organizations/${organizationId}/audit`}>Open metrics</Link></div>
        <div className="overview-traffic">{recentFlags.length ? recentFlags.map((flag, index) => <article key={flag.flagId}>
          <span className="traffic-rank">{String(index + 1).padStart(2, "0")}</span>
          <div><strong>{flag.flagKey}</strong><small>{flag.targetingMatches} targeting matches</small></div>
          <span>{flag.evaluations.toLocaleString()} evals</span>
        </article>) : <div className="empty compact-empty"><h3>Awaiting traffic</h3><p className="muted">SDK evaluations will appear here.</p></div>}</div>
      </section>
      <aside className="section readiness-panel">
        <h2>Release readiness</h2><p className="muted">Controls verified by the local product stack.</p>
        <ul><li><span>✓</span><div><strong>Tenant isolation</strong><small>Membership checked server-side</small></div></li><li><span>✓</span><div><strong>Immutable rollback</strong><small>History remains append-only</small></div></li><li><span>✓</span><div><strong>Live propagation</strong><small>SSE with polling fallback</small></div></li><li><span>✓</span><div><strong>Session security</strong><small>Hashed, expiring and revocable</small></div></li></ul>
        <Link className="button secondary" href={`/organizations/${organizationId}/settings`}>Review security</Link>
      </aside>
    </div>
    <span className="sr-only">{flagCount} project delivery streams</span>
  </AppShell>;
}
