using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>Writes the active database as a JSON Lines snapshot.</summary>
public interface IInventoryExportService
{
    /// <summary>
    /// Writes to a temporary file and moves it into place only on success, so a
    /// crash never leaves a truncated export.
    /// </summary>
    /// <param name="knownDatabasePaths">
    /// Other databases the caller knows about, such as the recent-database list.
    /// Their backups are protected even when they are not the active database.
    /// </param>
    /// <param name="includeAttachments">
    /// False (the default) leaves Attachment items out of the snapshot entirely,
    /// which keeps the file small enough for a caller that must not download
    /// attachment bytes. True writes Attachment items with their metadata and
    /// bytes; the resulting file is still a valid, importable snapshot.
    /// </param>
    /// <param name="overwrite">
    /// True (the default) replaces an existing ordinary file at the destination.
    /// False refuses to replace one, including a file that appears after the
    /// initial destination check but before the finished snapshot is moved into
    /// place. Protected application files are refused either way.
    /// </param>
    Task<ExportResult> ExportJsonLinesAsync(
        string destinationPath,
        IReadOnlyList<string>? knownDatabasePaths = null,
        bool includeAttachments = false,
        bool overwrite = true,
        CancellationToken cancellationToken = default);
}
