using InventoryManager.Core.Reports;

namespace InventoryManager.Services;

/// <summary>
/// Writes one report snapshot as a PDF. The interface keeps the view model free
/// of Skia types and makes the export path easy to fake in tests.
/// </summary>
public interface IReportPdfExporter
{
    Task ExportAsync(
        InventoryReport report,
        string destinationPath,
        string? activeDatabasePath,
        IReadOnlyList<string> knownDatabasePaths,
        CancellationToken cancellationToken = default);
}
