"use client";

import { FormEvent, useCallback, useEffect, useMemo, useState } from "react";
import { useParams, useSearchParams } from "next/navigation";
import { AiStatus, AiTargetingSuggestion, api, FlagDetail, FlagVersion, Rollout, TargetingRule } from "../../../../../../../components/api";
import { AppShell } from "../../../../../../../components/AppShell";
import { ConfirmDialog, ConfirmRequest, ProductToast } from "../../../../../../../components/ProductUi";
import { RuleBuilder } from "../../../../../../../components/RuleBuilder";

function serialize(value: unknown) { return typeof value === "string" ? value : JSON.stringify(value); }
function DiffView({ diff }: { diff: unknown }) {
  if (!diff || typeof diff !== "object") return <pre>{JSON.stringify(diff, null, 2)}</pre>;
  const record = diff as Record<string, unknown>;
  if ("before" in record || "after" in record) return <div className="diff-columns">
    <div><span>Before</span><pre>{JSON.stringify(record.before ?? null, null, 2)}</pre></div>
    <div><span>After</span><pre>{JSON.stringify(record.after ?? null, null, 2)}</pre></div>
  </div>;
  return <pre>{JSON.stringify(diff, null, 2)}</pre>;
}
function parseValue(type: string, raw: string): unknown {
  if (type === "boolean") { if (raw !== "true" && raw !== "false") throw new Error("Boolean values must be true or false."); return raw === "true"; }
  if (type === "number") { const value = Number(raw); if (!Number.isFinite(value)) throw new Error("Enter a valid number."); return value; }
  if (type === "json") return JSON.parse(raw) as unknown;
  return raw;
}
function parseRules(type: string, raw: string): TargetingRule[] {
  const rules = JSON.parse(raw) as TargetingRule[];
  return rules.map(rule => {
    const percentage = rule.percentage === null || rule.percentage === undefined ? null : Number(rule.percentage);
    return { ...rule, value: parseValue(type, String(rule.value)), ...(percentage === null ? {} : { percentage }) };
  });
}

export default function FlagDetailPage() {
  const { organizationId, projectId, flagId } = useParams<{ organizationId: string; projectId: string; flagId: string }>();
  const searchParams = useSearchParams();
  const aiOnboarding = searchParams.get("onboarding") === "ai";
  const [flag, setFlag] = useState<FlagDetail | null>(null); const [selectedId, setSelectedId] = useState(""); const [versions, setVersions] = useState<FlagVersion[]>([]); const [rollouts, setRollouts] = useState<Rollout[]>([]); const [error, setError] = useState("");
  const [success, setSuccess] = useState(""); const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [aiStatus, setAiStatus] = useState<AiStatus | null>(null);
  const [aiInstruction, setAiInstruction] = useState("");
  const [aiSuggestion, setAiSuggestion] = useState<AiTargetingSuggestion | null>(null);
  const [aiBusy, setAiBusy] = useState(false);
  const [suggestionRevision, setSuggestionRevision] = useState(0);
  const selected = useMemo(() => flag?.environments.find(x => x.environmentId === selectedId), [flag, selectedId]);
  const loadVersions = useCallback(async (environmentId: string) => { const [nextVersions, nextRollouts] = await Promise.all([api<FlagVersion[]>(`/api/flags/${flagId}/versions?environmentId=${environmentId}`), api<Rollout[]>(`/api/flags/${flagId}/environments/${environmentId}/rollouts`)]); setVersions(nextVersions); setRollouts(nextRollouts); }, [flagId]);
  const load = useCallback(() => api<FlagDetail>(`/api/flags/${flagId}`).then(async next => { setFlag(next); const environmentId = selectedId || next.environments[0]?.environmentId; if (environmentId) { setSelectedId(environmentId); await loadVersions(environmentId); } }).catch((reason: Error) => setError(reason.message)), [flagId, loadVersions, selectedId]);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { if (!selectedId) return; const timer = window.setInterval(() => void load(), 2_000); return () => window.clearInterval(timer); }, [load, selectedId]);
  useEffect(() => {
    api<AiStatus>(`/api/organizations/${organizationId}/ai/status`).then(setAiStatus).catch(() => setAiStatus(null));
  }, [organizationId]);

  async function changeEnvironment(environmentId: string) {
    setSelectedId(environmentId);
    setAiSuggestion(null);
    setSuggestionRevision(0);
    await loadVersions(environmentId);
  }
  async function suggestTargeting() {
    if (!selected || !flag) return;
    setAiBusy(true); setError(""); setAiSuggestion(null);
    try {
      const suggestion = await api<AiTargetingSuggestion>(`/api/organizations/${organizationId}/ai/targeting-suggestions`, {
        method: "POST",
        body: JSON.stringify({ flagId: flag.id, environmentId: selected.environmentId, instruction: aiInstruction }),
      });
      setAiSuggestion(suggestion);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "The AI targeting proposal could not be created.");
    } finally {
      setAiBusy(false);
    }
  }
  async function update(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); if (!flag || !selected) return; const data = new FormData(event.currentTarget); setError("");
    try { await api(`/api/flags/${flagId}/environments/${selected.environmentId}`, { method: "PATCH", body: JSON.stringify({ enabled: data.get("enabled") === "on", value: parseValue(flag.type, String(data.get("value"))), rules: parseRules(flag.type, String(data.get("rules"))), reason: data.get("reason"), expectedVersion: selected.version }) }); setSuccess(`${selected.name} configuration published as version ${selected.version + 1}.`); await load(); }
    catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to save configuration."); }
  }
  function restore(version: FlagVersion) {
    setConfirm({ title: `Restore version ${version.version}?`, description: `Switchyard will create a new immutable version from version ${version.version}. Existing history will remain unchanged.`, confirmLabel: "Create restored version", run: async () => {
      try { await api(`/api/flags/${flagId}/versions/${version.id}/restore`, { method: "POST", body: JSON.stringify({ reason: `Rollback to version ${version.version}` }) }); setSuccess(`Version ${version.version} restored as a new version.`); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to restore version."); }
    } });
  }
  function archiveFlag() {
    setConfirm({ title: `Archive ${flag?.name ?? "this flag"}?`, description: "SDK evaluations will stop serving this flag. Its complete version history and audit trail will remain available.", confirmLabel: "Archive flag", tone: "danger", run: async () => {
      try { await api(`/api/flags/${flagId}`, { method: "PATCH", body: JSON.stringify({ status: "archived", reason: "Archived from dashboard" }) }); setSuccess("Feature flag archived."); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to archive flag."); }
    } });
  }
  async function restoreFlag() {
    setError("");
    try {
      await api(`/api/flags/${flagId}`, { method: "PATCH", body: JSON.stringify({ status: "active", reason: "Restored from dashboard" }) });
      setSuccess("Feature flag restored to active management.");
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to restore flag.");
    }
  }
  async function createRollout(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); if (!flag || !selected) return; const data = new FormData(event.currentTarget); const mode = String(data.get("mode")); setError("");
    try {
      await api(`/api/flags/${flagId}/environments/${selected.environmentId}/rollouts`, { method: "POST", body: JSON.stringify({ mode, enabled: data.get("targetEnabled") === "on", value: parseValue(flag.type, String(data.get("targetValue"))), expectedVersion: selected.version, startAt: data.get("startAt") ? new Date(String(data.get("startAt"))).toISOString() : null, targetPercentage: mode === "percentage" || mode === "gradual" ? Number(data.get("targetPercentage")) : null, stepPercentage: mode === "gradual" ? Number(data.get("stepPercentage")) : null, stepIntervalSeconds: mode === "gradual" ? Number(data.get("stepIntervalSeconds")) : null, reason: data.get("rolloutReason") }) });
      event.currentTarget.reset(); await loadVersions(selected.environmentId);
    } catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to schedule rollout."); }
  }
  function cancelRollout(rollout: Rollout) {
    setConfirm({ title: "Cancel active rollout?", description: "Future rollout steps will stop. Versions already applied remain in the immutable history.", confirmLabel: "Cancel rollout", tone: "danger", run: async () => {
      try { await api(`/api/rollouts/${rollout.id}/cancel`, { method: "POST", body: JSON.stringify({ expectedRevision: rollout.revision, reason: "Cancelled from dashboard" }) }); setSuccess("Rollout cancelled."); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to cancel rollout."); }
    } });
  }
  function rollbackRollout(rollout: Rollout) {
    setConfirm({ title: `Rollback to version ${rollout.startingVersion}?`, description: "Switchyard will immediately publish the starting configuration as a new immutable version.", confirmLabel: "Rollback now", tone: "danger", run: async () => {
      try { await api(`/api/rollouts/${rollout.id}/rollback`, { method: "POST", body: JSON.stringify({ expectedRevision: rollout.revision, reason: "Rollout rollback from dashboard" }) }); setSuccess(`Rolled back to version ${rollout.startingVersion}.`); await load(); }
      catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to rollback rollout."); }
    } });
  }

  return <AppShell organizationId={organizationId} projectId={projectId} accessPath={`/api/flags/${flagId}`}><header className="page-header"><div><div className="eyebrow">Feature flag / {flag?.type}</div><h1>{flag?.name ?? "Loading flag…"}</h1><p><code>{flag?.key}</code> <span className="status">{flag?.status}</span></p><p className="muted">{flag?.description}</p></div>{flag && (flag.status !== "archived" ? <button className="secondary button" onClick={() => void archiveFlag()}>Archive flag</button> : <button className="button" onClick={() => void restoreFlag()}>Restore flag</button>)}</header>
    {error && <p className="notice error" role="alert">{error}</p>}
    {aiOnboarding && flag && <aside className="ai-onboarding-notice complete" aria-label="AI targeting onboarding">
      <span aria-hidden="true">03</span><div><strong>Your flag is ready. Switchyard AI is directly below.</strong><small>Describe the audience, generate a proposal, inspect every condition and load it into the editor. Nothing publishes until you explicitly publish a version.</small></div><b>3 of 3</b>
    </aside>}
    {flag && <><div className="tabs" role="tablist" aria-label="Environment">{flag.environments.map(environment => <button role="tab" aria-selected={selectedId === environment.environmentId} className={selectedId === environment.environmentId ? "active" : ""} onClick={() => void changeEnvironment(environment.environmentId)} key={environment.environmentId}>{environment.name}<small>v{environment.version}</small></button>)}</div>
      {selected && <section className="section split"><div><h2>{selected.name} configuration</h2><p className="muted">Build targeting logic visually. Every publish creates a new immutable version with its actor and reason.</p>
        <aside className="ai-copilot" id="ai-copilot" aria-labelledby="ai-copilot-title">
          <header><span className="ai-orbit" aria-hidden="true"><i/><i/><b>✦</b></span><div><small>SWITCHYARD AI</small><h3 id="ai-copilot-title">Describe the audience. Review the rules.</h3></div><span className={`ai-status ${aiStatus?.configured ? "ready" : ""}`}>{aiStatus?.configured ? `${aiStatus.provider.toUpperCase()} · ${aiStatus.model}` : "Provider setup required"}</span></header>
          <p>Example: “Enable for Pro customers in Mexico on app version 3.2 or newer, then expose 20% deterministically.” Do not include personal data or secrets.</p>
          <div className="ai-composer"><textarea aria-label="Targeting intent for AI copilot" value={aiInstruction} onChange={event => setAiInstruction(event.target.value)} maxLength={1000} rows={3} placeholder="Describe who should receive this flag and why…"/><button type="button" onClick={() => void suggestTargeting()} disabled={aiBusy || !aiStatus?.configured || aiInstruction.trim().length === 0}>{aiBusy ? <><i className="button-spinner" aria-hidden="true"/>Designing rules…</> : <>Generate proposal <span aria-hidden="true">↑</span></>}</button></div>
          {!aiStatus?.configured && <small className="ai-boundary">Configure <code>AI_PROVIDER</code> on the API service. Ollama runs locally without a provider key; cloud credentials never enter the browser.</small>}
          {aiSuggestion && <div className="ai-proposal" role="status"><div><small>PROPOSAL · {aiSuggestion.provider.toUpperCase()} · {aiSuggestion.model}</small><strong>{aiSuggestion.summary}</strong><span>{aiSuggestion.rules.length} rule{aiSuggestion.rules.length === 1 ? "" : "s"} · not published</span></div><button type="button" onClick={() => { setSuggestionRevision(value => value + 1); setSuccess("AI proposal loaded into the editor. Review every condition before publishing."); }}>Use proposal in editor</button><p>{aiSuggestion.notice}</p></div>}
        </aside>
        <form className="stack" onSubmit={update} key={`${selected.environmentId}-${selected.version}`}><div className="configuration-basics"><label className="toggle"><input type="checkbox" name="enabled" defaultChecked={selected.enabled}/>Flag enabled</label><label>Default value<input name="value" defaultValue={serialize(selected.value)} required/></label></div><RuleBuilder key={`rules-${selected.environmentId}-${selected.version}-${suggestionRevision}`} initialRules={selected.rules ?? []} {...(aiSuggestion && suggestionRevision > 0 ? { suggestedRules: aiSuggestion.rules } : {})}/><label>Change reason<input name="reason" placeholder="Why is this changing?" maxLength={500}/></label><button className="button">Publish version {selected.version + 1}</button></form></div><aside className="configuration-summary"><span className="muted">Current result</span><strong>{selected.enabled ? "Enabled" : "Disabled"}</strong><code>{serialize(selected.value)}</code><span>{selected.rules?.length ?? 0} targeting rules</span><span className="muted">Version {selected.version}</span><hr/><small className="muted">Last published</small><span>{new Date(selected.updatedAt).toLocaleString()}</span></aside></section>}
      {selected && <section className="section"><div className="section-heading"><div><h2>Rollouts</h2><p className="muted">Durable schedules continue across API and worker restarts. Times are stored in UTC.</p></div><span className="status">{rollouts.filter(item => item.status === "scheduled" || item.status === "running").length ? "active" : "idle"}</span></div><form className="form-grid rollout-form" onSubmit={createRollout}><label>Mode<select name="mode" defaultValue="immediate"><option value="immediate">Immediate</option><option value="percentage">Percentage</option><option value="scheduled">Scheduled</option><option value="gradual">Gradual</option></select></label><label className="toggle"><input type="checkbox" name="targetEnabled" defaultChecked/>Flag enabled after full rollout</label><label>Target value<input name="targetValue" defaultValue={serialize(selected.value)} required/></label><label>Start time<input type="datetime-local" name="startAt"/></label><label>Target percentage<input type="number" name="targetPercentage" defaultValue="100" min="0" max="100" step="0.01"/></label><label>Step percentage<input type="number" name="stepPercentage" defaultValue="10" min="0.01" max="100" step="0.01"/></label><label>Step interval (seconds)<input type="number" name="stepIntervalSeconds" defaultValue="60" min="1" max="86400"/></label><label>Reason<input name="rolloutReason" maxLength={500} placeholder="Why is this rollout needed?"/></label><div className="full"><button className="button">Create durable rollout</button></div></form><div className="rollout-list">{rollouts.length ? rollouts.map(rollout => <article key={rollout.id}><div><strong>{rollout.mode} rollout</strong> <span className="status">{rollout.status}</span><p>{rollout.currentPercentage}% / {rollout.targetPercentage}% · revision {rollout.revision}</p><small className="muted">Start {new Date(rollout.startAtUtc).toLocaleString()}{rollout.nextStepAtUtc ? ` · Next ${new Date(rollout.nextStepAtUtc).toLocaleString()}` : ""}</small>{rollout.lastError && <p className="error">{rollout.lastError}</p>}</div><div className="actions">{(rollout.status === "scheduled" || rollout.status === "running") && <button className="link-button danger" onClick={() => void cancelRollout(rollout)}>Cancel</button>}{rollout.status !== "rolledback" && <button className="link-button" onClick={() => void rollbackRollout(rollout)}>Rollback</button>}</div></article>) : <p className="muted">No rollouts for this environment.</p>}</div></section>}
      <section className="section"><h2>Version history</h2><div className="timeline">{versions.map(version => <article key={version.id}><div className="timeline-dot"/><div className="version-copy"><strong>Version {version.version}</strong> · {version.actor}<p>{version.reason || "No reason provided"}</p><time className="muted">{new Date(version.createdAt).toLocaleString()}</time><details className="version-diff"><summary>Inspect structured change</summary><DiffView diff={version.diff}/></details></div><div className="version-value"><span className="status">{version.enabled ? "enabled" : "disabled"}</span><code>{serialize(version.value)}</code>{version.version !== selected?.version && <button className="link-button" onClick={() => restore(version)}>Restore</button>}</div></article>)}</div></section></>}
    <ConfirmDialog request={confirm} onClose={() => setConfirm(null)} />
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </AppShell>;
}
