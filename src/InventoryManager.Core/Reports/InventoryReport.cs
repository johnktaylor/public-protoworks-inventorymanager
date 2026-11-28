namespace InventoryManager.Core.Reports;

/// <summary>
/// A read-only snapshot of one report. The service formats every cell and
/// computes any status text, so the desktop table and the PDF exporter render
/// the same strings.
/// </summary>
public sealed record InventoryReport(
    ReportKind Kind,
    string Title,
    string Scope,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<ReportRow> Rows,
    bool IsTruncated);
