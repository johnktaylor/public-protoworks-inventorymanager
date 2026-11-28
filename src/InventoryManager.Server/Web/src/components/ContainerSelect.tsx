import { useId } from "react";
import type { ContainerChoiceDto } from "../api/types";
import { sortContainersByPath } from "../features/containers/containerTree";

export interface ContainerSelectProps {
  label: string;
  containers: readonly ContainerChoiceDto[];
  value: string;
  onChange: (containerId: string) => void;
  /** Ids that cannot be chosen, mapped to the reason shown after the name. */
  blocked?: ReadonlyMap<string, string>;
  /** Adds an empty first option with this label and reports "" when chosen. */
  noneLabel?: string;
  disabled?: boolean;
  required?: boolean;
  hint?: string | null;
  error?: string | null;
}

/**
 * A native select is the most reliable hierarchical picker on phones and
 * tablets: it gets the platform's own list, keyboard support, and screen reader
 * behaviour. Depth is shown with non-breaking-space indentation.
 */
export function ContainerSelect({
  label,
  containers,
  value,
  onChange,
  blocked,
  noneLabel,
  disabled = false,
  required = false,
  hint = null,
  error = null,
}: ContainerSelectProps) {
  const selectId = useId();
  const hintId = hint === null ? undefined : `${selectId}-hint`;
  const errorId = error === null ? undefined : `${selectId}-error`;
  const describedBy = [hintId, errorId].filter((id) => id !== undefined).join(" ");
  const orderedContainers = sortContainersByPath(containers);

  return (
    <div className={error === null ? "field" : "field field-invalid"}>
      <label htmlFor={selectId}>
        {label}
        {required && (
          <span className="field-required" aria-hidden="true">
            {" *"}
          </span>
        )}
      </label>
      <select
        id={selectId}
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        disabled={disabled}
        required={required}
        aria-describedby={describedBy === "" ? undefined : describedBy}
        aria-invalid={error === null ? undefined : true}
      >
        {noneLabel !== undefined && <option value="">{noneLabel}</option>}
        {orderedContainers.map((container) => {
          const reason = blocked?.get(container.id);
          return (
            <option key={container.id} value={container.id} disabled={reason !== undefined}>
              {`${"\u00A0\u00A0".repeat(Math.max(0, container.depth))}${container.name}`}
              {reason === undefined ? "" : ` (${reason})`}
            </option>
          );
        })}
      </select>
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
