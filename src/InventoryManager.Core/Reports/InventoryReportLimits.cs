namespace InventoryManager.Core.Reports;

/// <summary>
/// Bounds that keep a report useful on screen and in a PDF. A report that
/// exceeds the cap is truncated and its scope says so.
/// </summary>
public static class InventoryReportLimits
{
    public const int MaxRows = 10_000;
}
