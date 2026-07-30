"use client";

import { FormEvent, useCallback, useEffect, useMemo, useState } from "react";
import { useParams } from "next/navigation";
import { AppShell } from "../../../../components/AppShell";
import { api, CurrentUser, Invitation, Member, Organization } from "../../../../components/api";
import { ConfirmDialog, ConfirmRequest, ProductToast } from "../../../../components/ProductUi";

const roleDescriptions: Record<string, string> = {
  owner: "Full control, billing and ownership transfers",
  admin: "Manage projects, flags and team access",
  developer: "Create and update feature configurations",
  viewer: "Read-only access to flags and activity",
};

function initials(name: string) {
  return name.split(/\s+/).slice(0, 2).map(part => part[0]).join("").toUpperCase();
}

export default function TeamPage() {
  const { organizationId } = useParams<{ organizationId: string }>();
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [members, setMembers] = useState<Member[] | null>(null);
  const [invitations, setInvitations] = useState<Invitation[] | null>(null);
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");
  const [query, setQuery] = useState("");
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  const load = useCallback(() => Promise.all([
    api<Organization>(`/api/organizations/${organizationId}`),
    api<Member[]>(`/api/organizations/${organizationId}/members`),
    api<CurrentUser>("/api/auth/me"),
  ]).then(async ([nextOrganization, nextMembers, nextUser]) => {
    setOrganization(nextOrganization);
    setMembers(nextMembers);
    setCurrentUser(nextUser);
    setInvitations(nextOrganization.role === "owner" || nextOrganization.role === "admin"
      ? await api<Invitation[]>(`/api/organizations/${organizationId}/invitations`)
      : []);
    setError("");
  }).catch((reason: Error) => setError(reason.message)), [organizationId]);

  useEffect(() => { void load(); }, [load]);

  const canManage = organization?.role === "owner" || organization?.role === "admin";
  const visibleMembers = useMemo(() => (members ?? []).filter(member =>
    `${member.displayName} ${member.email} ${member.role}`.toLowerCase().includes(query.toLowerCase())
  ), [members, query]);

  async function invite(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    setError("");
    try {
      await api(`/api/organizations/${organizationId}/invitations`, {
        method: "POST",
        body: JSON.stringify({ email: data.get("email"), role: data.get("role") }),
      });
      form.reset();
      setSuccess("Invitation created. The local delivery is available in the mail outbox.");
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to create invitation.");
    }
  }

  async function changeRole(member: Member, role: string) {
    setError("");
    try {
      await api(`/api/organizations/${organizationId}/members/${member.id}`, {
        method: "PATCH",
        body: JSON.stringify({ role }),
      });
      setSuccess(`${member.displayName}'s role is now ${role}.`);
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to update this role.");
    }
  }

  async function resendInvitation(invitation: Invitation) {
    setError("");
    try {
      await api(`/api/organizations/${organizationId}/invitations/${invitation.id}/resend`, { method: "POST", body: "{}" });
      setSuccess(`A fresh invitation was sent to ${invitation.email}.`);
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "Unable to resend this invitation.");
    }
  }

  function revokeInvitation(invitation: Invitation) {
    setConfirm({
      title: `Revoke invitation for ${invitation.email}?`,
      description: "The current token will stop working immediately. You can create a new invitation later.",
      confirmLabel: "Revoke invitation",
      tone: "danger",
      run: async () => {
        try {
          await api(`/api/organizations/${organizationId}/invitations/${invitation.id}`, { method: "DELETE" });
          setSuccess("Invitation revoked.");
          await load();
        } catch (reason) {
          setError(reason instanceof Error ? reason.message : "Unable to revoke this invitation.");
        }
      },
    });
  }

  function removeMember(member: Member) {
    setConfirm({
      title: `Remove ${member.displayName}?`,
      description: "Their organization access will end immediately. Audit history attributed to this person is preserved.",
      confirmLabel: "Remove member",
      tone: "danger",
      run: async () => {
        try {
          await api(`/api/organizations/${organizationId}/members/${member.id}`, { method: "DELETE" });
          setSuccess(`${member.displayName} was removed from the organization.`);
          await load();
        } catch (reason) {
          setError(reason instanceof Error ? reason.message : "Unable to remove this member.");
        }
      },
    });
  }

  const ownerCount = members?.filter(member => member.role === "owner").length ?? 0;
  function canManageMember(member: Member) {
    if (!canManage || member.id === currentUser?.id) return false;
    if (organization?.role === "admin" && member.role === "owner") return false;
    return !(member.role === "owner" && ownerCount <= 1);
  }

  return <AppShell organizationId={organizationId}>
    <header className="page-header">
      <div><div className="eyebrow">Organization access</div><h1>Team members</h1><p className="muted">Invite collaborators and keep every permission explicit.</p></div>
      <div className="header-stat"><strong>{members?.length ?? "—"}</strong><span>active members</span></div>
    </header>
    {error && <p className="notice error" role="alert">{error}</p>}

    <div className="commercial-grid">
      <section className="section member-section">
        <div className="section-heading member-toolbar">
          <div><h2>Workspace access</h2><p className="muted">Roles are enforced by the API on every request.</p></div>
          <label className="filter-field"><span className="sr-only">Search members</span><input type="search" placeholder="Search members…" value={query} onChange={event => setQuery(event.target.value)} /></label>
        </div>
        {members === null ? <div className="skeleton">Loading members…</div> : <div className="member-list">
          {visibleMembers.map(member => <article className="member-row" key={member.id}>
            <span className="member-avatar" aria-hidden="true">{initials(member.displayName)}</span>
            <div className="member-identity"><strong>{member.displayName}{member.id === currentUser?.id && <span className="you-label">You</span>}</strong><span>{member.email}</span></div>
            <div className="member-role-copy"><strong>{member.role}</strong><span>{roleDescriptions[member.role]}</span></div>
            {canManage ? <div className="member-actions"><label className="role-select"><span className="sr-only">Role for {member.displayName}</span><select value={member.role} aria-label={`Role for ${member.displayName}`} onChange={event => void changeRole(member, event.target.value)}>
              <option value="owner" disabled={organization?.role !== "owner"}>Owner</option>
              <option value="admin">Admin</option>
              <option value="developer">Developer</option>
              <option value="viewer">Viewer</option>
            </select></label>{canManageMember(member) && <button className="icon-action danger" type="button" aria-label={`Remove ${member.displayName}`} title="Remove member" onClick={() => removeMember(member)}>×</button>}</div> : <span className="status">{member.role}</span>}
          </article>)}
          {!visibleMembers.length && <div className="empty"><h3>No matching members</h3><p className="muted">Try a name, email address or role.</p></div>}
        </div>}
      </section>

      <aside className="section invite-panel">
        <div className="invite-art" aria-hidden="true"><span>+</span></div>
        <h2>Invite a teammate</h2>
        <p className="muted">Invitations expire after seven days. Owner access can only be granted by an existing owner after acceptance.</p>
        {canManage ? <form className="stack" onSubmit={invite}>
          <label>Email address<input type="email" name="email" placeholder="teammate@company.com" required /></label>
          <label>Starting role<select name="role" defaultValue="developer"><option value="admin">Admin</option><option value="developer">Developer</option><option value="viewer">Viewer</option></select></label>
          <button className="button">Send invitation</button>
        </form> : <p className="notice">Only owners and admins can create invitations.</p>}
        <div className="role-legend">{Object.entries(roleDescriptions).map(([role, description]) => <div key={role}><span className="status">{role}</span><small>{description}</small></div>)}</div>
      </aside>
    </div>
    {canManage && <section className="section pending-section">
      <div className="section-heading">
        <div><h2>Pending invitations</h2><p className="muted">Control every outstanding access link before it is accepted.</p></div>
        <span className="header-stat compact"><strong>{invitations?.length ?? "—"}</strong><span>awaiting response</span></span>
      </div>
      {invitations === null ? <div className="skeleton">Loading invitations…</div> : invitations.length ? <div className="pending-list">
        {invitations.map(invitation => <article key={invitation.id} className="pending-row">
          <span className={`invitation-mark ${invitation.expired ? "expired" : ""}`} aria-hidden="true">{invitation.expired ? "!" : "↗"}</span>
          <div><strong>{invitation.email}</strong><p className="muted">Invited {new Date(invitation.createdAt).toLocaleDateString()} · {invitation.role}</p></div>
          <div className="pending-expiry"><span className={`status ${invitation.expired ? "warning" : ""}`}>{invitation.expired ? "expired" : "pending"}</span><small className="muted">Expires {new Date(invitation.expiresAt).toLocaleDateString()}</small></div>
          <div className="actions"><button className="link-button" type="button" onClick={() => void resendInvitation(invitation)}>Resend</button><button className="link-button danger" type="button" onClick={() => revokeInvitation(invitation)}>Revoke</button></div>
        </article>)}
      </div> : <div className="empty compact-empty"><h3>Inbox zero</h3><p className="muted">There are no outstanding invitations.</p></div>}
    </section>}
    <ConfirmDialog request={confirm} onClose={() => setConfirm(null)} />
    <ProductToast message={success} onClose={() => setSuccess("")} />
  </AppShell>;
}
