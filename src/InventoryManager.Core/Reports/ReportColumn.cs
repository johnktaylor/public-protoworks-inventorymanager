namespace InventoryManager.Core.Reports;

/// <summary>
/// One report column. <paramref name="Width"/> is a relative weight, not a fixed
/// measurement, so a renderer can scale the table to its own page width.
/// </summary>
/// <param name="Header">The column caption.</param>
/// <param name="Width">Relative width weight; must be greater than zero.</param>
/// <param name="IsNumeric">True for right-aligned numeric values such as quantity.</param>
/// <param name="CanSort">
/// False for a derived column whose text is not the underlying value, such as a
/// status phrase; sorting it would order the words, not the rows.
/// </param>
public sealed record ReportColumn(
    string Header,
    double Width,
    bool IsNumeric = false,
    bool CanSort = true);
