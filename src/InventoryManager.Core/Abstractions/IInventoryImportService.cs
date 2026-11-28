using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Merges an exported JSON Lines file or another Inventory Manager SQLite database
/// into the active database, re-homing the imported content under the target's
/// Unallocated container.
/// </summary>
public interface IInventoryImportService
{
    Task<ImportResult> ImportJsonLinesAsync(string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the source read-only and converts it to the same records the JSONL
    /// reader produces, so both paths share validation and writing.
    /// </summary>
    Task<ImportResult> ImportDatabaseAsync(string sourcePath, CancellationToken cancellationToken = default);
}
