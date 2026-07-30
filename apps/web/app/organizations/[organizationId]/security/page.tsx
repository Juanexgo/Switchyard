"use client";

import Link from "next/link";
import { FormEvent, useEffect, useState } from "react";
import { useParams } from "next/navigation";
import { AppShell } from "../../../../components/AppShell";
import {
  api,
  AuditEvent,
  CurrentUser,
  Organization,
  SessionSummary,
} from "../../../../components/api";

type SecurityPosture = {
  organization: Organization;
  user: CurrentUser;
  sessions: SessionSummary[];
  audit: AuditEvent[];
};

type PentestPlan = {
  name: string;
  targetType: string;
  testingMode: string;
  requestedWindow: string;
  coverage: string[];
};

type SecurityAssessment = {
  id: string;
  engagementName: string;
  target: string;
  status: string;
  startedAt: string;
  durationMs: number;
  passed: number;
  warnings: number;
  checks: Array<{ id: string; title: string; status: "pass" | "warning"; evidence: string }>;
};

const pentestPackages = [
  ["01", "Web application & API", "OWASP Top 10/API Top 10, authentication, authorization, sessions, business logic and input handling."],
  ["02", "Identity & multi-tenant", "Role boundaries, horizontal/vertical privilege escalation, tenant isolation and account-recovery paths."],
  ["03", "Cloud & BYOC", "IAM, network exposure, secrets, container posture, observability and recovery configuration."],
  ["04", "Retest & evidence", "Technical findings, executive summary, remediation workshop and verification of corrected issues."],
] as const;

const pentestStages = [
  ["Scope", "Confirm assets, ownership and exclusions."],
  ["Rules", "Approve windows, techniques and stop conditions."],
  ["Execute", "Authorized specialists run controlled black-box or gray-box tests."],
  ["Report", "Prioritized evidence, impact and reproducible remediation guidance."],
  ["Retest", "Verify fixes and close or reopen findings."],
] as const;

const protections = [
  ["01", "Tenant isolation", "Membership and role checks execute in the API before organization resources are returned."],
  ["02", "Credential protection", "Passwords use adaptive hashing; session and environment-key secrets are never stored in plaintext."],
  ["03", "Abuse resistance", "Persistent lockout, IP rate limits, CSRF validation and bounded request bodies reduce common attack paths."],
  ["04", "Immutable evidence", "Actors, resources, reasons, versions and rollback operations remain available in the audit trail."],
  ["05", "Supply-chain defense", "CodeQL, dependency audits, Gitleaks, SBOM and provenance are part of the release workflow."],
  ["06", "Fail-closed production", "Weak secrets, unsafe origins and missing transport protections prevent production startup."],
] as const;

const services = [
  ["Product security baseline", "Active", "Threat model, secure defaults, production checklist and the controls implemented in this repository."],
  ["Web, API & cloud pentesting", "Design partner", "Authorized black-box or gray-box engagements with technical findings, executive reporting and retest."],
  ["Adoption and migration review", "Early access", "Guided SDK, OpenFeature, environment and rollout-policy adoption in Spanish or English."],
  ["Deployment and BYOC hardening", "Design partner", "Joint review of TLS, secrets, private networking, observability, backup and recovery boundaries."],
  ["Incident readiness workshop", "Roadmap", "Credential-rotation, recovery and communication runbooks. No managed SOC or 24/7 response is implied."],
] as const;

export default function SecurityCenterPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const [posture, setPosture] = useState<SecurityPosture | null>(null);
  const [error, setError] = useState("");
  const [pentestPlan, setPentestPlan] = useState<PentestPlan | null>(null);
  const [assessment, setAssessment] = useState<SecurityAssessment | null>(null);
  const [assessmentState, setAssessmentState] = useState<"idle" | "running" | "failed">("idle");
  const [assessmentError, setAssessmentError] = useState("");

  useEffect(() => {
    Promise.all([
      api<Organization>(`/api/organizations/${organizationId}`),
      api<CurrentUser>("/api/auth/me"),
      api<SessionSummary[]>("/api/auth/sessions"),
      api<AuditEvent[]>(`/api/organizations/${organizationId}/audit?limit=200`),
    ]).then(([organization, user, sessions, audit]) => {
      setPosture({ organization, user, sessions, audit });
      setError("");
    }).catch((reason: Error) => setError(reason.message));
  }, [organizationId]);

  const settingsHref = `/organizations/${organizationId}/settings`;
  const teamHref = `/organizations/${organizationId}/team`;
  const auditHref = `/organizations/${organizationId}/audit`;
  const projectsHref = `/organizations/${organizationId}/projects`;
  const role = posture?.organization.role
    ? posture.organization.role[0]?.toUpperCase() + posture.organization.role.slice(1)
    : "—";

  function createPentestPlan(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    setPentestPlan({
      name: String(data.get("name")),
      targetType: String(data.get("targetType")),
      testingMode: String(data.get("testingMode")),
      requestedWindow: String(data.get("requestedWindow")),
      coverage: data.getAll("coverage").map(String),
    });
    setAssessment(null);
    setAssessmentError("");
  }

  async function runAssessment() {
    if (!pentestPlan) return;
    setAssessmentState("running");
    setAssessmentError("");
    try {
      const result = await api<SecurityAssessment>(`/api/organizations/${organizationId}/security/assessments`, {
        method: "POST",
        body: JSON.stringify({
          engagementName: pentestPlan.name,
          targetId: "demo-store",
          authorizationConfirmed: true,
        }),
      });
      setAssessment(result);
      setAssessmentState("idle");
    } catch (reason) {
      setAssessmentError(reason instanceof Error ? reason.message : "The controlled assessment could not run.");
      setAssessmentState("failed");
    }
  }

  return <AppShell organizationId={organizationId}>
    <header className="page-header security-center-header">
      <div>
        <div className="eyebrow">Product security & services</div>
        <h1>Security center</h1>
        <p className="muted">One operational view of access, evidence, credentials and the security services available to this organization.</p>
      </div>
      <span className="security-score"><strong>6/6</strong><span>control layers implemented</span></span>
    </header>

    {error && <p className="notice error" role="alert">{error}</p>}

    {posture === null && !error ? <div className="skeleton">Loading organization security posture…</div> : posture && <>
      <section className="security-posture-grid" aria-label="Live organization security posture">
        <article><span>Current role</span><strong>{role}</strong><small>API-enforced organization authorization</small></article>
        <article><span>Active sessions</span><strong>{posture.sessions.length}</strong><small>for {posture.user.email}</small></article>
        <article><span>Audit evidence</span><strong>{posture.audit.length}</strong><small>most recent organization records loaded</small></article>
        <article><span>Baseline</span><strong>Active</strong><small>included with Community self-hosting</small></article>
      </section>

      <section className="security-readiness section" aria-labelledby="readiness-title">
        <div className="section-heading">
          <div><h2 id="readiness-title">Operational readiness</h2><p className="muted">Each action opens an existing control surface, not a marketing placeholder.</p></div>
          <span className="status">live controls</span>
        </div>
        <div className="readiness-links">
          <Link href={settingsHref}><span>01</span><div><strong>Sessions and passwords</strong><small>Rotate credentials and revoke browser sessions.</small></div><b aria-hidden="true">→</b></Link>
          <Link href={teamHref}><span>02</span><div><strong>Roles and membership</strong><small>Review owners, admins, developers and viewers.</small></div><b aria-hidden="true">→</b></Link>
          <Link href={auditHref}><span>03</span><div><strong>Audit and metrics</strong><small>Inspect actors, configuration changes and evaluation health.</small></div><b aria-hidden="true">→</b></Link>
          <Link href={projectsHref}><span>04</span><div><strong>Environment keys</strong><small>Open projects to rotate or revoke environment credentials.</small></div><b aria-hidden="true">→</b></Link>
        </div>
      </section>
    </>}

    <section className="pentest-service section" aria-labelledby="pentest-title">
      <div className="pentest-service-heading">
        <div>
          <div className="eyebrow">Authorized security engagement</div>
          <h2 id="pentest-title">Pentesting as a service</h2>
          <p className="muted">Plan a professional assessment for a customer-owned web application, API or cloud deployment. Testing is executed by authorized specialists after scope and rules of engagement are approved.</p>
        </div>
        <span className="status">design partner</span>
      </div>

      <div className="pentest-service-layout">
        <div>
          <div className="pentest-package-grid">{pentestPackages.map(([number, title, detail]) => <article key={number}><span>{number}</span><div><h3>{title}</h3><p className="muted">{detail}</p></div></article>)}</div>
          <ol className="pentest-stages" aria-label="Pentesting engagement stages">{pentestStages.map(([title, detail], index) => <li key={title}><span>0{index + 1}</span><div><strong>{title}</strong><small>{detail}</small></div></li>)}</ol>
        </div>

        <form className="pentest-scope-form" onSubmit={createPentestPlan}>
          <div><span className="form-index">Scope builder</span><h3>Plan an assessment</h3><p className="muted">Define the engagement first. After authorization, the built-in runner can assess only verified targets in the organization registry.</p></div>
          <label>Engagement name<input name="name" placeholder="Customer portal assessment" required /></label>
          <label>Target type<select name="targetType" defaultValue="Web application and API"><option>Web application and API</option><option>Authentication and multi-tenant</option><option>Cloud and BYOC deployment</option><option>Combined assessment</option></select></label>
          <label>Testing mode<select name="testingMode" defaultValue="Gray box"><option>Black box</option><option>Gray box</option><option>Configuration review</option></select></label>
          <label>Requested window<input name="requestedWindow" type="date" required /></label>
          <fieldset><legend>Coverage</legend>
            <label><input type="checkbox" name="coverage" value="Web application" defaultChecked />Web application</label>
            <label><input type="checkbox" name="coverage" value="API" defaultChecked />API</label>
            <label><input type="checkbox" name="coverage" value="Authentication" />Authentication</label>
            <label><input type="checkbox" name="coverage" value="Cloud configuration" />Cloud configuration</label>
          </fieldset>
          <label className="authorization-check"><input type="checkbox" required />I confirm the target will be customer-owned or covered by written authorization.</label>
          <button className="button" type="submit">Prepare assessment workspace</button>
        </form>
      </div>

      {pentestPlan && <div className="pentest-plan" role="status" aria-live="polite">
        <header><div><span>Assessment workspace</span><h3>{pentestPlan.name}</h3></div><b>{assessment ? "Evidence captured" : "Ready for verified lab"}</b></header>
        <dl>
          <div><dt>Target</dt><dd>{pentestPlan.targetType}</dd></div>
          <div><dt>Mode</dt><dd>{pentestPlan.testingMode}</dd></div>
          <div><dt>Requested window</dt><dd>{pentestPlan.requestedWindow}</dd></div>
          <div><dt>Coverage</dt><dd>{pentestPlan.coverage.length ? pentestPlan.coverage.join(", ") : "To be defined"}</dd></div>
        </dl>
        <div className="pentest-runner">
          <div><strong>Verified target: Demo Store</strong><small>Isolated local target · fixed allowlist · non-destructive HTTP baseline</small></div>
          <button className="button" type="button" onClick={runAssessment} disabled={assessmentState === "running"}>
            {assessmentState === "running" ? "Running controlled assessment…" : "Run authorized assessment"}
          </button>
        </div>
        {assessmentError && <p className="notice error" role="alert">{assessmentError}</p>}
      </div>}

      {assessment && <section className="assessment-results" aria-labelledby="assessment-results-title">
        <header>
          <div><span>Completed · {new Date(assessment.startedAt).toLocaleString()}</span><h3 id="assessment-results-title">Assessment evidence</h3></div>
          <div className="assessment-score"><strong>{assessment.passed}/{assessment.checks.length}</strong><small>checks passed · {Math.round(assessment.durationMs)} ms</small></div>
        </header>
        <div className="assessment-checks">{assessment.checks.map(check => <article key={check.id} data-status={check.status}>
          <span aria-hidden="true">{check.status === "pass" ? "✓" : "!"}</span>
          <div><strong>{check.title}</strong><small>{check.evidence}</small></div>
          <b>{check.status}</b>
        </article>)}</div>
        <p>Evidence ID <code>{assessment.id}</code> was written to the organization audit trail.</p>
      </section>}

      <p className="pentest-service-boundary"><span aria-hidden="true">!</span><strong>Execution boundary:</strong> the page runs only a non-destructive baseline against the fixed Demo Store lab target. It never attacks the Switchyard dashboard. Customer targets require verified ownership, an allowlist and approved rules of engagement before they can be registered.</p>
    </section>

    <section className="panel-section" aria-labelledby="controls-title">
      <div className="section-heading"><div><h2 id="controls-title">Implemented protection layers</h2><p className="muted">Repository-backed controls that are part of the product today.</p></div><span className="status">included</span></div>
      <div className="security-protection-grid">{protections.map(([number, title, detail]) => <article key={number}><span>{number}</span><div><strong>{title}</strong><p className="muted">{detail}</p></div></article>)}</div>
    </section>

    <section className="panel-section" aria-labelledby="services-title">
      <div className="section-heading"><div><h2 id="services-title">Cybersecurity services</h2><p className="muted">A growth path around the product, with availability shown explicitly.</p></div></div>
      <div className="security-service-list">{services.map(([title, status, detail], index) => <article key={title} className={index === 0 ? "active" : ""}><span>0{index + 1}</span><div><strong>{title}</strong><p className="muted">{detail}</p></div><b>{status}</b></article>)}</div>
      <p className="service-boundary"><span aria-hidden="true">!</span>A Switchyard security review does not replace an independent penetration test, compliance certification, managed SOC or contracted 24/7 incident response.</p>
    </section>
  </AppShell>;
}
