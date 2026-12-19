using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Creates a self-contained backup copy of the active inventory database at a
/// user-selected destination without altering or switching the open database.
/// </summary>
public interface IDatabaseBackupService
{
    /// <summary>
    /// Copies the active database (including committed WAL data) to
    /// <paramref name="destinationPath"/>.
    /// </summary>
    /// <param name="knownDatabasePaths">
    /// Other databases the caller knows about, such as the recent-database list,
    /// so they and their sidecars are protected from being overwritten.
    /// </param>
    /// <param name="overwrite">
    /// True (the default) replaces an existing non-protected, non-live backup
    /// file at the destination. False refuses to replace an existing file.
    /// </param>
    Task<DatabaseBackupResult> BackupAsync(
        string destinationPath,
        IReadOnlyList<string>? knownDatabasePaths = null,
        bool overwrite = true,
        CancellationToken cancellationToken = default);
}
