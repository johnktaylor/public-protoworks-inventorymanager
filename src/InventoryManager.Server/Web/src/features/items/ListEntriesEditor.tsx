import { useId } from "react";
import { MAX_LIST_ENTRIES, MAX_LIST_ENTRY_LENGTH } from "./itemContentLimits";
import type { ListEntryDraft } from "./itemContentLimits";

export interface ListEntriesEditorProps {
  entries: readonly ListEntryDraft[];
  /** Validation messages keyed by entry key. */
  errors: Readonly<Record<string, string>>;
  disabled?: boolean;
  onChange: (entries: ListEntryDraft[]) => void;
  createEntry: () => ListEntryDraft;
}

export function ListEntriesEditor({
  entries,
  errors,
  disabled = false,
  onChange,
  createEntry,
}: ListEntriesEditorProps) {
  const labelId = useId();
  const atLimit = entries.length >= MAX_LIST_ENTRIES;

  function replaceEntry(key: string, next: ListEntryDraft): void {
    onChange(entries.map((entry) => (entry.key === key ? next : entry)));
  }

  function moveEntry(index: number, offset: -1 | 1): void {
    const targetIndex = index + offset;
    if (targetIndex < 0 || targetIndex >= entries.length) {
      return;
    }
    const next = [...entries];
    const [moved] = next.splice(index, 1);
    if (moved === undefined) {
      return;
    }
    next.splice(targetIndex, 0, moved);
    onChange(next);
  }

  return (
    <div className="field-group">
      <p className="field-label" id={labelId}>
        Entries
      </p>
      <p className="field-hint">
        Up to {MAX_LIST_ENTRIES} entries. The order here is the order that is saved.
      </p>

      {entries.length === 0 ? (
        <p className="muted">This list has no entries yet.</p>
      ) : (
        <ol className="entry-list" aria-labelledby={labelId}>
          {entries.map((entry, index) => {
            const error = errors[entry.key] ?? null;
            const errorId = `${labelId}-entry-${entry.key}-error`;
            const position = index + 1;

            return (
              <li key={entry.key} className="entry-row">
                <input
                  type="checkbox"
                  checked={entry.isChecked}
                  disabled={disabled}
                  aria-label={`Entry ${position} is done`}
                  onChange={(event) => {
                    replaceEntry(entry.key, { ...entry, isChecked: event.target.checked });
                  }}
                />
                <input
                  type="text"
                  className={error === null ? "entry-text" : "entry-text field-invalid"}
                  value={entry.text}
                  maxLength={MAX_LIST_ENTRY_LENGTH}
                  disabled={disabled}
                  aria-label={`Entry ${position} text`}
                  aria-invalid={error === null ? undefined : true}
                  aria-describedby={error === null ? undefined : errorId}
                  onChange={(event) => {
                    replaceEntry(entry.key, { ...entry, text: event.target.value });
                  }}
                />
                <div className="entry-actions">
                  <button
                    type="button"
                    className="btn btn-small"
                    disabled={disabled || index === 0}
                    aria-label={`Move entry ${position} up`}
                    onClick={() => {
                      moveEntry(index, -1);
                    }}
                  >
                    <span aria-hidden="true">↑</span>
                  </button>
                  <button
                    type="button"
                    className="btn btn-small"
                    disabled={disabled || index === entries.length - 1}
                    aria-label={`Move entry ${position} down`}
                    onClick={() => {
                      moveEntry(index, 1);
                    }}
                  >
                    <span aria-hidden="true">↓</span>
                  </button>
                  <button
                    type="button"
                    className="btn btn-small btn-danger"
                    disabled={disabled}
                    aria-label={`Remove entry ${position}`}
                    onClick={() => {
                      onChange(entries.filter((candidate) => candidate.key !== entry.key));
                    }}
                  >
                    Remove
                  </button>
                </div>
                {error !== null && (
                  <p className="field-error entry-error" id={errorId}>
                    {error}
                  </p>
                )}
              </li>
            );
          })}
        </ol>
      )}

      <button
        type="button"
        className="btn btn-small"
        disabled={disabled || atLimit}
        onClick={() => {
          onChange([...entries, createEntry()]);
        }}
      >
        Add entry
      </button>
      {atLimit && <p className="field-hint">A list can hold at most {MAX_LIST_ENTRIES} entries.</p>}
    </div>
  );
}
