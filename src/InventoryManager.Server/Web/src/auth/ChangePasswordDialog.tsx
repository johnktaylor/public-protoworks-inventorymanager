import { useEffect, useId, useRef, useState } from "react";
import type { FormEvent } from "react";
import { toApiError } from "../api/client";
import { ErrorNotice } from "../components/ErrorNotice";
import { FormField } from "../components/FormField";
import { Modal } from "../components/Modal";
import { useAuth } from "./useAuth";

export function ChangePasswordDialog({ onClose }: { onClose: () => void }) {
  const { changePassword } = useAuth();
  const currentId = useId();
  const newId = useId();
  const confirmId = useId();
  const closeButtonRef = useRef<HTMLButtonElement>(null);

  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [formErrors, setFormErrors] = useState<Record<string, string>>({});
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);
  const [isDone, setIsDone] = useState(false);

  useEffect(() => {
    if (isDone) {
      closeButtonRef.current?.focus();
    }
  }, [isDone]);

  async function submit(): Promise<void> {
    const nextErrors: Record<string, string> = {};
    if (currentPassword === "") {
      nextErrors.current = "Enter your current password.";
    }
    if (newPassword === "") {
      nextErrors.next = "Enter a new password.";
    }
    if (confirmPassword === "") {
      nextErrors.confirm = "Repeat the new password.";
    } else if (newPassword !== confirmPassword) {
      nextErrors.confirm = "The new passwords do not match.";
    }

    setFormErrors(nextErrors);
    if (Object.keys(nextErrors).length > 0) {
      return;
    }

    setSubmitError(null);
    setIsSaving(true);
    try {
      await changePassword(currentPassword, newPassword);
      setIsDone(true);
      setCurrentPassword("");
      setNewPassword("");
      setConfirmPassword("");
    } catch (error) {
      setSubmitError(toApiError(error).message);
    } finally {
      setIsSaving(false);
    }
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  if (isDone) {
    return (
      <Modal
        title="Change password"
        onClose={onClose}
        footer={
          // The submit button that had focus is gone with the form, so the
          // success view takes focus explicitly instead of dropping it to body.
          <button ref={closeButtonRef} type="button" className="btn btn-primary" onClick={onClose}>
            Close
          </button>
        }
      >
        <p role="status">Your password has been changed.</p>
      </Modal>
    );
  }

  return (
    <Modal title="Change password" onClose={onClose} busy={isSaving}>
      <form className="form" onSubmit={handleSubmit} noValidate>
        <FormField
          id={currentId}
          label="Current password"
          required
          error={formErrors.current ?? null}
        >
          {(controlProps) => (
            <input
              {...controlProps}
              type="password"
              value={currentPassword}
              autoComplete="current-password"
              disabled={isSaving}
              onChange={(event) => {
                setCurrentPassword(event.target.value);
              }}
            />
          )}
        </FormField>

        <FormField id={newId} label="New password" required error={formErrors.next ?? null}>
          {(controlProps) => (
            <input
              {...controlProps}
              type="password"
              value={newPassword}
              autoComplete="new-password"
              disabled={isSaving}
              onChange={(event) => {
                setNewPassword(event.target.value);
              }}
            />
          )}
        </FormField>

        <FormField
          id={confirmId}
          label="Confirm new password"
          required
          error={formErrors.confirm ?? null}
        >
          {(controlProps) => (
            <input
              {...controlProps}
              type="password"
              value={confirmPassword}
              autoComplete="new-password"
              disabled={isSaving}
              onChange={(event) => {
                setConfirmPassword(event.target.value);
              }}
            />
          )}
        </FormField>

        {submitError !== null && <ErrorNotice message={submitError} />}

        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose} disabled={isSaving}>
            Cancel
          </button>
          <button type="submit" className="btn btn-primary" disabled={isSaving}>
            {isSaving ? "Saving…" : "Change password"}
          </button>
        </div>
      </form>
    </Modal>
  );
}
