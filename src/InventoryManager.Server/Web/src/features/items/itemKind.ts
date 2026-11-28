import type { ItemKind } from "../../api/types";

/**
 * Note, List, and Attachment items carry their content in a payload table and
 * have no meaningful quantity or dates.
 */
export function isContentItemKind(kind: ItemKind | null | undefined): boolean {
  return kind === "Note" || kind === "List" || kind === "Attachment";
}
