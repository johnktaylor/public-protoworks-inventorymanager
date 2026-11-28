import type { ReactNode } from "react";

export interface FieldControlProps {
  id: string;
  required: boolean;
  "aria-describedby": string | undefined;
  "aria-invalid": true | undefined;
}

export interface FormFieldProps {
  id: string;
  label: string;
  hint?: string | null;
  error?: string | null;
  required?: boolean;
  children: (props: FieldControlProps) => ReactNode;
}

/**
 * Wires a label, optional hint, and optional error message to a control. The
 * control is supplied as a render prop so it receives the generated ids and
 * ARIA attributes without every form repeating that plumbing.
 */
export function FormField({
  id,
  label,
  hint = null,
  error = null,
  required = false,
  children,
}: FormFieldProps) {
  const hintId = hint === null ? undefined : `${id}-hint`;
  const errorId = error === null ? undefined : `${id}-error`;
  const describedBy = [hintId, errorId].filter((value) => value !== undefined).join(" ");

  return (
    <div className={error === null ? "field" : "field field-invalid"}>
      <label htmlFor={id}>
        {label}
        {required && (
          <span className="field-required" aria-hidden="true">
            {" *"}
          </span>
        )}
      </label>
      {children({
        id,
        required,
        "aria-describedby": describedBy === "" ? undefined : describedBy,
        "aria-invalid": error === null ? undefined : true,
      })}
      {hint !== null && (
        <p className="field-hint" id={hintId}>
          {hint}
        </p>
      )}
      {error !== null && (
        <p className="field-error" id={errorId}>
          {error}
        </p>
      )}
    </div>
  );
}
