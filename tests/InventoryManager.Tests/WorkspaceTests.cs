using System.Globalization;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Services;
using InventoryManager.Data.Settings;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Database lifecycle: creation, migration, backup, settings, and switching
/// between two independent inventory files. Every file lives under a temp
/// directory owned by the test.
/// </summary>
public sealed class WorkspaceTests : DatabaseTest
{
    [Fact]
    public async Task OpenAsync_WithRememberFalse_DoesNotChangeTheSettingsFile()
    {
        await using TestDatabase other = await TestDatabase.CreateSeparateAsync();
        WorkspaceSettings before = await Db.Workspace.GetSettingsAsync();

        await Db.Workspace.OpenAsync(other.DatabasePath, remember: false);

        WorkspaceSettings after = await Db.Workspace.GetSettingsAsync();
        Assert.Equal(before.LastDatabasePath, after.LastDatabasePath);
        Assert.Equal(before.RecentDatabases, after.RecentDatabases);
        Assert.Equal(before.Theme, after.Theme);
    }

    [Fact]
    public async Task CreateAsync_AppliesEveryMigration_AndLeavesNoPendingWork()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();

        List<string> expected = context.Database.GetMigrations().ToList();
        List<string> applied = (await context.Database.GetAppliedMigrationsAsync()).ToList();

        Assert.NotEmpty(expected);
        Assert.Equal(expected.OrderBy(id => id), applied.OrderBy(id => id));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task CreateAsync_AtAPathInAMissingDirectory_CreatesTheDirectory()
    {
        string nested = Path.Combine(Db.Directory, "nested", "deeper", "inventory.db");

        await Db.Workspace.CreateAsync(nested);

        Assert.True(File.Exists(nested));
        Assert.Equal(Path.GetFullPath(nested), Db.Workspace.CurrentDatabasePath);
    }

    [Fact]
    public async Task CreateAsync_WhenTheFileExists_IsRejectedAndLeavesItUntouched()
    {
        long before = new FileInfo(Db.DatabasePath).Length;

        InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(
            () => Db.Workspace.CreateAsync(Db.DatabasePath));

        Assert.Contains("already exists", exception.Message);
        Assert.Equal(before, new FileInfo(Db.DatabasePath).Length);
        Assert.Equal(Db.DatabasePath, Db.Workspace.CurrentDatabasePath);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task OpenAsync_WhenTheFileIsMissing_IsRejected_AndLeavesNoDatabaseOpen()
    {
        TestDatabase empty = TestDatabase.Create();

        try
        {
            await Assert.ThrowsAsync<FileNotFoundException>(
                () => empty.Workspace.OpenAsync(Path.Combine(empty.Directory, "missing.db")));

            Assert.Null(empty.Workspace.CurrentDatabasePath);
        }
        finally
        {
            await empty.DisposeAsync();
        }
    }

    [Fact]
    public async Task CloseAsync_ClearsTheActiveDatabase()
    {
        Assert.NotNull(Db.Workspace.CurrentDatabasePath);

        await Db.Workspace.CloseAsync();

        Assert.Null(Db.Workspace.CurrentDatabasePath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Db.CreateContextAsync());
    }

    [Fact]
    public async Task TwoDatabases_HaveIndependentRootsTypesAndContents()
    {
        await using TestDatabase other = await TestDatabase.CreateAsync();

        Guid onlyInFirst = await Db.AddContainerAsync("Only in first", ReservedContainers.MainId);
        Guid firstUserType = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "First-only type",
            ItemKind.Equipment,
            []));

        // The second database must not see the first one's content or types.
        Assert.DoesNotContain(
            await other.Tree.GetContainerChoicesAsync(),
            choice => choice.Id == onlyInFirst);
        Assert.DoesNotContain(
            await other.Types.GetItemTypesAsync(),
            type => type.Id == firstUserType);

        Assert.Equal(4, await Db.CountContainersAsync());
        Assert.Equal(3, await other.CountContainersAsync());

        NodeDetails otherRoot = await other.GetNodeAsync(ReservedContainers.RootId);
        Assert.Equal(2, otherRoot.ChildCount);
        Assert.NotNull(await other.Tree.GetNodeAsync(ReservedContainers.MainId));
        Assert.NotNull(await other.Tree.GetNodeAsync(ReservedContainers.UnallocatedId));
    }

    [Fact]
    public async Task SwitchingDatabases_DoesNotLeakCachedStateOrReferences()
    {
        string firstPath = Db.DatabasePath;
        Guid firstContainer = await Db.AddContainerAsync("Only in first", ReservedContainers.MainId);
        Guid firstType = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "First-only type",
            ItemKind.Equipment,
            []));

        string secondPath = Path.Combine(Db.Directory, "second.db");
        await Db.Workspace.CreateAsync(secondPath);

        Guid secondContainer = await Db.AddContainerAsync("Only in second", ReservedContainers.MainId);

        Assert.Equal(secondPath, Db.Workspace.CurrentDatabasePath);
        Assert.DoesNotContain(
            await Db.Tree.GetContainerChoicesAsync(),
            choice => choice.Id == firstContainer);
        Assert.DoesNotContain(await Db.Types.GetItemTypesAsync(), type => type.Id == firstType);

        await Db.Workspace.OpenAsync(firstPath);

        Assert.Equal(firstPath, Db.Workspace.CurrentDatabasePath);
        Assert.Contains(
            await Db.Tree.GetContainerChoicesAsync(),
            choice => choice.Id == firstContainer);
        Assert.DoesNotContain(
            await Db.Tree.GetContainerChoicesAsync(),
            choice => choice.Id == secondContainer);
        Assert.Contains(await Db.Types.GetItemTypesAsync(), type => type.Id == firstType);
    }

    [Fact]
    public async Task OpenAsync_WhenSwitchingDatabases_ReleasesPreviousDatabaseConnectionPool()
    {
        string firstPath = Db.DatabasePath;

        // Run a real query through the pooled read-write context so
        // Microsoft.Data.Sqlite retains a pooled handle to DB A.
        NodeDetails main = await Db.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal(ReservedContainers.MainName, main.Name);

        await using TestDatabase other = await TestDatabase.CreateSeparateAsync(Clock);
        string secondPath = other.DatabasePath;
        await other.Workspace.CloseAsync();

        try
        {
            await Db.Workspace.OpenAsync(secondPath, remember: false);
            Assert.Equal(secondPath, Db.Workspace.CurrentDatabasePath);

            // Switching away from DB A must clear its connection pool so no
            // file handle remains open (on Windows a leaked pooled handle
            // causes an IOException sharing violation here).
            await using FileStream exclusive = new(
                firstPath,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None);
            Assert.True(exclusive.Length > 0);
        }
        finally
        {
            await Db.Workspace.CloseAsync();
        }
    }

    [Fact]
    public async Task Settings_TrackTheLastPathAndRecentDatabases_MostRecentFirst()
    {
        string firstPath = Db.DatabasePath;
        string secondPath = Path.Combine(Db.Directory, "second.db");

        await Db.Workspace.CreateAsync(secondPath);

        WorkspaceSettings afterCreate = await Db.Workspace.GetSettingsAsync();
        Assert.Equal(secondPath, afterCreate.LastDatabasePath);
        Assert.Equal([secondPath, firstPath], afterCreate.RecentDatabases);

        await Db.Workspace.OpenAsync(firstPath);

        WorkspaceSettings afterOpen = await Db.Workspace.GetSettingsAsync();
        Assert.Equal(firstPath, afterOpen.LastDatabasePath);
        Assert.Equal([firstPath, secondPath], afterOpen.RecentDatabases);
    }

    [Fact]
    public async Task CreateAsync_WhenTheSettingsFileIsCorrupt_StillOpensAndLeavesTheFileAlone()
    {
        string settingsPath = Path.Combine(Db.Directory, "settings.json");
        await File.WriteAllTextAsync(settingsPath, "{ not json");

        string secondPath = Path.Combine(Db.Directory, "second.db");
        await Db.Workspace.CreateAsync(secondPath);

        Assert.Equal(secondPath, Db.Workspace.CurrentDatabasePath);
        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => Db.Workspace.GetSettingsAsync());
        Assert.Equal("{ not json", await File.ReadAllTextAsync(settingsPath));
    }

    [Fact]
    public async Task OpenAsync_OfAForeignSqliteFile_IsRejectedWithoutMigratingIt()
    {
        string path = Path.Combine(Db.Directory, "foreign.db");
        await using (SqliteConnection connection = new($"Data Source={path};Mode=ReadWriteCreate"))
        {
            await connection.OpenAsync();
            await using SqliteCommand createCommand = connection.CreateCommand();
            createCommand.CommandText = "CREATE TABLE Original (Id INTEGER PRIMARY KEY);";
            await createCommand.ExecuteNonQueryAsync();
        }

        InventoryDatabaseLocator locator = new();
        InventoryDbContextFactory factory = new(locator);
        InventoryWorkspace workspace = new(
            locator,
            new JsonWorkspaceSettingsStore(Path.Combine(Db.Directory, "foreign-settings.json")),
            new DatabaseInitializer(factory, Clock),
            factory);

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => workspace.OpenAsync(path));

        Assert.Contains("not an Inventory Manager database", exception.Message);
        Assert.Null(workspace.CurrentDatabasePath);
        Assert.Empty(Directory.GetFiles(Db.Directory, "foreign.db.bak-*"));
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        Assert.False(File.Exists(path + "-journal"));

        await using SqliteConnection check = new($"Data Source={path};Mode=ReadOnly");
        await check.OpenAsync();

        await using (SqliteCommand tables = check.CreateCommand())
        {
            tables.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' " +
                "AND name IN ('Original', 'Containers', '__EFMigrationsHistory');";
            Assert.Equal(1L, Convert.ToInt64(await tables.ExecuteScalarAsync()));
        }

        await using (SqliteCommand original = check.CreateCommand())
        {
            original.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'Original';";
            Assert.Equal(1L, Convert.ToInt64(await original.ExecuteScalarAsync()));
        }

        await using (SqliteCommand journal = check.CreateCommand())
        {
            journal.CommandText = "PRAGMA journal_mode;";
            string mode = Convert.ToString(await journal.ExecuteScalarAsync()) ?? string.Empty;
            Assert.False(string.Equals("wal", mode, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task OpenAsync_OfAnExistingEmptyFile_IsRejectedWithoutMigratingIt()
    {
        string path = Path.Combine(Db.Directory, "empty.db");
        await File.WriteAllBytesAsync(path, []);

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(path));

        Assert.Contains("not an Inventory Manager database", exception.Message);
        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(0, new FileInfo(path).Length);

        await using SqliteConnection check = new($"Data Source={path};Mode=ReadOnly");
        await check.OpenAsync();
        await using SqliteCommand command = check.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory';";
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task OpenAsync_OfAZeroLengthMainWithASidecar_IsRejectedBeforeMigrating()
    {
        string path = Path.Combine(Db.Directory, "empty-sidecar.db");
        await File.WriteAllBytesAsync(path, []);
        await File.WriteAllTextAsync(path + "-journal", "not a real journal");

        await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(path));

        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Empty(Directory.GetFiles(Db.Directory, "empty-sidecar.db.bak-*"));
        Assert.Equal(0, new FileInfo(path).Length);

        await using SqliteConnection check = new($"Data Source={path};Mode=ReadOnly");
        await check.OpenAsync();
        await using SqliteCommand command = check.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory';";
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task CloseAsync_AfterAReadOnlyOpen_ReleasesTheReadOnlyPool()
    {
        await Db.Workspace.OpenAsync(Db.DatabasePath, readOnly: true);
        await Db.Workspace.CloseAsync();

        Assert.Null(Db.Workspace.CurrentDatabasePath);

        // On Windows a leaked pooled connection holds a file handle, so a rename
        // fails. Read-only opens are unpooled, but a writable context from the
        // test setup may still be pooled; closing must clear that pool.
        string moved = Db.DatabasePath + ".moved";
        File.Move(Db.DatabasePath, moved);
        Assert.True(File.Exists(moved));
        Assert.False(File.Exists(Db.DatabasePath));

        File.Move(moved, Db.DatabasePath);
        Assert.True(File.Exists(Db.DatabasePath));
        Assert.False(File.Exists(moved));
    }

    [Fact]
    public async Task OpenAsync_OfAForeignDatabaseWithAHotJournal_LeavesItUntouched()
    {
        string path = Path.Combine(Db.Directory, "foreign-hot-journal.db");

        await using (SqliteConnection connection = new(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = path,
                             Mode = SqliteOpenMode.ReadWriteCreate,
                             Pooling = false,
                         }.ToString()))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE SomethingElse (Id INTEGER PRIMARY KEY);";
            await command.ExecuteNonQueryAsync();
        }

        string journalPath = path + "-journal";
        await File.WriteAllTextAsync(journalPath, "unfinished transaction");
        byte[] fileBefore = await File.ReadAllBytesAsync(path);
        string journalBefore = await File.ReadAllTextAsync(journalPath);

        // The journal must not be recovered before identity is known: recovery is
        // a write, and this is not an Inventory Manager database.
        await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(path));

        Assert.Equal(fileBefore, await File.ReadAllBytesAsync(path));
        Assert.True(File.Exists(journalPath));
        Assert.Equal(journalBefore, await File.ReadAllTextAsync(journalPath));
    }

    [Fact]
    public async Task OpenAsync_OfAnOwnedDatabaseWithAHotJournal_RollsItBack()
    {
        string path = Path.Combine(Db.Directory, "hot-journal.db");
        await CopyClosedDatabaseAsync(path);
        await CreateHotJournalAsync(path);

        await Db.Workspace.OpenAsync(path);

        NodeDetails main = await Db.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal(ReservedContainers.MainName, main.Name);
        Assert.False(File.Exists(path + "-journal"));
    }

    [Fact]
    public async Task OpenAsync_ReadOnlyWithAHotJournal_FailsClearlyAndLeavesTheJournal()
    {
        string path = Path.Combine(Db.Directory, "hot-journal-readonly.db");
        await CopyClosedDatabaseAsync(path);
        await CreateHotJournalAsync(path);

        InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(
            () => Db.Workspace.OpenAsync(path, readOnly: true));

        Assert.Contains("unfinished transaction", exception.Message);
        Assert.True(File.Exists(path + "-journal"));
    }

    /// <summary>
    /// Copies the test database after a clean close. Closing checkpoints the WAL
    /// into the main file, so the copy is self-contained.
    /// </summary>
    private async Task CopyClosedDatabaseAsync(string destinationPath)
    {
        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);
        File.Copy(Db.DatabasePath, destinationPath);
    }

    /// <summary>
    /// Leaves a valid hot rollback journal next to <paramref name="databasePath"/>:
    /// a committed-looking write is started in rollback-journal mode, the journal
    /// is copied while the transaction is open, then the transaction is rolled
    /// back and the saved journal is put back.
    /// </summary>
    private static async Task CreateHotJournalAsync(string databasePath)
    {
        string journalPath = databasePath + "-journal";
        string savedJournal = databasePath + ".saved-journal";

        await using (SqliteConnection connection = new(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = databasePath,
                             Pooling = false,
                         }.ToString()))
        {
            await connection.OpenAsync();

            await using (SqliteCommand mode = connection.CreateCommand())
            {
                mode.CommandText = "PRAGMA journal_mode=DELETE;";
                await mode.ExecuteScalarAsync();
            }

            await using (SqliteCommand begin = connection.CreateCommand())
            {
                begin.CommandText = "BEGIN IMMEDIATE;";
                await begin.ExecuteNonQueryAsync();
            }

            await using (SqliteCommand update = connection.CreateCommand())
            {
                update.CommandText = "UPDATE Containers SET Name = $name WHERE Id = $id;";
                update.Parameters.AddWithValue("$name", "Recovered by rollback");
                update.Parameters.AddWithValue(
                    "$id",
                    ReservedContainers.MainId.ToString().ToUpperInvariant());
                await update.ExecuteNonQueryAsync();
            }

            File.Copy(journalPath, savedJournal, overwrite: true);

            await using (SqliteCommand rollback = connection.CreateCommand())
            {
                rollback.CommandText = "ROLLBACK;";
                await rollback.ExecuteNonQueryAsync();
            }
        }

        File.Copy(savedJournal, journalPath, overwrite: true);
        File.Delete(savedJournal);
    }

    [Fact]
    public async Task CopyToAsync_DoesNotOverwriteAnExistingDestination()
    {
        string destination = Path.Combine(Db.Directory, "existing-backup.db");
        await File.WriteAllTextAsync(destination, "sentinel");

        await Assert.ThrowsAsync<IOException>(
            () => DatabaseBackup.CopyToAsync(Db.DatabasePath, destination));

        Assert.Equal("sentinel", await File.ReadAllTextAsync(destination));
        Assert.False(File.Exists(destination + ".partial"));
    }

    [Fact]
    public async Task CopyToAsync_WhenTheSourceCannotBeOpened_ReportsAReadFailure()
    {
        string missing = Path.Combine(Db.Directory, "missing.db");
        string destination = Path.Combine(Db.Directory, "copy-of-missing.db");

        // Opening the source is inside the guarded region, so a missing or
        // locked source maps to the read-failure message instead of a raw
        // SQLite error.
        InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(
            () => DatabaseBackup.CopyToAsync(missing, destination));

        Assert.Equal(SqliteErrorClassifier.ReadFailureMessage, exception.Message);
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".partial"));
    }

    [Fact]
    public async Task CopyToAsync_OfAnExternalSourceWithAWALButNoSHM_IsRejected()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        await File.WriteAllTextAsync(source.DatabasePath + "-wal", "wal");
        string destination = Path.Combine(Db.Directory, "external-copy.db");

        InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(
            () => DatabaseBackup.CopyToAsync(
                source.DatabasePath,
                destination,
                DatabaseBackupSource.ExternalSource));

        Assert.Contains("write-ahead log without its shared-memory file", exception.Message);
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".partial"));
    }

    [Fact]
    public async Task CopyAsync_OfAnAppOwnedDatabase_ProducesAReadableCopy()
    {
        string backup = await DatabaseBackup.CopyAsync(Db.DatabasePath);

        Assert.True(File.Exists(backup));
        Assert.False(File.Exists(backup + ".partial"));

        await using SqliteConnection connection = new($"Data Source={backup};Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Containers;";
        Assert.Equal(3L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task OpenAsync_OfAForgedMigrationHistory_IsRejectedWithoutCreatingSidecars()
    {
        string path = Path.Combine(Db.Directory, "forged.db");

        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            await using (SqliteConnection connection = new($"Data Source={path};Mode=ReadWriteCreate;Pooling=False"))
            {
                await connection.OpenAsync();
                await using SqliteCommand create = connection.CreateCommand();
                create.CommandText =
                    "CREATE TABLE __EFMigrationsHistory " +
                    "(MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL);";
                await create.ExecuteNonQueryAsync();

                foreach (string migration in context.Database.GetMigrations())
                {
                    await using SqliteCommand insert = connection.CreateCommand();
                    insert.CommandText =
                        "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
                        "VALUES ($id, '10.0.0');";
                    insert.Parameters.AddWithValue("$id", migration);
                    await insert.ExecuteNonQueryAsync();
                }
            }
        }

        byte[] before = await File.ReadAllBytesAsync(path);

        await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(path));

        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        Assert.False(File.Exists(path + "-journal"));
    }

    [Fact]
    public async Task OpenAsync_OfACurrentInventoryDatabase_StillReadsItsMigrationHistory()
    {
        // The bounded history read must not reject an ordinary database.
        await Db.Workspace.OpenAsync(Db.DatabasePath);

        IReadOnlyList<string> applied = await Db.Workspace.GetAppliedMigrationsAsync();
        await using InventoryDbContext context = await Db.CreateContextAsync();

        Assert.Equal(
            context.Database.GetMigrations().OrderBy(id => id, StringComparer.Ordinal),
            applied);
    }

    [Fact]
    public async Task OpenAsync_OfAFloodedMigrationHistory_IsRejectedWithoutCreatingSidecars()
    {
        string path = Path.Combine(Db.Directory, "flooded.db");
        string backup = await DatabaseBackup.CopyAsync(Db.DatabasePath);
        File.Move(backup, path);

        await using (SqliteConnection connection = new($"Data Source={path};Mode=ReadWrite;Pooling=False"))
        {
            await connection.OpenAsync();

            // Leave rollback-journal mode so the flood connection does not leave
            // a WAL beside the file the failed open is expected to leave alone.
            await using (SqliteCommand journal = connection.CreateCommand())
            {
                journal.CommandText = "PRAGMA journal_mode=DELETE;";
                await journal.ExecuteNonQueryAsync();
            }

            await using SqliteCommand flood = connection.CreateCommand();
            flood.CommandText =
                "WITH RECURSIVE flood(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM flood WHERE n < 1001) " +
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
                "SELECT '20260101000000_Flood' || n, '10.0.0' FROM flood;";
            await flood.ExecuteNonQueryAsync();
        }

        byte[] before = await File.ReadAllBytesAsync(path);

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(path));

        Assert.Contains("migration history", exception.Message);
        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        Assert.False(File.Exists(path + "-journal"));
    }

    [Fact]
    public async Task OpenAsync_OfACleanlyClosedForeignWalSqliteFile_IsRejectedWithoutChangingItOrCreatingSidecars()
    {
        string path = Path.Combine(Db.Directory, "foreign-wal.db");
        await using (SqliteConnection connection = new(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = path,
                             Mode = SqliteOpenMode.ReadWriteCreate,
                             Pooling = false,
                         }.ToString()))
        {
            await connection.OpenAsync();

            await using (SqliteCommand journalMode = connection.CreateCommand())
            {
                journalMode.CommandText = "PRAGMA journal_mode=WAL;";
                string mode = Convert.ToString(await journalMode.ExecuteScalarAsync()) ?? string.Empty;
                Assert.Equal("wal", mode, StringComparer.OrdinalIgnoreCase);
            }

            await using (SqliteCommand createCommand = connection.CreateCommand())
            {
                createCommand.CommandText =
                    "CREATE TABLE Original (Id INTEGER PRIMARY KEY); " +
                    "INSERT INTO Original (Id) VALUES (1);";
                await createCommand.ExecuteNonQueryAsync();
            }
        }

        SqliteTestPools.ClearPool(path);

        // Clean close of the last WAL connection checkpoints and removes sidecars,
        // while the SQLite header retains format version 2 (WAL) at bytes 18 and 19.
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        Assert.False(File.Exists(path + "-journal"));

        byte[] before = await File.ReadAllBytesAsync(path);
        Assert.Equal(2, before[18]);
        Assert.Equal(2, before[19]);

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(path));

        SqliteTestPools.ClearPool(path);

        Assert.Contains("not an Inventory Manager database", exception.Message);
        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(Db.Directory, "foreign-wal.db.bak-*"));
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        Assert.False(File.Exists(path + "-journal"));
    }

    [Fact]
    public async Task OpenAsync_WithAnUnknownPreReleaseMigrationHistory_IsRejectedWithoutChangingTheFile()
    {
        await Db.ExecuteSqlAsync(
            "DELETE FROM __EFMigrationsHistory; " +
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
            "VALUES ('20261029211817_LegacyPreRelease', '10.0.0');");
        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));

        byte[] databaseBefore = await File.ReadAllBytesAsync(Db.DatabasePath);
        Assert.Equal(2, databaseBefore[18]);
        Assert.Equal(2, databaseBefore[19]);
        string[] filesBefore = GetDirectoryFileNames();

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(Db.DatabasePath));

        SqliteTestPools.ClearPool(Db.DatabasePath);

        Assert.Contains("different or newer version", exception.Message);
        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(databaseBefore, await File.ReadAllBytesAsync(Db.DatabasePath));
        Assert.Equal(filesBefore, GetDirectoryFileNames());
        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));
        Assert.False(File.Exists(Db.DatabasePath + "-journal"));
        Assert.Empty(Directory.GetFiles(Db.Directory, "inventory.db.bak-*"));
    }

    [Fact]
    public async Task OpenAsync_WithAnOverlongProductVersionInMigrationHistory_IsRejectedWithoutChangingTheFile()
    {
        string overlongVersion = new('9', 513);
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE __EFMigrationsHistory SET ProductVersion = {overlongVersion};");
        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));

        byte[] databaseBefore = await File.ReadAllBytesAsync(Db.DatabasePath);
        string[] filesBefore = GetDirectoryFileNames();

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(Db.DatabasePath));

        SqliteTestPools.ClearPool(Db.DatabasePath);

        Assert.Contains("migration history", exception.Message);
        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(databaseBefore, await File.ReadAllBytesAsync(Db.DatabasePath));
        Assert.Equal(filesBefore, GetDirectoryFileNames());
        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));
        Assert.False(File.Exists(Db.DatabasePath + "-journal"));
        Assert.Empty(Directory.GetFiles(Db.Directory, "inventory.db.bak-*"));
    }

    [Fact]
    public async Task OpenAsync_WithAGeneratedColumnMigrationHistoryTable_IsRejectedWithoutChangingTheFile()
    {
        string knownMigrationId;
        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            knownMigrationId = context.Database.GetMigrations().First();
        }

        await Db.ExecuteSqlAsync("DROP TABLE __EFMigrationsHistory;");
        await Db.ExecuteSqlAsync(
            "CREATE TABLE __EFMigrationsHistory (" +
            "MigrationId TEXT NOT NULL PRIMARY KEY, " +
            "ProductVersion TEXT NOT NULL, " +
            "Huge TEXT GENERATED ALWAYS AS (hex(zeroblob(20000))) VIRTUAL);");
        await Db.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({knownMigrationId}, {"10.0.0"});");
        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));

        byte[] databaseBefore = await File.ReadAllBytesAsync(Db.DatabasePath);
        string[] filesBefore = GetDirectoryFileNames();

        NotAInventoryDatabaseException exception = await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(Db.DatabasePath));

        SqliteTestPools.ClearPool(Db.DatabasePath);

        Assert.Contains("migration history", exception.Message);
        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(databaseBefore, await File.ReadAllBytesAsync(Db.DatabasePath));
        Assert.Equal(filesBefore, GetDirectoryFileNames());
        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));
        Assert.False(File.Exists(Db.DatabasePath + "-journal"));
        Assert.Empty(Directory.GetFiles(Db.Directory, "inventory.db.bak-*"));
    }

    [Fact]
    public async Task OpenAsync_OfACurrentInventoryDatabase_DoesNotCreateABackup()
    {
        await Db.Workspace.OpenAsync(Db.DatabasePath);

        Assert.Equal(Db.DatabasePath, Db.Workspace.CurrentDatabasePath);
        Assert.Empty(Directory.GetFiles(Db.Directory, "inventory.db.bak-*"));
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task InitializeAsync_WhenRootHasAnExtraChild_FailsSafely()
    {
        DateTimeOffset now = Clock.GetUtcNow();

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt)
            VALUES ({Guid.NewGuid()}, 'Intruder', {TestInventory.BoxContainerTypeId},
                    {ReservedContainers.RootId}, {now}, {now});
            """);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Db.Initializer.InitializeAsync(Db.DatabasePath));

        Assert.Contains("exactly the main container", exception.Message);
    }

    [Fact]
    public async Task InitializeAsync_WhenUnallocatedUsesTheWrongType_FailsSafely()
    {
        await Db.ExecuteSqlIgnoringChecksAsync($"""
            UPDATE Containers SET ContainerTypeId = {TestInventory.BoxContainerTypeId}
            WHERE Id = {ReservedContainers.UnallocatedId};
            """);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Db.Initializer.InitializeAsync(Db.DatabasePath));

        Assert.Contains("Unallocated", exception.Message);
    }

    [Fact]
    public async Task InitializeAsync_WhenRootIsNotParentless_FailsSafely()
    {
        await Db.ExecuteSqlIgnoringChecksAsync(
            $"UPDATE Containers SET ParentContainerId = {ReservedContainers.MainId} WHERE Id = {ReservedContainers.RootId};");

        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(ReservedContainers.RootId));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Db.Initializer.InitializeAsync(Db.DatabasePath));

        Assert.Contains("Root", exception.Message);

        await Db.Workspace.CloseAsync();
        Assert.Null(Db.Workspace.CurrentDatabasePath);
    }

    [Fact]
    public async Task InitializeAsync_RecreatesMissingReservedContainers()
    {
        await Db.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM Containers WHERE Id = {ReservedContainers.MainId} OR Id = {ReservedContainers.UnallocatedId};");

        await Db.Initializer.InitializeAsync(Db.DatabasePath);

        NodeDetails main = await Db.GetNodeAsync(ReservedContainers.MainId);
        NodeDetails unallocated = await Db.GetNodeAsync(ReservedContainers.UnallocatedId);
        Assert.Equal(ReservedContainers.RootId, main.ParentContainerId);
        Assert.Equal(ReservedContainers.RootId, unallocated.ParentContainerId);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task InitializeAsync_DoesNotResetUserChangesToBuiltInTypes()
    {
        ItemTypeDetails cannedFood = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");

        List<FieldDefinitionRequest> fields = cannedFood.Fields
            .Select(field => new FieldDefinitionRequest(
                field.Id,
                field.Name,
                field.FieldType,
                field.IsRequired,
                field.DisplayOrder,
                field.HelpText))
            .ToList();
        fields.Add(new FieldDefinitionRequest(null, "Shelf life (months)", FieldType.Number, false, 3, null));

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            cannedFood.Id,
            "Tinned food",
            ItemKind.Food,
            fields));

        await Db.Initializer.InitializeAsync(Db.DatabasePath);

        ItemTypeDetails reloaded = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == cannedFood.Id);
        Assert.Equal("Tinned food", reloaded.Name);
        Assert.Contains(reloaded.Fields, field => field.Name == "Shelf life (months)");
    }

    [Fact]
    public async Task InitializeAsync_DoesNotResurrectARemovedBuiltInField()
    {
        ItemTypeDetails cannedFood = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");

        List<FieldDefinitionRequest> remaining = cannedFood.Fields
            .Where(field => field.Name != "Brand")
            .Select(field => new FieldDefinitionRequest(
                field.Id,
                field.Name,
                field.FieldType,
                field.IsRequired,
                field.DisplayOrder,
                field.HelpText))
            .ToList();

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            cannedFood.Id,
            cannedFood.Name,
            cannedFood.Kind,
            remaining,
            ConfirmRemoveFields: true));

        await Db.Initializer.InitializeAsync(Db.DatabasePath);

        ItemTypeDetails reloaded = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == cannedFood.Id);

        Assert.DoesNotContain(reloaded.Fields, field => field.Name == "Brand");
        Assert.Equal(2, reloaded.Fields.Count);
    }

    [Fact]
    public async Task InitializeAsync_AfterRemovingAndReaddingAFieldWithTheSameName_Succeeds()
    {
        ItemTypeDetails cannedFood = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");
        Guid removedFieldId = TestInventory.BrandFieldId;

        List<FieldDefinitionRequest> withoutBrand = cannedFood.Fields
            .Where(field => field.Name != "Brand")
            .Select(field => new FieldDefinitionRequest(
                field.Id,
                field.Name,
                field.FieldType,
                field.IsRequired,
                field.DisplayOrder,
                field.HelpText))
            .ToList();

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            cannedFood.Id,
            cannedFood.Name,
            cannedFood.Kind,
            withoutBrand,
            ConfirmRemoveFields: true));

        withoutBrand.Add(new FieldDefinitionRequest(null, "Brand", FieldType.String, false, 10, null));

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            cannedFood.Id,
            cannedFood.Name,
            cannedFood.Kind,
            withoutBrand));

        await Db.Initializer.InitializeAsync(Db.DatabasePath);

        ItemTypeDetails reloaded = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == cannedFood.Id);

        FieldDefinitionDetails brand = Assert.Single(reloaded.Fields, field => field.Name == "Brand");
        Assert.NotEqual(removedFieldId, brand.Id);
        Assert.Equal(3, reloaded.Fields.Count);
    }

    [Fact]
    public void CleanStaleTransferFiles_DoesNotFollowASymlinkedImportRoot()
    {
        string working = Path.Combine(Path.GetTempPath(), "inventorymanager-staging-tests", Guid.NewGuid().ToString("N"));
        string victim = Path.Combine(working, "victim");
        string root = Path.Combine(working, "root");
        Directory.CreateDirectory(victim);
        string oldChild = Path.Combine(victim, new string('a', 32));
        Directory.CreateDirectory(oldChild);
        Directory.SetLastWriteTimeUtc(oldChild, Clock.GetUtcNow().AddHours(-2).UtcDateTime);

        try
        {
            Directory.CreateSymbolicLink(root, victim);
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        try
        {
            TemporaryFiles.CleanStaleTransferFiles([], Clock, root);

            Assert.True(Directory.Exists(oldChild));
        }
        finally
        {
            try
            {
                Directory.Delete(root);
            }
            catch (Exception)
            {
                // Link cleanup is best effort.
            }

            try
            {
                Directory.Delete(working, recursive: true);
            }
            catch (Exception)
            {
                // Test cleanup is best effort.
            }
        }
    }

    [Fact]
    public void CleanStaleTransferFiles_DeletesOnlyOldGuidChildDirectories()
    {
        string root = Path.Combine(Path.GetTempPath(), "inventorymanager-staging-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string oldGuid = Path.Combine(root, new string('a', 32));
        string freshGuid = Path.Combine(root, new string('b', 32));
        string other = Path.Combine(root, "not-a-guid");
        Directory.CreateDirectory(oldGuid);
        Directory.CreateDirectory(freshGuid);
        Directory.CreateDirectory(other);
        Directory.SetLastWriteTimeUtc(oldGuid, Clock.GetUtcNow().AddHours(-2).UtcDateTime);
        Directory.SetLastWriteTimeUtc(freshGuid, Clock.GetUtcNow().UtcDateTime);
        Directory.SetLastWriteTimeUtc(other, Clock.GetUtcNow().AddHours(-2).UtcDateTime);

        try
        {
            TemporaryFiles.CleanStaleTransferFiles([], Clock, root);

            Assert.False(Directory.Exists(oldGuid));
            Assert.True(Directory.Exists(freshGuid));
            Assert.True(Directory.Exists(other));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
                // Test cleanup is best effort.
            }
        }
    }

    [Fact]
    public void CleanStaleTransferFiles_RemovesOnlyOldExactExporterTemps()
    {
        string directory = Path.Combine(Db.Directory, "exports");
        Directory.CreateDirectory(directory);

        string oldTemp = Path.Combine(directory, "inventory.jsonl.tmp-" + new string('a', 32));
        string freshTemp = Path.Combine(directory, "inventory.jsonl.tmp-" + new string('b', 32));
        string oldNonJsonl = Path.Combine(directory, "inventory.db.tmp-" + new string('d', 32));
        string oldPartial = Path.Combine(directory, "inventory.db.bak-20261029100000000.partial");
        string freshPartial = Path.Combine(directory, "inventory.db.bak-20261029120000000.partial");
        string shortHex = Path.Combine(directory, "inventory.jsonl.tmp-" + new string('c', 31));
        string userFile = Path.Combine(directory, "notes.jsonl.tmp-backup");
        string userPartial = Path.Combine(directory, "notes.partial");
        string real = Path.Combine(directory, "inventory.jsonl");

        File.WriteAllText(oldTemp, "partial");
        File.WriteAllText(freshTemp, "in progress");
        File.WriteAllText(oldNonJsonl, "partial");
        File.WriteAllText(oldPartial, "partial");
        File.WriteAllText(freshPartial, "in progress");
        File.WriteAllText(shortHex, "not ours");
        File.WriteAllText(userFile, "user data");
        File.WriteAllText(userPartial, "user data");
        File.WriteAllText(real, "complete");

        File.SetLastWriteTimeUtc(oldTemp, Clock.GetUtcNow().AddHours(-2).UtcDateTime);
        File.SetLastWriteTimeUtc(freshTemp, Clock.GetUtcNow().UtcDateTime);
        File.SetLastWriteTimeUtc(oldNonJsonl, Clock.GetUtcNow().AddHours(-2).UtcDateTime);
        File.SetLastWriteTimeUtc(oldPartial, Clock.GetUtcNow().AddHours(-2).UtcDateTime);
        File.SetLastWriteTimeUtc(freshPartial, Clock.GetUtcNow().UtcDateTime);
        File.SetLastWriteTimeUtc(shortHex, Clock.GetUtcNow().AddHours(-2).UtcDateTime);
        File.SetLastWriteTimeUtc(userFile, Clock.GetUtcNow().AddHours(-2).UtcDateTime);
        File.SetLastWriteTimeUtc(userPartial, Clock.GetUtcNow().AddHours(-2).UtcDateTime);

        TemporaryFiles.CleanStaleTransferFiles(
            [Path.Combine(directory, "inventory.db")],
            Clock);

        Assert.False(File.Exists(oldTemp));
        Assert.True(File.Exists(freshTemp));
        Assert.True(File.Exists(oldNonJsonl));
        Assert.False(File.Exists(oldPartial));
        Assert.True(File.Exists(freshPartial));
        Assert.True(File.Exists(shortHex));
        Assert.True(File.Exists(userFile));
        Assert.True(File.Exists(userPartial));
        Assert.True(File.Exists(real));
    }

    [Fact]
    public void CleanStaleTransferFiles_RemovesAgedRandomizedBackupPartials_WhilePreservingFreshAndUnrelatedFiles()
    {
        string directory = Path.Combine(Db.Directory, "backup-partials");
        Directory.CreateDirectory(directory);

        string agedRandomized = Path.Combine(directory, "inventory.db.bak-20261029100000000.partial-" + new string('a', 32));
        string agedSuffixed = Path.Combine(directory, "inventory.db.bak-20261029100000000-2.partial-" + new string('B', 32));
        string freshRandomized = Path.Combine(directory, "inventory.db.bak-20261029120000000.partial-" + new string('c', 32));
        string agedShortHex = Path.Combine(directory, "inventory.db.bak-20261029100000000.partial-" + new string('d', 31));
        string agedOtherDb = Path.Combine(directory, "other.db.bak-20261029100000000.partial-" + new string('e', 32));
        string agedUserFile = Path.Combine(directory, "notes.partial-" + new string('f', 32));

        foreach (string file in new[] { agedRandomized, agedSuffixed, freshRandomized, agedShortHex, agedOtherDb, agedUserFile })
        {
            File.WriteAllText(file, "partial");
        }

        DateTime staleTime = Clock.GetUtcNow().AddHours(-2).UtcDateTime;
        File.SetLastWriteTimeUtc(agedRandomized, staleTime);
        File.SetLastWriteTimeUtc(agedSuffixed, staleTime);
        File.SetLastWriteTimeUtc(freshRandomized, Clock.GetUtcNow().UtcDateTime);
        File.SetLastWriteTimeUtc(agedShortHex, staleTime);
        File.SetLastWriteTimeUtc(agedOtherDb, staleTime);
        File.SetLastWriteTimeUtc(agedUserFile, staleTime);

        TemporaryFiles.CleanStaleTransferFiles(
            [Path.Combine(directory, "inventory.db")],
            Clock);

        Assert.False(File.Exists(agedRandomized));
        Assert.False(File.Exists(agedSuffixed));
        Assert.True(File.Exists(freshRandomized));
        Assert.True(File.Exists(agedShortHex));
        Assert.True(File.Exists(agedOtherDb));
        Assert.True(File.Exists(agedUserFile));
    }

    [Fact]
    public void GetDefaultDatabasePath_IsUnderLocalApplicationData_NotTheWorkingDirectory()
    {
        string path = Db.Workspace.GetDefaultDatabasePath();
        string expectedRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.True(Path.IsPathFullyQualified(path));
        Assert.StartsWith(Path.Combine(expectedRoot, "InventoryManager"), path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("inventory.db", Path.GetFileName(path));
        Assert.NotEqual(Path.GetFullPath("inventory.db"), Path.GetFullPath(path));
    }

    [Fact]
    public async Task JsonSettingsStore_UnreadableFileThrows()
    {
        if (!OperatingSystem.IsWindows())
        {
            // FileShare.None is enforced reliably by the Windows provider; Unix
            // permissions would make this test root-dependent.
            return;
        }

        string path = Path.Combine(Db.Directory, "locked-settings.json");
        await File.WriteAllTextAsync(path, "{}");
        await using FileStream held = new(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

        JsonWorkspaceSettingsStore store = new(path);

        await Assert.ThrowsAsync<WorkspaceSettingsException>(() => store.LoadAsync());
    }

    [Fact]
    public async Task JsonSettingsStore_RoundTripsAndThrowsForACorruptFileWithoutReplacingIt()
    {
        string path = Path.Combine(Db.Directory, "roundtrip-settings.json");
        JsonWorkspaceSettingsStore store = new(path);

        Assert.Equal(WorkspaceSettings.Empty, await store.LoadAsync());

        WorkspaceSettings settings = new(
            Path.Combine(Db.Directory, "a.db"),
            [Path.Combine(Db.Directory, "a.db"), Path.Combine(Db.Directory, "b.db")],
            ThemePreference.Light);
        await store.SaveAsync(settings);

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(settings.LastDatabasePath, loaded.LastDatabasePath);
        Assert.Equal(settings.RecentDatabases, loaded.RecentDatabases);
        Assert.Equal(ThemePreference.Light, loaded.Theme);

        await File.WriteAllTextAsync(path, "not json");
        await Assert.ThrowsAsync<WorkspaceSettingsException>(() => store.LoadAsync());
        Assert.Equal("not json", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task JsonSettingsStore_SaveThemePreservesLastPathAndRecentDatabases()
    {
        string path = Path.Combine(Db.Directory, "theme-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        string first = Path.Combine(Db.Directory, "first.db");
        string second = Path.Combine(Db.Directory, "second.db");
        await store.SaveAsync(new WorkspaceSettings(first, [first, second], ThemePreference.Light));

        await store.SaveThemeAsync(ThemePreference.Dark);

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(first, loaded.LastDatabasePath);
        Assert.Equal([first, second], loaded.RecentDatabases);

        string json = await File.ReadAllTextAsync(path);
        Assert.Contains("\"theme\": \"Dark\"", json);
    }

    [Fact]
    public async Task JsonSettingsStore_MissingOrInvalidThemeDefaultsToSystemWithoutLosingPaths()
    {
        string path = Path.Combine(Db.Directory, "theme-fallback-settings.json");
        string last = Path.Combine(Db.Directory, "last.db");
        string recent = Path.Combine(Db.Directory, "recent.db");

        await File.WriteAllTextAsync(
            path,
            $$"""
              {"lastDatabasePath":"{{last.Replace("\\", "\\\\")}}","recentDatabases":["{{recent.Replace("\\", "\\\\")}}"]}
              """);
        JsonWorkspaceSettingsStore store = new(path);

        WorkspaceSettings missing = await store.LoadAsync();
        Assert.Equal(ThemePreference.System, missing.Theme);
        Assert.Equal(last, missing.LastDatabasePath);
        Assert.Equal([recent], missing.RecentDatabases);

        await File.WriteAllTextAsync(
            path,
            $$"""
              {"lastDatabasePath":"{{last.Replace("\\", "\\\\")}}","recentDatabases":["{{recent.Replace("\\", "\\\\")}}"],"theme":"Bogus"}
              """);

        WorkspaceSettings invalid = await store.LoadAsync();
        Assert.Equal(ThemePreference.System, invalid.Theme);
        Assert.Equal(last, invalid.LastDatabasePath);
        Assert.Equal([recent], invalid.RecentDatabases);
    }

    [Fact]
    public async Task RememberingADatabase_PreservesTheStoredTheme()
    {
        string secondPath = Path.Combine(Db.Directory, "theme-remember.db");
        await Db.Workspace.SaveThemeAsync(ThemePreference.Dark);

        await Db.Workspace.CreateAsync(secondPath);

        WorkspaceSettings settings = await Db.Workspace.GetSettingsAsync();
        Assert.Equal(ThemePreference.Dark, settings.Theme);
        Assert.Equal(secondPath, settings.LastDatabasePath);
    }

    [Fact]
    public async Task JsonSettingsStore_RoundTripsBothZoomLevels()
    {
        string path = Path.Combine(Db.Directory, "zoom-settings.json");
        JsonWorkspaceSettingsStore store = new(path);

        await store.SaveZoomAsync(1.4, 0.6);

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(1.4, loaded.TreeZoom);
        Assert.Equal(0.6, loaded.DetailZoom);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public async Task JsonSettingsStore_AnOlderFileWithoutZoomMembers_Loads100Percent()
    {
        string path = Path.Combine(Db.Directory, "older-zoom-settings.json");
        string last = Path.Combine(Db.Directory, "last.db");
        await File.WriteAllTextAsync(
            path,
            $$"""
              {"lastDatabasePath":"{{last.Replace("\\", "\\\\")}}","recentDatabases":[],"theme":"Dark"}
              """);
        JsonWorkspaceSettingsStore store = new(path);

        WorkspaceSettings loaded = await store.LoadAsync();

        Assert.Equal(1.0, loaded.TreeZoom);
        Assert.Equal(1.0, loaded.DetailZoom);
        Assert.Equal(last, loaded.LastDatabasePath);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.4)]
    [InlineData(0.55)]
    [InlineData(1.15)]
    [InlineData(1.99)]
    [InlineData(2.5)]
    [InlineData(-1.0)]
    public async Task JsonSettingsStore_AnInvalidPersistedZoom_FallsBackTo100Percent(double zoom)
    {
        string path = Path.Combine(
            Db.Directory,
            $"invalid-zoom-{zoom.ToString("R", CultureInfo.InvariantCulture).Replace('.', '_')}.json");
        string value = zoom.ToString("R", CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(
            path,
            $$"""{"treeZoom":{{value}},"detailZoom":{{value}},"theme":"Light"}""");
        JsonWorkspaceSettingsStore store = new(path);

        WorkspaceSettings loaded = await store.LoadAsync();

        Assert.Equal(1.0, loaded.TreeZoom);
        Assert.Equal(1.0, loaded.DetailZoom);
        Assert.Equal(ThemePreference.Light, loaded.Theme);
    }

    [Fact]
    public async Task JsonSettingsStore_ANonNumericZoomString_DoesNotDiscardTheRestOfTheFile()
    {
        string path = Path.Combine(Db.Directory, "bad-zoom-string-settings.json");
        string last = Path.Combine(Db.Directory, "bad-zoom-last.db");
        string escaped = last.Replace("\\", "\\\\");
        await File.WriteAllTextAsync(
            path,
            $$"""
              {"lastDatabasePath":"{{escaped}}","recentDatabases":["{{escaped}}"],"theme":"Dark","treeZoom":"150%","detailZoom":"1.5"}
              """);
        JsonWorkspaceSettingsStore store = new(path);

        WorkspaceSettings loaded = await store.LoadAsync();

        Assert.Equal(last, loaded.LastDatabasePath);
        Assert.Equal([last], loaded.RecentDatabases);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(1.0, loaded.TreeZoom);
        Assert.Equal(1.5, loaded.DetailZoom);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("{\"value\":1.5}")]
    [InlineData("[1.5]")]
    public async Task JsonSettingsStore_ANonNumericZoomToken_DoesNotDiscardTheRestOfTheFile(
        string zoomToken)
    {
        string path = Path.Combine(Db.Directory, $"structured-zoom-{Guid.NewGuid():N}.json");
        string last = Path.Combine(Db.Directory, "structured-zoom-last.db");
        string escaped = last.Replace("\\", "\\\\");
        await File.WriteAllTextAsync(
            path,
            $$"""
              {"lastDatabasePath":"{{escaped}}","recentDatabases":["{{escaped}}"],"theme":"Dark","treeZoom":{{zoomToken}},"detailZoom":1.5}
              """);
        JsonWorkspaceSettingsStore store = new(path);

        WorkspaceSettings loaded = await store.LoadAsync();

        Assert.Equal(last, loaded.LastDatabasePath);
        Assert.Equal([last], loaded.RecentDatabases);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(1.0, loaded.TreeZoom);
        Assert.Equal(1.5, loaded.DetailZoom);
    }

    [Fact]
    public async Task JsonSettingsStore_SaveZoomNormalizesCallerValuesBeforeWriting()
    {
        string path = Path.Combine(Db.Directory, "normalized-zoom-settings.json");
        JsonWorkspaceSettingsStore store = new(path);

        await store.SaveZoomAsync(1.06, 2.5);

        string json = await File.ReadAllTextAsync(path);
        Assert.Contains("\"treeZoom\": 1.1", json);
        Assert.Contains("\"detailZoom\": 2", json);

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(1.1, loaded.TreeZoom);
        Assert.Equal(2.0, loaded.DetailZoom);

        // Non-finite and out-of-range values are normalized before they reach
        // the JSON writer.
        await store.SaveZoomAsync(double.NaN, 0);

        WorkspaceSettings sanitized = await store.LoadAsync();
        Assert.Equal(1.0, sanitized.TreeZoom);
        Assert.Equal(0.5, sanitized.DetailZoom);
    }

    [Fact]
    public async Task JsonSettingsStore_AFailedReplace_DeletesTheTemporaryFile()
    {
        string path = Path.Combine(Db.Directory, "settings-as-directory.json");
        Directory.CreateDirectory(path);
        JsonWorkspaceSettingsStore store = new(path);

        try
        {
            // The temporary file is written first, then the move fails because
            // the destination is a directory.
            await Assert.ThrowsAnyAsync<Exception>(() => store.SaveZoomAsync(1.5, 0.8));

            Assert.False(File.Exists(path + ".tmp"));
            Assert.True(Directory.Exists(path));
        }
        finally
        {
            Directory.Delete(path);
        }
    }

    [Fact]
    public async Task JsonSettingsStore_ALockedReplace_KeepsTheRealFileAndLeavesNoTemporaryFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            // FileShare.None is enforced reliably by the Windows provider; a
            // Unix rename would replace an open file.
            return;
        }

        string path = Path.Combine(Db.Directory, "locked-atomic-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        string last = Path.Combine(Db.Directory, "locked-atomic.db");
        await store.SaveAsync(new WorkspaceSettings(last, [last], ThemePreference.Light, 1.1, 0.9));
        byte[] before = await File.ReadAllBytesAsync(path);

        await using (FileStream held = new(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => store.SaveZoomAsync(1.8, 0.6));
        }

        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(1.1, loaded.TreeZoom);
        Assert.Equal(0.9, loaded.DetailZoom);
        Assert.Equal(last, loaded.LastDatabasePath);
    }

    [Fact]
    public async Task JsonSettingsStore_SaveZoomPreservesLastPathRecentDatabasesAndTheme()
    {
        string path = Path.Combine(Db.Directory, "zoom-preserve-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        string first = Path.Combine(Db.Directory, "first.db");
        string second = Path.Combine(Db.Directory, "second.db");
        await store.SaveAsync(new WorkspaceSettings(first, [first, second], ThemePreference.Dark));

        await store.SaveZoomAsync(1.7, 0.5);

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(first, loaded.LastDatabasePath);
        Assert.Equal([first, second], loaded.RecentDatabases);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(1.7, loaded.TreeZoom);
        Assert.Equal(0.5, loaded.DetailZoom);
    }

    [Fact]
    public async Task JsonSettingsStore_SaveThemePreservesBothZoomLevels()
    {
        string path = Path.Combine(Db.Directory, "theme-preserves-zoom-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        string last = Path.Combine(Db.Directory, "last.db");
        await store.SaveAsync(new WorkspaceSettings(last, [last], ThemePreference.Light, 1.6, 0.7));

        await store.SaveThemeAsync(ThemePreference.Dark);

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(last, loaded.LastDatabasePath);
        Assert.Equal(1.6, loaded.TreeZoom);
        Assert.Equal(0.7, loaded.DetailZoom);
    }

    [Fact]
    public async Task RememberingADatabase_PreservesTheStoredZoomLevels()
    {
        string secondPath = Path.Combine(Db.Directory, "zoom-remember.db");
        await Db.Workspace.SaveZoomAsync(1.3, 0.6);

        await Db.Workspace.CreateAsync(secondPath);

        WorkspaceSettings settings = await Db.Workspace.GetSettingsAsync();
        Assert.Equal(1.3, settings.TreeZoom);
        Assert.Equal(0.6, settings.DetailZoom);
        Assert.Equal(secondPath, settings.LastDatabasePath);
    }

    [Fact]
    public async Task JsonSettingsStore_WritesThroughATemporaryFileAndLeavesTheOldFileIntactOnFailure()
    {
        string path = Path.Combine(Db.Directory, "atomic-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        string last = Path.Combine(Db.Directory, "atomic.db");
        await store.SaveAsync(new WorkspaceSettings(last, [last], ThemePreference.Light, 1.1, 0.9));
        byte[] before = await File.ReadAllBytesAsync(path);

        // Block the sibling temporary path. A direct write would have truncated
        // the real file; the temporary-file write must fail before the move.
        string temporaryPath = path + ".tmp";
        Directory.CreateDirectory(temporaryPath);

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => store.SaveZoomAsync(1.8, 0.6));
        }
        finally
        {
            Directory.Delete(temporaryPath);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(path));

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(1.1, loaded.TreeZoom);
        Assert.Equal(0.9, loaded.DetailZoom);
        Assert.Equal(last, loaded.LastDatabasePath);
    }

    [Fact]
    public async Task OpenAsync_ReadOnly_WithAnActiveWal_ReadsCommittedDataAndLeavesTheSidecarsInPlace()
    {
        Guid box = await Db.AddContainerAsync("Live shelf", ReservedContainers.MainId);

        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        // A writer that keeps WAL hot: its last commit still lives in the -wal
        // file while the read-only workspace is opened, so the reader takes the
        // ordinary read-only branch rather than the immutable snapshot.
        await using SqliteConnection writer = new(
            new SqliteConnectionStringBuilder
            {
                DataSource = Db.DatabasePath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString());
        await writer.OpenAsync();

        await using (SqliteCommand rename = writer.CreateCommand())
        {
            rename.CommandText = "UPDATE Containers SET Name = 'Renamed by the writer' WHERE Id = $id;";
            rename.Parameters.AddWithValue("$id", box);
            Assert.Equal(1, await rename.ExecuteNonQueryAsync());
        }

        Assert.True(File.Exists(Db.DatabasePath + "-wal"));
        Assert.True(File.Exists(Db.DatabasePath + "-shm"));

        byte[] databaseBefore = await ReadFileAlongsideTheWriterAsync(Db.DatabasePath);
        string[] filesBefore = GetDirectoryFileNames();

        await Db.Workspace.OpenAsync(Db.DatabasePath, remember: false, readOnly: true);

        Assert.True(Db.Locator.IsReadOnly);

        // The uncheckpointed commit is visible through the read-only connection.
        Assert.Equal("Renamed by the writer", (await Db.GetNodeAsync(box)).Name);

        Assert.Equal(databaseBefore, await ReadFileAlongsideTheWriterAsync(Db.DatabasePath));
        Assert.Equal(filesBefore, GetDirectoryFileNames());
    }

    [Fact]
    public async Task OpenAsync_ReadOnly_LeavesTheDatabaseAndSidecarsUnchanged()
    {
        Guid box = await Db.AddContainerAsync("Read me", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box);

        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        // A cleanly closed WAL database checkpoints its sidecars away, so the
        // read-only open must not create them either.
        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));

        byte[] databaseBefore = await File.ReadAllBytesAsync(Db.DatabasePath);
        string[] filesBefore = GetDirectoryFileNames();

        await Db.Workspace.OpenAsync(Db.DatabasePath, remember: false, readOnly: true);

        // Reads still work, through the read-only connection.
        NodeDetails root = await Db.GetNodeAsync(ReservedContainers.RootId);
        Assert.Equal(ReservedContainers.RootId, root.Id);
        Assert.Contains(await Db.Tree.GetContainerChoicesAsync(), choice => choice.Id == box);
        Assert.True(Db.Locator.IsReadOnly);

        Assert.Equal(databaseBefore, await File.ReadAllBytesAsync(Db.DatabasePath));
        Assert.Equal(filesBefore, GetDirectoryFileNames());
        Assert.False(File.Exists(Db.DatabasePath + "-wal"));
        Assert.False(File.Exists(Db.DatabasePath + "-shm"));
    }

    [Fact]
    public async Task OpenAsync_ReadOnly_WithMissingMigrationHistory_IsRejectedWithoutChangingTheFile()
    {
        await Db.ExecuteSqlAsync("DELETE FROM __EFMigrationsHistory;");
        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        byte[] databaseBefore = await File.ReadAllBytesAsync(Db.DatabasePath);
        string[] filesBefore = GetDirectoryFileNames();

        await Assert.ThrowsAsync<NotAInventoryDatabaseException>(
            () => Db.Workspace.OpenAsync(Db.DatabasePath, remember: false, readOnly: true));

        Assert.Null(Db.Workspace.CurrentDatabasePath);
        Assert.Equal(databaseBefore, await File.ReadAllBytesAsync(Db.DatabasePath));
        Assert.Equal(filesBefore, GetDirectoryFileNames());
        Assert.Empty(Directory.GetFiles(Db.Directory, "inventory.db.bak-*"));
    }

    [Fact]
    public async Task OpenAsync_ReadOnly_RejectsAWriteAtSqlite()
    {
        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);

        await Db.Workspace.OpenAsync(Db.DatabasePath, remember: false, readOnly: true);

        await using InventoryDbContext context = await Db.CreateContextAsync();

        // Defence in depth: the services never write through a read-only
        // workspace, and SQLite refuses the write even if one did.
        await Assert.ThrowsAsync<SqliteException>(
            () => context.Database.ExecuteSqlRawAsync("DELETE FROM ItemFieldValues;"));

        await using InventoryDbContext verify = await Db.CreateContextAsync();
        Assert.Equal(3, await verify.Containers.CountAsync());
    }

    private string[] GetDirectoryFileNames() =>
        Directory.GetFiles(Db.Directory)
            .Select(path => Path.GetFileName(path)!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Reads the database file while a writer still holds it open. Windows
    /// refuses a read-only share against an existing write handle, so the share
    /// mode has to admit the writer.
    /// </summary>
    private static async Task<byte[]> ReadFileAlongsideTheWriterAsync(string path)
    {
        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream buffer = new();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
