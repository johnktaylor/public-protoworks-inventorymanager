import { useEffect, useRef } from "react";
import type { RefObject } from "react";

const FOCUSABLE_SELECTOR = [
  "a[href]",
  "button:not([disabled])",
  "input:not([disabled])",
  "select:not([disabled])",
  "textarea:not([disabled])",
  '[tabindex]:not([tabindex="-1"])',
].join(", ");

export interface FocusTrapOptions {
  /** Called when Escape is pressed inside the dialog. */
  onEscape: () => void;
  /**
   * Where focus lands when the dialog closes. Defaults to the element that had
   * it before the dialog opened; supply this when the action removes that
   * element (a deleted or moved row).
   */
  getReturnFocus?: () => HTMLElement | null;
}

/**
 * Keeps keyboard focus inside a dialog, closes it on Escape, and restores focus
 * to the element that opened it.
 */
export function useFocusTrap(
  containerRef: RefObject<HTMLElement | null>,
  options: FocusTrapOptions,
): void {
  const optionsRef = useRef(options);

  useEffect(() => {
    optionsRef.current = options;
  });

  useEffect(() => {
    const container = containerRef.current;
    if (container === null) {
      return;
    }

    const previouslyFocused =
      document.activeElement instanceof HTMLElement ? document.activeElement : null;

    const getFocusableElements = (): HTMLElement[] =>
      Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR));

    const firstElement = getFocusableElements()[0];
    if (firstElement === undefined) {
      container.focus();
    } else {
      firstElement.focus();
    }

    const handleKeyDown = (event: KeyboardEvent): void => {
      if (event.key === "Escape") {
        event.preventDefault();
        optionsRef.current.onEscape();
        return;
      }

      if (event.key !== "Tab") {
        return;
      }

      const focusableElements = getFocusableElements();
      const first = focusableElements[0];
      const last = focusableElements[focusableElements.length - 1];
      if (first === undefined || last === undefined) {
        event.preventDefault();
        container.focus();
        return;
      }

      // Focus can sit outside the dialog: the focused control was disabled or
      // removed (a submit button during a save, or a form replaced by its
      // success view). Pull it back in instead of letting Tab reach the page
      // behind the modal.
      const activeElement = document.activeElement;
      const focusIsInside =
        activeElement instanceof HTMLElement &&
        activeElement !== container &&
        container.contains(activeElement);
      if (!focusIsInside) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
        return;
      }

      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    };

    document.addEventListener("keydown", handleKeyDown, true);
    return () => {
      document.removeEventListener("keydown", handleKeyDown, true);
      const returnTarget = optionsRef.current.getReturnFocus?.() ?? previouslyFocused;
      restoreFocus(returnTarget);
    };
  }, [containerRef]);
}

function isUsableFocusTarget(element: HTMLElement): boolean {
  return element !== document.body && element.isConnected && !element.matches(":disabled");
}

/**
 * Returns focus to the opener. When that element is gone or disabled — a row
 * removed by a delete or move — focus lands on the main landmark so it never
 * falls back to the document body.
 */
function restoreFocus(target: HTMLElement | null): void {
  if (target !== null && isUsableFocusTarget(target)) {
    target.focus();
    return;
  }

  const mainLandmark = document.querySelector<HTMLElement>("main");
  mainLandmark?.focus();
}
