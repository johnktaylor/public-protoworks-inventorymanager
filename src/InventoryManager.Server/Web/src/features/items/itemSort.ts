import type { ItemSortField, SortDirection } from "../../api/types";

export interface SortableItemEntry {
  kind: "item" | "group";
  name: string;
  typeName: string;
  id: string;
  expiryDate?: string | null;
  maintenanceDate?: string | null;
}

function compareStrings(left: string, right: string): number {
  if (left === right) {
    return 0;
  }
  return left < right ? -1 : 1;
}

// Fold to uppercase to match .NET StringComparer.OrdinalIgnoreCase for ASCII punctuation between 'Z' and 'a'.
function compareStringsIgnoreCase(left: string, right: string): number {
  return compareStrings(left.toUpperCase(), right.toUpperCase());
}

function compareOptionalDates(
  leftDate: string | null | undefined,
  rightDate: string | null | undefined,
  direction: SortDirection,
): number {
  const leftValue = leftDate ?? null;
  const rightValue = rightDate ?? null;
  const leftHasDate = leftValue !== null && leftValue !== "";
  const rightHasDate = rightValue !== null && rightValue !== "";

  // Missing dates always sort after populated dates in both directions.
  if (leftHasDate !== rightHasDate) {
    return leftHasDate ? -1 : 1;
  }
  if (!leftHasDate || !rightHasDate || leftValue === rightValue) {
    return 0;
  }

  const cmp = compareStrings(leftValue, rightValue);
  return direction === "Descending" ? -cmp : cmp;
}

function comparePrimaryField(
  left: SortableItemEntry,
  right: SortableItemEntry,
  sortField: ItemSortField,
  sortDirection: SortDirection,
): number {
  if (sortField === "Name") {
    const nameCmp = compareStringsIgnoreCase(left.name, right.name);
    return sortDirection === "Descending" ? -nameCmp : nameCmp;
  }
  if (sortField === "ExpiryDate") {
    return compareOptionalDates(left.expiryDate, right.expiryDate, sortDirection);
  }
  return compareOptionalDates(left.maintenanceDate, right.maintenanceDate, sortDirection);
}

/**
 * Compares ungrouped items and virtual item groups using the same rules as
 * `ContainerItemSorter` on the backend: primary sort field/direction (with
 * missing dates always last), followed by deterministic ascending tie-breakers.
 */
export function compareItemEntries(
  left: SortableItemEntry,
  right: SortableItemEntry,
  sortField: ItemSortField = "Name",
  sortDirection: SortDirection = "Ascending",
): number {
  const primary = comparePrimaryField(left, right, sortField, sortDirection);
  if (primary !== 0) {
    return primary;
  }

  const nameTie = compareStringsIgnoreCase(left.name, right.name);
  if (nameTie !== 0) {
    return nameTie;
  }

  const typeTie = compareStringsIgnoreCase(left.typeName, right.typeName);
  if (typeTie !== 0) {
    return typeTie;
  }

  if (left.kind !== right.kind) {
    return left.kind === "item" ? -1 : 1;
  }

  return compareStrings(left.id, right.id);
}

export function formatItemSortFieldLabel(field: ItemSortField): string {
  switch (field) {
    case "Name":
      return "Name";
    case "ExpiryDate":
      return "Expiry date";
    case "MaintenanceDate":
      return "Maintenance date";
  }
}

export function formatSortDirectionLabel(direction: SortDirection): string {
  switch (direction) {
    case "Ascending":
      return "Ascending";
    case "Descending":
      return "Descending";
  }
}
