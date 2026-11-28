using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data.Settings;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Copies legacy application data into the Inventory Manager root once. The
/// legacy root is left untouched for fallback and recovery.
/// </summary>
public sealed class ApplicationDataMigrator : IApplicationDataMigrator
{
    private readonly string _legacyRoot;
    private readonly string _newRoot;
    private readonly JsonWorkspaceSettingsStore _settingsStore;

    public ApplicationDataMigrator()
        : this(LegacyPantryPaths.Root, InventoryManagerPaths.Root)
    {
    }

    /// <summary>Test constructor with explicit application-data roots.</summary>
    public ApplicationDataMigrator(string legacyRoot, string newRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(newRoot);

        _legacyRoot = Path.GetFullPath(legacyRoot);
        _newRoot = Path.GetFullPath(newRoot);
        _settingsStore = new JsonWorkspaceSettingsStore(
            Path.Combine(_newRoot, InventoryManagerPaths.SettingsFileName));
    }

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await MigrateCoreAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ApplicationDataMigrationException(exception);
        }
    }

    private async Task MigrateCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(_legacyRoot))
        {
            return;
        }

        if (Directory.Exists(_newRoot) &&
            Directory.EnumerateFileSystemEntries(_newRoot).Any())
        {
            return;
        }

        Directory.CreateDirectory(_newRoot);
        CopyDirectory(_legacyRoot, _newRoot, isRoot: true, cancellationToken);
        await RewriteSettingsAsync(cancellationToken);
    }

    private static void CopyDirectory(
        string sourceDirectory,
        string destinationDirectory,
        bool isRoot,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(destinationDirectory);

        foreach (string sourceChildDirectory in Directory.EnumerateDirectories(sourceDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();

            string name = Path.GetFileName(sourceChildDirectory);
            string destinationChildDirectory = Path.Combine(destinationDirectory, name);

            if (File.Exists(destinationChildDirectory))
            {
                continue;
            }

            CopyDirectory(
                sourceChildDirectory,
                destinationChildDirectory,
                isRoot: false,
                cancellationToken);
        }

        foreach (string sourceFile in Directory.EnumerateFiles(sourceDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();

            string fileName = Path.GetFileName(sourceFile);
            string destinationFileName = isRoot ? MapRootFileName(fileName) : fileName;
            string destinationFile = Path.Combine(destinationDirectory, destinationFileName);

            // Copy-only migration: never overwrite a file that is already there.
            if (File.Exists(destinationFile) || Directory.Exists(destinationFile))
            {
                continue;
            }

            File.Copy(sourceFile, destinationFile, overwrite: false);
        }
    }

    private async Task RewriteSettingsAsync(CancellationToken cancellationToken)
    {
        string settingsPath = Path.Combine(_newRoot, InventoryManagerPaths.SettingsFileName);

        if (!File.Exists(settingsPath))
        {
            return;
        }

        WorkspaceSettings settings;

        try
        {
            settings = await _settingsStore.LoadAsync(cancellationToken);
        }
        catch (WorkspaceSettingsException)
        {
            // The copied settings file is corrupt or unreadable. Leave it in
            // place so normal startup can report it; a migration must not fail
            // because of it.
            return;
        }

        // Empty settings need no path rewrite either.
        if (settings == WorkspaceSettings.Empty)
        {
            return;
        }

        string legacyDefaultPath = Path.Combine(
            _legacyRoot,
            LegacyPantryPaths.DefaultDatabaseFileName);
        string newDefaultPath = Path.Combine(
            _newRoot,
            InventoryManagerPaths.DefaultDatabaseFileName);

        string? lastPath = MapPath(settings.LastDatabasePath, legacyDefaultPath, newDefaultPath);
        List<string> recent = settings.RecentDatabases
            .Select(path => MapPath(path, legacyDefaultPath, newDefaultPath)!)
            .ToList();

        await _settingsStore.SaveAsync(
            settings with
            {
                LastDatabasePath = lastPath,
                RecentDatabases = recent,
            },
            cancellationToken);
    }

    private static string MapRootFileName(string fileName)
    {
        string lowered = fileName.ToLowerInvariant();

        if (lowered == LegacyPantryPaths.DefaultDatabaseFileName)
        {
            return InventoryManagerPaths.DefaultDatabaseFileName;
        }

        if (lowered == LegacyPantryPaths.DefaultDatabaseWalFileName)
        {
            return InventoryManagerPaths.DefaultDatabaseFileName + "-wal";
        }

        if (lowered == LegacyPantryPaths.DefaultDatabaseShmFileName)
        {
            return InventoryManagerPaths.DefaultDatabaseFileName + "-shm";
        }

        if (lowered == LegacyPantryPaths.DefaultDatabaseJournalFileName)
        {
            return InventoryManagerPaths.DefaultDatabaseFileName + "-journal";
        }

        return fileName;
    }

    private static string? MapPath(string? path, string legacyDefaultPath, string newDefaultPath) =>
        path is not null && PathComparison.Comparer.Equals(path, legacyDefaultPath)
            ? newDefaultPath
            : path;
}
