namespace InventoryManager.Core.Reports;

/// <summary>
/// Ordering rule applied when a report column is sorted in the UI.
/// </summary>
public enum ReportColumnSortKind
{
    /// <summary>Case-insensitive ordinal text comparison.</summary>
    Text = 0,

    /// <summary>Invariant floating-point numeric comparison.</summary>
    Numeric = 1,

    /// <summary>Relative day offset parsed from maintenance or expiry status phrases.</summary>
    Status = 2,

    /// <summary>Timestamp comparison ordered by UTC ticks.</summary>
    DateTimeOffset = 3,
}
