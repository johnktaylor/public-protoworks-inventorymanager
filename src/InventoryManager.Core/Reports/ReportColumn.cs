namespace InventoryManager.Core.Reports;

/// <summary>
/// One report column. <paramref name="Width"/> is a relative weight, not a fixed
/// measurement, so a renderer can scale the table to its own page width.
/// </summary>
/// <param name="Header">The column caption.</param>
/// <param name="Width">Relative width weight; must be greater than zero.</param>
/// <param name="IsNumeric">True for right-aligned numeric values such as quantity.</param>
/// <param name="CanSort">
/// True when the column can be sorted in the UI; false to disable sorting for that column.
/// </param>
/// <param name="SortKind">
/// Optional explicit ordering rule for UI sorting. When omitted, sorting falls back
/// to <see cref="ReportColumnSortKind.Numeric"/> if <paramref name="IsNumeric"/> is true,
/// otherwise <see cref="ReportColumnSortKind.Text"/>.
/// </param>
public sealed record ReportColumn(
    string Header,
    double Width,
    bool IsNumeric = false,
    bool CanSort = true,
    ReportColumnSortKind? SortKind = null)
{
    /// <summary>
    /// Ordering rule to use when sorting this column.
    /// </summary>
    public ReportColumnSortKind EffectiveSortKind =>
        SortKind ?? (IsNumeric ? ReportColumnSortKind.Numeric : ReportColumnSortKind.Text);
}
