import { useCallback, useEffect, useId, useRef } from "react";
import type { ReactNode } from "react";
import { createPortal } from "react-dom";
import { useFocusTrap } from "./useFocusTrap";

export interface ModalProps {
  title: string;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  /** While busy the dialog cannot be dismissed, so a save cannot be abandoned halfway. */
  busy?: boolean;
  wide?: boolean;
  /**
   * Where focus returns when the dialog closes. Defaults to the control that
   * opened it; pass this when the dialog's action removes that control.
   */
  getReturnFocus?: () => HTMLElement | null;
}

export function Modal({
  title,
  onClose,
  children,
  footer,
  busy = false,
  wide = false,
  getReturnFocus,
}: ModalProps) {
  const titleId = useId();
  const dialogRef = useRef<HTMLDivElement>(null);

  const handleClose = useCallback(() => {
    if (!busy) {
      onClose();
    }
  }, [busy, onClose]);

  useFocusTrap(dialogRef, { onEscape: handleClose, getReturnFocus });

  useEffect(() => {
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = "hidden";
    return () => {
      document.body.style.overflow = previousOverflow;
    };
  }, []);

  return createPortal(
    <div
      className="modal-overlay"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          handleClose();
        }
      }}
    >
      <div
        ref={dialogRef}
        className={wide ? "modal modal-wide" : "modal"}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-busy={busy}
        tabIndex={-1}
      >
        <div className="modal-header">
          <h2 id={titleId}>{title}</h2>
          <button
            type="button"
            className="btn btn-ghost btn-small"
            onClick={handleClose}
            disabled={busy}
            aria-label="Close dialog"
          >
            Close
          </button>
        </div>
        <div className="modal-body">{children}</div>
        {footer !== undefined && <div className="modal-footer">{footer}</div>}
      </div>
    </div>,
    document.body,
  );
}
