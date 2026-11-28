using System.Globalization;
using InventoryManager.Core.Errors;
using Microsoft.Data.Sqlite;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Copies an inventory database with SQLite's online backup API, producing a
/// consistent snapshot that includes an active write-ahead log. The destination
/// is created exclusively, so a pre-planted symlink or file is never followed.
/// </summary>
public static class DatabaseBackup
{
    public static async Task<string> CopyAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        string backupPath = CreateBackupPath(databasePath);
        await CopyToAsync(
            databasePath,
            backupPath,
            DatabaseBackupSource.OwnedDatabase,
            cancellationToken);
        return backupPath;
    }

    /// <summary>
    /// Copies <paramref name="sourcePath"/> to an exact destination. The
    /// destination's directory must exist and the destination must not exist.
    /// </summary>
    /// <param name="sourceKind">
    /// Whether the source is app-owned (a plain read-only open, which sees the
    /// current write-ahead log) or an external import source (a read-only open
    /// that must not create sidecars). See <see cref="DatabaseBackupSource"/>.
    /// </param>
    public static async Task CopyToAsync(
        string sourcePath,
        string destinationPath,
        DatabaseBackupSource sourceKind = DatabaseBackupSource.OwnedDatabase,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        if (File.Exists(destinationPath) ||
            new FileInfo(destinationPath).LinkTarget is not null)
        {
            throw new IOException("The backup destination already exists.");
        }

        string sourceConnectionString = sourceKind == DatabaseBackupSource.ExternalSource
            ? SqliteConnectionStrings.ReadOnly(sourcePath)
            : CreateOwnedReadOnlyConnectionString(sourcePath);

        string partialPath = destinationPath + ".partial";

        string destinationConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = partialPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString();

        await using SqliteConnection source = new(sourceConnectionString);

        bool created = false;

        try
        {
            // An external source with a WAL but no SHM is a crashed or incomplete
            // file. Opening it read-only would make SQLite create the missing SHM
            // in the source directory, which an import must never do. Re-check
            // immediately before the open: this handles the deterministic case,
            // though a concurrent writer can still change the sidecar set between
            // the check and the open. A zero-length journal is ignored by SQLite
            // and is not a reason to refuse the source.
            if (sourceKind == DatabaseBackupSource.ExternalSource &&
                File.Exists(sourcePath + "-wal") &&
                !File.Exists(sourcePath + "-shm"))
            {
                throw new InventoryFileException(
                    "The source database has a write-ahead log without its shared-memory file. " +
                    "Open it in the application, close it normally, and try again.");
            }

            // Inside the try so a source that cannot be opened (locked, missing,
            // corrupt) is reported as a read failure instead of surfacing a raw
            // SQLite error.
            await source.OpenAsync(cancellationToken);

            // CreateNew refuses to follow a symlink or overwrite an existing
            // file. The file is closed before SQLite opens it as a database.
            await using (FileStream placeholder = new(
                partialPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                created = true;
            }

            await using (SqliteConnection destination = new(destinationConnectionString))
            {
                await destination.OpenAsync(cancellationToken);

                // Microsoft.Data.Sqlite only exposes the synchronous backup API.
                // Keep a long backup off the UI thread; the connection pair is
                // only touched by this worker operation. The sync call cannot be
                // interrupted mid-copy, so the bound is one backup operation:
                // cancellation is honoured immediately before and after it.
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Run(() => source.BackupDatabase(destination), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(destinationPath) ||
                new FileInfo(destinationPath).LinkTarget is not null)
            {
                throw new IOException("The backup destination already exists.");
            }

            File.Move(partialPath, destinationPath, overwrite: false);
        }
        catch (SqliteException exception)
        {
            if (created)
            {
                TryDeleteBackupFiles(partialPath);
            }

            if (SqliteErrorClassifier.IndicatesNotADatabase(exception))
            {
                throw new InventoryFileException("The selected file is not an Inventory Manager database.");
            }

            throw new InventoryFileException(SqliteErrorClassifier.ReadFailureMessage);
        }
        catch
        {
            if (created)
            {
                TryDeleteBackupFiles(partialPath);
            }

            throw;
        }
    }

    /// <summary>
    /// A plain read-only connection for a database this application owns. Unlike
    /// the external-source mode it never claims the file is immutable, so SQLite
    /// sees the current write-ahead log. A read-only connection cannot roll back
    /// a hot journal: opening one fails safely, and the failure is reported as a
    /// read error rather than modifying the file.
    /// </summary>
    private static string CreateOwnedReadOnlyConnectionString(string databasePath) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();

    private static string CreateBackupPath(string databasePath)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        string backupPath = $"{databasePath}.bak-{stamp}";

        for (int suffix = 2;
             File.Exists(backupPath) || new FileInfo(backupPath).LinkTarget is not null;
             suffix++)
        {
            backupPath = $"{databasePath}.bak-{stamp}-{suffix}";
        }

        return backupPath;
    }

    private static void TryDeleteBackupFiles(string path)
    {
        foreach (string candidate in new[]
                 {
                     path,
                     path + "-wal",
                     path + "-shm",
                     path + "-journal",
                 })
        {
            try
            {
                File.Delete(candidate);
            }
            catch (IOException)
            {
                // The original failure is the useful error.
            }
            catch (UnauthorizedAccessException)
            {
                // Same.
            }
        }
    }
}
