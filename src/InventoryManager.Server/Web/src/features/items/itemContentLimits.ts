/** Mirrors `ItemContentRules` in the domain so the browser refuses before the server does. */
export const MAX_NOTE_LENGTH = 32_768;
export const MAX_LIST_ENTRIES = 200;
export const MAX_LIST_ENTRY_LENGTH = 1_000;

export interface ListEntryDraft {
  /** Stable React key; never sent to the server. */
  key: string;
  /** Server entry id, kept when an existing entry is edited or reordered. */
  id: string | null;
  text: string;
  isChecked: boolean;
}
