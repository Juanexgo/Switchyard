"use client";

import { useEffect, useMemo, useState } from "react";
import { useParams } from "next/navigation";
import { AppShell } from "../../../../components/AppShell";
import { api, AuditEvent, OrganizationMetrics } from "../../../../components/api";

export default function AuditPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const [events, setEvents] = useState<AuditEvent[] | null>(null);
  const [metrics, setMetrics] = useState<OrganizationMetrics | null>(null);
  const [windowHours, setWindowHours] = useState("24");
  const [error, setError] = useState("");
  const [query, setQuery] = useState("");

  useEffect(() => {
    Promise.all([
      api<AuditEvent[]>(`/api/organizations/${organizationId}/audit?limit=200`),
      api<OrganizationMetrics>(`/api/organizations/${organizationId}/metrics?hours=${windowHours}`),
    ]).then(([audit, summary]) => { setEvents(audit); setMetrics(summary); setError(""); }).catch((reason: Error) => setError(reason.message));
  }, [organizationId, windowHours]);
  const visibleEvents = useMemo(() => (events ?? []).filter(event => `${event.action} ${event.actor} ${event.resourceType} ${event.reason ?? ""}`.toLowerCase().includes(query.toLowerCase())), [events, query]);
  const maxEvaluations = Math.max(1, ...(metrics?.byFlag.map(flag => flag.evaluations) ?? [1]));
  const successRate = metrics && metrics.evaluations > 0 ? ((metrics.evaluations - metrics.errors) / metrics.evaluations) * 100 : 100;

  return <AppShell organizationId={organizationId}>
    <header className="page-header metrics-header">
      <div><div className="eyebrow">Governance & reliability</div><h1>Audit log & metrics</h1><p className="muted">Real evaluation traffic, delivery health, and immutable configuration history.</p></div>
      <label>Window<select aria-label="Metrics window" value={windowHours} onChange={(event) => setWindowHours(event.target.value)}><option value="1">Last hour</option><option value="24">Last 24 hours</option><option value="168">Last 7 days</option></select></label>
    </header>
    {error && <p className="notice error">{error}</p>}
    {metrics === null ? <div className="skeleton">Loading operational metrics…</div> : <>
      <section className="metric-grid" aria-label="Operational summary">
        <article><span>Evaluations</span><strong>{metrics.evaluations.toLocaleString()}</strong><small>{metrics.windowHours} hour window</small></article>
        <article><span>P95 latency</span><strong>{metrics.p95LatencyMs.toFixed(2)} ms</strong><small>P50 {metrics.p50LatencyMs.toFixed(2)} ms</small></article>
        <article><span>Success rate</span><strong>{successRate.toFixed(2)}%</strong><small>{metrics.errors} evaluation errors</small></article>
        <article><span>Configuration changes</span><strong>{metrics.configurationChanges}</strong><small>Flags and rollouts</small></article>
        <article><span>Active rollouts</span><strong>{metrics.activeRollouts}</strong><small>Scheduled or running</small></article>
      </section>
      <section className="traffic-visual" aria-labelledby="traffic-title">
        <div className="section-heading"><div><h2 id="traffic-title">Evaluation distribution</h2><p className="muted">Relative traffic volume by flag from persisted evaluation events.</p></div><span className="status">{metrics.errorSource === "none" ? "healthy" : "degraded"}</span></div>
        {metrics.byFlag.length ? <div className="traffic-bars">{metrics.byFlag.map(flag => <div className="traffic-bar-row" key={flag.flagId}>
          <div><code>{flag.flagKey}</code><span>{flag.evaluations.toLocaleString()}</span></div>
          <div className="traffic-track"><span style={{ width: `${Math.max(2, flag.evaluations / maxEvaluations * 100)}%` }}/></div>
          <small>{flag.targetingMatches} targeted · {flag.averageLatencyMs.toFixed(2)} ms avg.</small>
        </div>)}</div> : <div className="empty"><h3>No evaluation distribution yet</h3><p className="muted">Run the demo-store to generate real traffic.</p></div>}
      </section>
      <section className="panel-section"><div className="section-heading"><div><h2>Traffic by flag</h2><p className="muted">Persisted evaluation events, bounded to 50 flag series.</p></div></div>
        {metrics.byFlag.length ? <div className="table-wrap"><table><thead><tr><th>Flag</th><th>Evaluations</th><th>Avg. latency</th><th>Targeted</th><th>Last seen</th></tr></thead><tbody>{metrics.byFlag.map(flag => <tr key={flag.flagId}><td><code>{flag.flagKey}</code></td><td>{flag.evaluations.toLocaleString()}</td><td>{flag.averageLatencyMs.toFixed(2)} ms</td><td>{flag.targetingMatches}</td><td>{new Date(flag.lastEvaluatedAt).toLocaleString()}</td></tr>)}</tbody></table></div> : <div className="empty"><h3>No evaluations in this window</h3><p className="muted">Run the demo-store or an SDK client to populate operational data.</p></div>}
      </section>
    </>}
    <section className="panel-section"><div className="section-heading audit-toolbar"><div><h2>Immutable audit trail</h2><p className="muted">Actor, resource, reason, and timestamp for every control-plane change.</p></div><label className="filter-field"><span className="sr-only">Filter audit trail</span><input type="search" placeholder="Filter activity…" value={query} onChange={event => setQuery(event.target.value)} /></label></div>
      {events === null ? <div className="skeleton">Loading audit events…</div> : events.length ? <div className="table-wrap"><table><thead><tr><th>Event</th><th>Actor</th><th>Resource</th><th>Reason</th><th>Time</th></tr></thead><tbody>{visibleEvents.map(event => <tr key={event.id}><td><code>{event.action}</code></td><td>{event.actor}</td><td>{event.resourceType}</td><td>{event.reason || "—"}</td><td>{new Date(event.occurredAt).toLocaleString()}</td></tr>)}</tbody></table>{visibleEvents.length === 0 && <div className="empty"><h3>No matching events</h3><p className="muted">Try another actor, action, resource or reason.</p></div>}</div> : <div className="empty"><h3>No audit events</h3><p className="muted">Events appear after project and flag changes.</p></div>}
    </section>
  </AppShell>;
}
