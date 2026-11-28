using InventoryManager.Core.Reports;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Builds read-only inventory reports. A report is a snapshot: it never writes
/// to the database and never caches data between calls.
/// </summary>
public interface IInventoryReportService
{
    /// <summary>
    /// Builds the requested report over one container's subtree.
    /// </summary>
    /// <param name="kind">The report to build.</param>
    /// <param name="containerId">
    /// The subtree root, or <see langword="null"/> for the whole database. When
    /// the id no longer exists, the result is empty and its scope explains why.
    /// </param>
    /// <param name="cancellationToken">Cancels the query.</param>
    Task<InventoryReport> BuildAsync(
        ReportKind kind,
        Guid? containerId,
        CancellationToken cancellationToken = default);
}
