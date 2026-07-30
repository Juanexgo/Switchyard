"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { api, CurrentUser, Organization } from "../../../../components/api";

export default function GitHubCallbackPage() {
  const router = useRouter();
  const [status, setStatus] = useState<"working" | "error">("working");
  const [message, setMessage] = useState("Verifying your GitHub identity and installation…");
  const [returnHref, setReturnHref] = useState("/organizations");
  const [returnLabel, setReturnLabel] = useState("Return to organizations");
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null);

  useEffect(() => {
    const query = new URLSearchParams(window.location.search);
    const organizationId = window.localStorage.getItem("switchyard.github.organization");
    const state = query.get("state");
    const code = query.get("code");
    const installationValue = query.get("installation_id");
    const installationId = installationValue ? Number(installationValue) : null;
    if (!organizationId || !state || !code
      || (installationId !== null && (!Number.isSafeInteger(installationId) || installationId <= 0))) {
      const preferredId = organizationId ?? window.localStorage.getItem("switchyard.lastOrganization");
      void Promise.all([
        api<Organization[]>("/api/organizations"),
        api<CurrentUser>("/api/auth/me"),
      ]).then(([organizations, user]) => {
        const preferred = organizations.find(item => item.id === preferredId) ?? organizations[0];
        setCurrentUser(user);
        if (preferred) {
          setReturnHref(`/organizations/${preferred.id}/integrations/github`);
          setReturnLabel("Return to GitHub setup");
        }
        setStatus("error");
        setMessage("This callback address was opened without a valid GitHub installation response, or its short-lived setup context expired. Start from GitHub repositories instead of opening the callback URL directly.");
      }).catch(() => {
        setReturnHref("/login");
        setReturnLabel("Sign in to Switchyard");
        setStatus("error");
        setMessage("This callback has no valid GitHub installation context. Sign in, open GitHub repositories and start the installation there.");
      });
      return;
    }
    void api(`/api/organizations/${organizationId}/integrations/github/complete`, {
      method: "POST",
      body: JSON.stringify({ state, code, installationId }),
    }).then(() => {
      window.localStorage.removeItem("switchyard.github.organization");
      router.replace(`/organizations/${organizationId}/integrations/github?connected=true`);
    }).catch((reason: Error) => {
      setReturnHref(`/organizations/${organizationId}/integrations/github`);
      setReturnLabel("Return to GitHub setup");
      setStatus("error");
      setMessage(reason.message);
    });
  }, [router]);

  return <main className="github-callback-shell">
    <section className={`github-callback-card ${status}`}>
      <div className="github-callback-animation" aria-hidden="true"><i/><i/><b>◆</b></div>
      <span className="eyebrow">GitHub App connection</span>
      <h1>{status === "working" ? "Securing the connection" : "Connection not completed"}</h1>
      <p role={status === "error" ? "alert" : "status"}>{message}</p>
      {currentUser && status === "error" && <small className="github-callback-account">Current account · {currentUser.email}</small>}
      {status === "working" ? <div className="github-callback-progress"><i/><span>Identity</span><span>Installation</span><span>Repositories</span></div> : <Link className="button" href={returnHref}>{returnLabel}</Link>}
      <small>Tokens remain server-side and are never stored in the browser.</small>
    </section>
  </main>;
}
