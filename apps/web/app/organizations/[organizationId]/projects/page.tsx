"use client";

import Link from "next/link";
import { FormEvent, useCallback, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { api, Project } from "../../../../components/api";
import { AppShell } from "../../../../components/AppShell";

export default function ProjectsPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const router = useRouter();
  const [projects, setProjects] = useState<Project[] | null>(null);
  const [error, setError] = useState("");
  const load = useCallback(() => api<Project[]>(`/api/organizations/${organizationId}/projects`).then(setProjects).catch((reason: Error) => setError(reason.message)), [organizationId]);
  useEffect(() => { void load(); }, [load]);

  async function create(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setError(""); const form = event.currentTarget; const data = new FormData(form);
    try {
      const project = await api<Project>(`/api/organizations/${organizationId}/projects`, { method: "POST", body: JSON.stringify({ name: data.get("name"), key: data.get("key"), description: data.get("description") }) });
      router.push(`/organizations/${organizationId}/projects/${project.id}?onboarding=flag`);
    } catch (reason) { setError(reason instanceof Error ? reason.message : "Unable to create project."); }
  }

  return <AppShell organizationId={organizationId}><header className="page-header"><div><div className="eyebrow">Feature management</div><h1>Projects</h1><p className="muted">Projects isolate flags and environment credentials.</p></div></header>
    {error && <p className="notice error" role="alert">{error}</p>}
    {projects === null ? <div className="skeleton">Loading projects…</div> : projects.length ? <div className="card-grid">{projects.map(project => <Link className="resource-card" href={`/organizations/${organizationId}/projects/${project.id}`} key={project.id}><div className="resource-heading"><h2>{project.name}</h2><span className="status">{project.status}</span></div><code>{project.key}</code><p className="muted">{project.description || "No description"}</p><span>{project.environments?.length ?? 3} environments →</span></Link>)}</div> : <section className="project-onboarding" aria-labelledby="project-onboarding-title">
      <div className="project-onboarding-orbit" aria-hidden="true"><i/><i/><b>✦</b></div>
      <div><span className="eyebrow">Your first live decision</span><h2 id="project-onboarding-title">AI starts with a real feature flag.</h2><p>Create one project, add a typed flag, then describe its audience to the local Ollama copilot. AI proposes rules; you review and publish a deterministic version.</p></div>
      <ol>
        <li><span>01</span><div><strong>Create a project</strong><small>Development, staging and production are created automatically.</small></div></li>
        <li><span>02</span><div><strong>Add a feature flag</strong><small>Boolean, text, number and JSON values remain type-safe.</small></div></li>
        <li><span>03</span><div><strong>Open Switchyard AI</strong><small>Generate a targeting proposal without giving AI publish access.</small></div></li>
      </ol>
      <a className="button" href="#create-project">Create the first project <span aria-hidden="true">↓</span></a>
    </section>}
    <section className="section" id="create-project"><div className="section-heading"><div><h2>Create project</h2><p className="muted">After creation, Switchyard takes you directly to the feature flag and AI setup step.</p></div><span className="status">3 environments included</span></div><form className="form-grid" onSubmit={create}><label>Name<input name="name" required maxLength={120}/></label><label>Project key<input name="key" required pattern="[a-z0-9-]+" maxLength={80}/></label><label className="full">Description<input name="description" maxLength={1000}/></label><button className="button">Create project and continue</button></form></section>
  </AppShell>;
}
