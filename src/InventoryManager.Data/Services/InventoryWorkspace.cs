using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Owns which database file is active. Contexts are always short-lived and
/// factory-created, so switching databases means clearing the locator; nothing
/// from the previous database stays cached.
/// </summary>
public sealed class InventoryWorkspace : IInventoryWorkspace
{
    private const int MaxRecentDatabases = 10;

    private readonly InventoryDatabaseLocator _locator;
    private readonly IWorkspaceSettingsStore _settingsStore;
    private readonly DatabaseInitializer _initializer;
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly SemaphoreSlim _switchGate = new(1, 1);

    public InventoryWorkspace(
        InventoryDatabaseLocator locator,
        IWorkspaceSettingsStore settingsStore,
        DatabaseInitializer initializer,
        IDbContextFactory<InventoryDbContext> contextFactory)
    {
        _locator = locator;
        _settingsStore = settingsStore;
        _initializer = initializer;
        _contextFactory = contextFactory;
    }

    public string? CurrentDatabasePath => _locator.DatabasePath;

    public string GetDefaultDatabasePath() => InventoryManagerPaths.DefaultDatabasePath;

    public Task<WorkspaceSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        _settingsStore.LoadAsync(cancellationToken);

    public Task SaveThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default) =>
        _settingsStore.SaveThemeAsync(theme, cancellationToken);

    public Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default) =>
        _settingsStore.SaveZoomAsync(treeZoom, detailZoom, cancellationToken);

    public Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default) =>
        _settingsStore.SaveServerAsync(server, cancellationToken);

    public async Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return (await context.Database.GetAppliedMigrationsAsync(cancellationToken))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
    }

    public async Task OpenAsync(
        string databasePath,
        CancellationToken cancellationToken = default,
        bool remember = true,
        bool readOnly = false)
    {
        await _switchGate.WaitAsync(cancellationToken);
        try
        {
            string fullPath = Path.GetFullPath(databasePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("The selected inventory database was not found.");
            }

            await OpenCoreAsync(
                fullPath,
                isNewlyCreated: false,
                readOnly,
                defaultProfileKey: null,
                cancellationToken);

            if (remember)
            {
                await RememberAsync(fullPath, cancellationToken);
            }
        }
        finally
        {
            _switchGate.Release();
        }
    }

    public Task CreateAsync(string databasePath, CancellationToken cancellationToken = default) =>
        CreateAsync(databasePath, defaultProfileKey: null, cancellationToken);

    public async Task CreateAsync(
        string databasePath,
        string? defaultProfileKey,
        CancellationToken cancellationToken = default)
    {
        await _switchGate.WaitAsync(cancellationToken);
        try
        {
            string fullPath = Path.GetFullPath(databasePath);
            if (File.Exists(fullPath))
            {
                throw new InventoryFileException(
                    "A file already exists at the selected location. Choose another name or open it instead.");
            }

            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            try
            {
                await OpenCoreAsync(
                    fullPath,
                    isNewlyCreated: true,
                    readOnly: false,
                    defaultProfileKey,
                    cancellationToken);
            }
            catch
            {
                // A brand-new database that failed to initialize is useless;
                // remove the partial file rather than leave a broken one behind.
                TryDeleteDatabaseFiles(fullPath);
                throw;
            }

            await RememberAsync(fullPath, cancellationToken);
        }
        finally
        {
            _switchGate.Release();
        }
    }

    public async Task CloseAsync()
    {
        await _switchGate.WaitAsync();
        try
        {
            string? databasePath = _locator.DatabasePath;
            _locator.Clear();

            // A pooled connection keeps the file open after its context is
            // disposed. Clear only this database's pool so the next open, or a
            // test that opens the file directly, can take the write lock. A
            // process-wide clear would close connections owned by other
            // workspaces or tests.
            ClearPool(databasePath);
        }
        finally
        {
            _switchGate.Release();
        }
    }

    /// <summary>
    /// Clears the connection pools for one database, never the whole process. A
    /// failed migration can leave a pooled connection holding the file; clearing
    /// only that database releases the lock without disturbing other databases
    /// that happen to be open.
    /// </summary>
    /// <remarks>
    /// The pool key includes the open mode, and a session can switch modes (or
    /// inherit the previous session's pool), so every key this application uses
    /// for the path is cleared. Each clear is best-effort: cleanup must never
    /// replace the exception that triggered it.
    /// </remarks>
    private static void ClearPool(string? databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            return;
        }

        foreach (string connectionString in GetPoolKeys(databasePath))
        {
            try
            {
                using SqliteConnection connection = new(connectionString);
                SqliteConnection.ClearPool(connection);
            }
            catch (Exception)
            {
                // The original failure is the useful error. A pool that cannot be
                // cleared is released when the process exits.
            }
        }
    }

    private static IEnumerable<string> GetPoolKeys(string databasePath)
    {
        // Only writable contexts pool connections: read-only opens set
        // Pooling=false, so there is no separately keyed read-only pool to clear.
        yield return new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();
    }

    private async Task OpenCoreAsync(
        string fullPath,
        bool isNewlyCreated,
        bool readOnly,
        string? defaultProfileKey,
        CancellationToken cancellationToken)
    {
        // Release any pooled connections still holding the previous database
        // before opening the next one (or reopening the same file). Leave the
        // locator empty until initialization succeeds so no concurrent reader
        // can observe an unverified or half-migrated database.
        string? previousPath = _locator.DatabasePath;
        _locator.Clear();
        ClearPool(previousPath);

        try
        {
            await _initializer.InitializeAsync(
                fullPath,
                isNewlyCreated,
                readOnly,
                defaultProfileKey,
                cancellationToken);
        }
        catch
        {
            // Keep the locator cleared before releasing the pool so no
            // concurrent caller can open a new pooled connection to the failed
            // database. A failed migration can leave a pooled connection
            // holding the file; clear this database's pool so the caller can
            // fix the problem and retry cleanly, without disturbing other open
            // databases.
            _locator.Clear();
            ClearPool(fullPath);
            throw;
        }

        _locator.SetCurrent(fullPath, readOnly);
    }

    private async Task RememberAsync(string fullPath, CancellationToken cancellationToken)
    {
        try
        {
            WorkspaceSettings settings = await _settingsStore.LoadAsync(cancellationToken);

            List<string> recent = [fullPath];
            recent.AddRange(settings.RecentDatabases.Where(path => !PathComparison.Comparer.Equals(path, fullPath)));
            if (recent.Count > MaxRecentDatabases)
            {
                recent.RemoveRange(MaxRecentDatabases, recent.Count - MaxRecentDatabases);
            }

            await _settingsStore.SaveAsync(
                settings with
                {
                    LastDatabasePath = fullPath,
                    RecentDatabases = recent,
                },
                cancellationToken);
        }
        catch (WorkspaceSettingsException)
        {
            // The database is open. The settings file is unreadable or corrupt;
            // leave it untouched so the user can inspect or remove it.
        }
        catch (IOException)
        {
            // The database is open even if the settings location is read-only
            // or temporarily unavailable; the next successful open retries.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }

    private static void TryDeleteDatabaseFiles(string databasePath)
    {
        foreach (string path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Best effort: the initialization error is the useful one.
            }
            catch (UnauthorizedAccessException)
            {
                // Same: the caller still sees why the database could not be created.
            }
        }
    }
}
