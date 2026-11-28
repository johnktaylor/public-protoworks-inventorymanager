const dateTimeFormatter = new Intl.DateTimeFormat(undefined, {
  dateStyle: "medium",
  timeStyle: "short",
});

const quantityFormatter = new Intl.NumberFormat(undefined, {
  maximumFractionDigits: 3,
});

const byteUnits = ["B", "KiB", "MiB", "GiB", "TiB"] as const;

/** Formats a UTC ISO timestamp in the user's locale and time zone. */
export function formatDateTime(isoTimestamp: string): string {
  const date = new Date(isoTimestamp);
  if (Number.isNaN(date.getTime())) {
    return isoTimestamp;
  }
  return dateTimeFormatter.format(date);
}

/** Formats an invariant quantity for display only; requests always send numbers. */
export function formatQuantity(value: number): string {
  return quantityFormatter.format(value);
}

export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) {
    return "Unknown size";
  }

  let value = bytes;
  let unitIndex = 0;
  while (value >= 1024 && unitIndex < byteUnits.length - 1) {
    value /= 1024;
    unitIndex += 1;
  }

  const unit = byteUnits[unitIndex] ?? "B";
  const digits = unitIndex === 0 ? 0 : 1;
  return `${value.toFixed(digits)} ${unit}`;
}
