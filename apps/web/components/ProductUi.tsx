"use client";

import { useEffect, useRef, useState } from "react";

export type ConfirmRequest = {
  title: string;
  description: string;
  confirmLabel: string;
  tone?: "default" | "danger";
  run: () => Promise<void>;
};

export function ConfirmDialog({ request, onClose }: { request: ConfirmRequest | null; onClose: () => void }) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (request && dialog && !dialog.open) dialog.showModal();
    if (!request && dialog?.open) dialog.close();
  }, [request]);

  async function confirm() {
    if (!request) return;
    setBusy(true);
    try {
      await request.run();
      onClose();
    } finally {
      setBusy(false);
    }
  }

  return <dialog className="confirm-dialog" ref={dialogRef} onCancel={onClose} onClose={onClose}>
    {request && <div className="confirm-content">
      <div className={`confirm-icon ${request.tone === "danger" ? "danger" : ""}`} aria-hidden="true">
        {request.tone === "danger" ? "!" : "✓"}
      </div>
      <div>
        <h2>{request.title}</h2>
        <p className="muted">{request.description}</p>
      </div>
      <div className="confirm-actions">
        <button className="button secondary" type="button" disabled={busy} onClick={onClose}>Cancel</button>
        <button className={`button ${request.tone === "danger" ? "danger-button" : ""}`} type="button" disabled={busy} onClick={() => void confirm()}>
          {busy ? "Working…" : request.confirmLabel}
        </button>
      </div>
    </div>}
  </dialog>;
}

export function ProductToast({ message, onClose }: { message: string; onClose: () => void }) {
  useEffect(() => {
    if (!message) return;
    const timer = window.setTimeout(onClose, 4_000);
    return () => window.clearTimeout(timer);
  }, [message, onClose]);

  if (!message) return null;
  return <div className="product-toast" role="status">
    <span className="toast-mark" aria-hidden="true">✓</span>
    <span>{message}</span>
    <button type="button" onClick={onClose} aria-label="Dismiss notification">×</button>
  </div>;
}
