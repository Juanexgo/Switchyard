"use client";

import Link from "next/link";
import { FormEvent, useEffect, useRef, useState } from "react";
import { api, CurrentUser } from "./api";

type AccountMenuProps = {
  user: CurrentUser | null;
  organizationId?: string | undefined;
  compact?: boolean;
  onProfileUpdated?: ((user: CurrentUser) => void) | undefined;
};

function initials(name: string) {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map(part => part[0])
    .join("")
    .toUpperCase() || "SY";
}

export function AccountMenu({ user, organizationId, compact = false, onProfileUpdated }: AccountMenuProps) {
  const [open, setOpen] = useState(false);
  const [displayName, setDisplayName] = useState("");
  const [profileBusy, setProfileBusy] = useState(false);
  const [profileError, setProfileError] = useState("");
  const [profileSuccess, setProfileSuccess] = useState("");
  const containerRef = useRef<HTMLDivElement>(null);
  const menuRef = useRef<HTMLDivElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const profileDialogRef = useRef<HTMLDialogElement>(null);
  const displayNameRef = useRef<HTMLInputElement>(null);
  const accountName = user?.displayName ?? "Loading account…";
  const billingHref = organizationId
    ? `/organizations/${organizationId}/billing`
    : "/organizations?subscribe=pro";
  const settingsHref = organizationId
    ? `/organizations/${organizationId}/settings`
    : "/organizations";

  useEffect(() => {
    if (!open) return;

    function closeOnOutsidePointer(event: PointerEvent) {
      if (!containerRef.current?.contains(event.target as Node)) setOpen(false);
    }

    function handleKeyboard(event: KeyboardEvent) {
      if (event.key === "Escape") {
        setOpen(false);
        triggerRef.current?.focus();
      }
    }

    document.addEventListener("pointerdown", closeOnOutsidePointer);
    document.addEventListener("keydown", handleKeyboard);
    window.requestAnimationFrame(() => menuRef.current?.querySelector<HTMLElement>('[role="menuitem"]')?.focus());
    return () => {
      document.removeEventListener("pointerdown", closeOnOutsidePointer);
      document.removeEventListener("keydown", handleKeyboard);
    };
  }, [open]);

  async function signOut() {
    setOpen(false);
    await api("/api/auth/logout", { method: "POST", body: "{}" }).catch(() => undefined);
    window.location.assign("/login");
  }

  function openProfileEditor() {
    if (!user) return;
    setOpen(false);
    setDisplayName(user.displayName);
    setProfileError("");
    setProfileSuccess("");
    profileDialogRef.current?.showModal();
    window.requestAnimationFrame(() => displayNameRef.current?.focus());
  }

  async function saveProfile(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setProfileBusy(true);
    setProfileError("");
    setProfileSuccess("");
    try {
      const updated = await api<CurrentUser>("/api/auth/me", {
        method: "PATCH",
        body: JSON.stringify({ displayName }),
      });
      onProfileUpdated?.(updated);
      setDisplayName(updated.displayName);
      setProfileSuccess("Profile updated across your Switchyard workspace.");
    } catch (reason) {
      setProfileError(reason instanceof Error ? reason.message : "Profile could not be updated.");
    } finally {
      setProfileBusy(false);
    }
  }

  return <div className={`account-menu ${compact ? "compact" : ""}`} ref={containerRef}>
    <button
      className="account-menu-trigger"
      type="button"
      ref={triggerRef}
      aria-haspopup="menu"
      aria-expanded={open}
      aria-controls="account-command-menu"
      aria-label={`Open account menu for ${accountName}`}
      onClick={() => setOpen(current => !current)}
    >
      <span className="account-avatar" aria-hidden="true">{user ? initials(user.displayName) : "…"}</span>
      <span className="account-trigger-copy">
        <strong>{accountName}</strong>
        <small>{user?.email ?? "Secure workspace"}</small>
      </span>
      <span className="account-chevron" aria-hidden="true">⌄</span>
    </button>

    {open && <div className="account-popover" id="account-command-menu" role="menu" aria-label="Account options" ref={menuRef}>
      <header>
        <span className="account-avatar large" aria-hidden="true">{user ? initials(user.displayName) : "…"}</span>
        <span><strong>{accountName}</strong><small>{user?.email}</small></span>
        <i aria-hidden="true"/>
      </header>
      <div className="account-menu-label">Account</div>
      <button role="menuitem" type="button" onClick={openProfileEditor} disabled={!user}>
        <span className="account-menu-icon" aria-hidden="true">✦</span>
        <span><strong>Edit profile</strong><small>Name and personal identity</small></span>
        <b aria-hidden="true">→</b>
      </button>
      <Link role="menuitem" href={settingsHref} onClick={() => setOpen(false)}>
        <span className="account-menu-icon" aria-hidden="true">⌁</span>
        <span><strong>Account security</strong><small>Password and active sessions</small></span>
        <b aria-hidden="true">→</b>
      </Link>
      <div className="account-menu-label">Workspace</div>
      <Link role="menuitem" href={billingHref} onClick={() => setOpen(false)}>
        <span className="account-menu-icon" aria-hidden="true">◇</span>
        <span><strong>Plans & subscription</strong><small>Compare plans or manage billing</small></span>
        <b aria-hidden="true">→</b>
      </Link>
      <Link role="menuitem" href="/organizations" onClick={() => setOpen(false)}>
        <span className="account-menu-icon" aria-hidden="true">↔</span>
        <span><strong>Switch workspace</strong><small>Choose another organization</small></span>
        <b aria-hidden="true">→</b>
      </Link>
      <div className="account-menu-divider"/>
      <button role="menuitem" type="button" className="account-signout" onClick={() => void signOut()}>
        <span className="account-menu-icon" aria-hidden="true">↗</span>
        <span><strong>Sign out</strong><small>End this secure session</small></span>
      </button>
      <footer><i aria-hidden="true"/>Session protected · tenant isolated</footer>
    </div>}

    <dialog className="profile-editor-dialog" ref={profileDialogRef} aria-labelledby="profile-editor-title" onClose={() => { setProfileError(""); setProfileSuccess(""); }}>
      <form onSubmit={saveProfile}>
        <header>
          <div><span className="profile-editor-kicker">Personal identity</span><h2 id="profile-editor-title">Edit profile</h2><p>Update how your name appears in memberships, audit activity and collaborative surfaces.</p></div>
          <button type="button" onClick={() => profileDialogRef.current?.close()} aria-label="Close profile editor">×</button>
        </header>
        <div className="profile-editor-preview">
          <span className="account-avatar large" aria-hidden="true">{initials(displayName)}</span>
          <div><strong>{displayName.trim() || "Your display name"}</strong><small>{user?.email}</small></div>
          <i aria-hidden="true">LIVE PREVIEW</i>
        </div>
        <label>Display name<input ref={displayNameRef} name="displayName" autoComplete="name" value={displayName} onChange={event => setDisplayName(event.target.value)} minLength={2} maxLength={120} required/></label>
        <label>Email address<input value={user?.email ?? ""} disabled readOnly/></label>
        <p className="profile-email-boundary"><span aria-hidden="true">i</span>Email is your verified sign-in identity. Changing it requires a separate reverification flow.</p>
        {profileError && <p className="notice error" role="alert">{profileError}</p>}
        {profileSuccess && <p className="notice success-notice" role="status">{profileSuccess}</p>}
        <footer>
          <button className="button secondary" type="button" onClick={() => profileDialogRef.current?.close()}>Cancel</button>
          <button className="button" disabled={profileBusy || displayName.trim().length < 2}>{profileBusy ? <><i className="button-spinner" aria-hidden="true"/>Saving profile…</> : "Save profile"}</button>
        </footer>
      </form>
    </dialog>
  </div>;
}
