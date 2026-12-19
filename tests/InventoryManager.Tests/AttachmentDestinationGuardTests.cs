using InventoryManager.Core.Domain;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The attachment save-as destination guard: settings, the active and recent
/// databases, their sidecars and backups, other database files, and directories
/// are all refused, while an ordinary path is allowed.
/// </summary>
public sealed class AttachmentDestinationGuardTests
{
    private static readonly string ActiveDatabase = Path.Combine(
        Path.GetTempPath(),
        "inventory-guard-tests",
        "inventory.db");

    private static readonly string RecentDatabase = Path.Combine(
        Path.GetTempPath(),
        "inventory-guard-tests",
        "recent.db");

    [Fact]
    public void SettingsFile_IsRejected()
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(InventoryManagerPaths.SettingsPath, ActiveDatabase));

        Assert.Contains("settings file", exception.Message);
    }

    [Fact]
    public void ActiveDatabase_IsRejected()
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(ActiveDatabase, ActiveDatabase));

        Assert.Contains("active inventory database", exception.Message);
    }

    [Theory]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public void ActiveDatabaseSidecar_IsRejected(string suffix)
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(ActiveDatabase + suffix, ActiveDatabase));

        Assert.Contains("active inventory database", exception.Message);
    }

    [Fact]
    public void ActiveDatabaseBackup_IsRejected()
    {
        string backup = ActiveDatabase + ".bak-20260101000000000";

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(backup, ActiveDatabase));

        Assert.Contains("backup", exception.Message);
    }

    [Fact]
    public void RecentDatabaseBackup_IsRejected()
    {
        string backup = RecentDatabase + ".bak-20260101000000000";

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(
                backup,
                ActiveDatabase,
                [RecentDatabase]));

        Assert.Contains("backup", exception.Message);
    }

    [Fact]
    public void AnExistingDatabaseFile_IsRejected()
    {
        string other = Path.Combine(Path.GetTempPath(), "inventory-guard-tests", "other.db");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "not really a database");

        try
        {
            InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
                () => AttachmentDestinationGuard.EnsureSafe(other, ActiveDatabase));

            Assert.Contains("database file", exception.Message);
        }
        finally
        {
            File.Delete(other);
        }
    }

    [Fact]
    public void ANewPathThatLooksLikeADatabase_IsAllowed()
    {
        string destination = Path.Combine(
            Path.GetTempPath(),
            "inventory-guard-tests",
            $"notes-{Guid.NewGuid():N}.db");

        Exception? exception = Record.Exception(
            () => AttachmentDestinationGuard.EnsureSafe(destination, ActiveDatabase, [RecentDatabase]));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData("other.db ")]
    [InlineData("other.db.")]
    [InlineData("other.db. ")]
    public void AWindowsAliasOfAnExistingDatabase_IsRejected(string alias)
    {
        string directory = Path.Combine(Path.GetTempPath(), "inventory-guard-tests");
        Directory.CreateDirectory(directory);
        string other = Path.Combine(directory, "other.db");
        string destination = Path.Combine(directory, alias);
        File.WriteAllText(other, "not really a database");

        // Windows resolves the alias to other.db. On Linux and macOS it is a
        // separate file, so create it under the exact name to exercise the
        // trailing-space/dot rule rather than the existence rule.
        if (!File.Exists(destination))
        {
            File.WriteAllText(destination, "not really a database");
        }

        try
        {
            InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
                () => AttachmentDestinationGuard.EnsureSafe(destination, ActiveDatabase));

            Assert.Contains("database file", exception.Message);
        }
        finally
        {
            File.Delete(destination);
            File.Delete(other);
        }
    }

    [Fact]
    public void AnAlternateDataStreamOfADatabase_IsRejected()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Only Windows treats a colon in a name as a stream separator; on
            // Unix the name is an ordinary file and the extension rule decides.
            return;
        }

        string destination = Path.Combine(
            Path.GetTempPath(),
            "inventory-guard-tests",
            "other.db::$DATA");

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(destination, ActiveDatabase));

        Assert.Contains("database file", exception.Message);
    }

    [Fact]
    public void AColonInTheNameOfAnExistingDatabase_IsRejectedOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            // The colon is a stream separator there; covered above.
            return;
        }

        string directory = Path.Combine(Path.GetTempPath(), "inventory-guard-tests");
        Directory.CreateDirectory(directory);
        string destination = Path.Combine(directory, "foo:bar.db");
        File.WriteAllText(destination, "not really a database");

        try
        {
            InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
                () => AttachmentDestinationGuard.EnsureSafe(destination, ActiveDatabase));

            Assert.Contains("database file", exception.Message);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Theory]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public void AnExistingSidecarOfAnotherDatabase_IsRejected(string suffix)
    {
        string directory = Path.Combine(Path.GetTempPath(), "inventory-guard-tests");
        Directory.CreateDirectory(directory);
        string destination = Path.Combine(directory, "unrelated.db" + suffix);
        File.WriteAllText(destination, "not really a sidecar");

        try
        {
            InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
                () => AttachmentDestinationGuard.EnsureSafe(destination, ActiveDatabase));

            Assert.Contains("database file", exception.Message);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public void AnEightThreeAliasOfAnExistingDatabase_IsRejectedWhenShortNamesExist()
    {
        string directory = Path.Combine(Path.GetTempPath(), "inventory-guard-tests");
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, $"MyInventory-{Guid.NewGuid():N}.sqlite3");
        File.WriteAllText(database, "not really a database");

        try
        {
            if (!ShortPath.TryGet(database, out string alias) || alias == database)
            {
                // 8.3 name generation is disabled on this volume.
                return;
            }

            // The alias only proves the point when it no longer looks like a
            // database by name; the guard must resolve the real file to refuse it.
            Assert.False(
                TransferDestinationGuard.HasDatabaseExtension(alias),
                $"The 8.3 alias '{alias}' still ends in a database extension.");

            InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
                () => AttachmentDestinationGuard.EnsureSafe(alias, ActiveDatabase));

            Assert.Contains("database file", exception.Message);
        }
        finally
        {
            File.Delete(database);
        }
    }

    [Fact]
    public void ABackupOfAnotherDatabase_IsRejectedWithoutBeingInTheKnownList()
    {
        string backup = Path.Combine(
            Path.GetTempPath(),
            "inventory-guard-tests",
            "other.db.bak-20260101000000000");

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(backup, ActiveDatabase));

        Assert.Contains("backup", exception.Message);
    }

    [Fact]
    public void ABackupName_IsRejectedCaseInsensitivelyOnCaseInsensitivePlatforms()
    {
        if (OperatingSystem.IsLinux())
        {
            // Linux treats the differently-cased name as an ordinary file.
            return;
        }

        string backup = Path.Combine(
            Path.GetTempPath(),
            "inventory-guard-tests",
            "INVENTORY.DB.BAK-20260101000000000");

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(backup, ActiveDatabase));

        Assert.Contains("backup", exception.Message);
    }

    [Fact]
    public void ASymlinkToTheActiveDatabase_IsRejectedWhenSymlinksAreAvailable()
    {
        string directory = Path.Combine(Path.GetTempPath(), "inventory-guard-tests");
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "symlink-target.db");
        string alias = Path.Combine(directory, "innocent.txt");
        File.WriteAllText(database, "not really a database");
        File.Delete(alias);

        try
        {
            File.CreateSymbolicLink(alias, database);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Creating symlinks needs a privilege on some setups.
            File.Delete(database);
            return;
        }

        try
        {
            InventoryRuleException thrown = Assert.Throws<InventoryRuleException>(
                () => AttachmentDestinationGuard.EnsureSafe(alias, database));

            Assert.Contains("inventory database", thrown.Message);
        }
        finally
        {
            File.Delete(alias);
            File.Delete(database);
        }
    }

    [Fact]
    public void Directory_IsRejected()
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => AttachmentDestinationGuard.EnsureSafe(Path.GetTempPath(), ActiveDatabase));

        Assert.Contains("not a directory", exception.Message);
    }

    [Fact]
    public void SafePath_IsAllowed()
    {
        string destination = Path.Combine(
            Path.GetTempPath(),
            "inventory-guard-tests",
            "attachment.txt");

        Exception? exception = Record.Exception(
            () => AttachmentDestinationGuard.EnsureSafe(destination, ActiveDatabase, [RecentDatabase]));

        Assert.Null(exception);
    }
}
