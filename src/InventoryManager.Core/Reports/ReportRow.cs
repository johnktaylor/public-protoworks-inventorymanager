namespace InventoryManager.Core.Reports;

/// <summary>
/// One already-formatted report row. <paramref name="Cells"/> align with the
/// report's columns; renderers perform no domain formatting of their own.
/// </summary>
public sealed record ReportRow(
    IReadOnlyList<string> Cells,
    ReportRowEmphasis Emphasis = ReportRowEmphasis.None);
