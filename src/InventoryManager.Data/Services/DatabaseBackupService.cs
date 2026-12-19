using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Data.Infrastructure;

namespace InventoryManager.Data.Services;

/// <summary>
/// Creates a consistent, self-contained SQLite backup snapshot of the active
/// inventory database at a user-selected path.
/// </summary>
public sealed class DatabaseBackupService : IDatabaseBackupService
{
    private readonly InventoryDatabaseLocator _locator;

    public DatabaseBackupService(InventoryDatabaseLocator locator)
    {
        _locator = locator;
    }

    public async Task<DatabaseBackupResult> BackupAsync(
        string destinationPath,
        IReadOnlyList<string>? knownDatabasePaths = null,
        bool overwrite = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string activeDatabasePath = _locator.DatabasePath
            ?? throw new InvalidOperationException("No inventory database is open.");

        string fullPath = Path.GetFullPath(destinationPath);

        TransferDestinationGuard.EnsureSafeBackupDestination(
            fullPath,
            activeDatabasePath,
            knownDatabasePaths);

        cancellationToken.ThrowIfCancellationRequested();

        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await DatabaseBackup.CopyToAsync(
            activeDatabasePath,
            fullPath,
            DatabaseBackupSource.OwnedDatabase,
            overwrite,
            validateDestination: () => TransferDestinationGuard.EnsureSafeBackupDestination(
                fullPath,
                activeDatabasePath,
                knownDatabasePaths),
            cancellationToken: cancellationToken);

        long length = new FileInfo(fullPath).Length;
        return new DatabaseBackupResult(fullPath, length);
    }
}
