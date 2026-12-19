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
/// Real-SQLite tests for <see cref="DatabaseBackupService"/>,
/// <see cref="DatabaseBackup"/>, and
/// <see cref="TransferDestinationGuard.EnsureSafeBackupDestination"/>.
/// </summary>
public sealed class DatabaseBackupServiceTests : DatabaseTest
{
    [Fact]
    public async Task BackupAsync_CreatesConsistentSnapshotIncludingActiveWal_WithoutModifyingOriginal()
    {
        // Hold a read snapshot open on the active database so SQLite keeps
        // subsequent commits in the write-ahead log rather than checkpointing
        // them back into the main database file before the backup runs.
        string walPinConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Db.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();

        await using SqliteConnection walPin = new(walPinConnectionString);
        await walPin.OpenAsync();
        await using SqliteTransaction pinTransaction = walPin.BeginTransaction();
        await using (SqliteCommand pinRead = walPin.CreateCommand())
        {
            pinRead.Transaction = pinTransaction;
            pinRead.CommandText = "SELECT COUNT(*) FROM Containers;";
            _ = await pinRead.ExecuteScalarAsync();
        }

        Guid shelfId = await Db.AddContainerAsync("Backup Shelf", ReservedContainers.MainId);
        Guid boxId = await Db.AddContainerAsync("Backup Box", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync(
            "Backup Beans",
            shelfId,
            quantity: 5,
            minimumQuantity: 2,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await Db.Inventory.MoveItemAsync(itemId, boxId);
        await Db.Inventory.ConsumeItemAsync(itemId, 1.5);

        byte[] attachmentBytes = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37];
        ItemAttachmentView attachment;
        await using (MemoryStream attachmentStream = new(attachmentBytes))
        {
            attachment = await Db.Attachments.AddAsync(
                boxId,
                "manual.pdf",
                "application/pdf",
                attachmentStream,
                itemName: "Manual");
        }

        await Db.AppUsers.CreateAsync("alice", "CorrectHorseBattery99!");
        await Db.Profiles.SetDefaultProfileAsync("electronics-workshop");
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        await Db.ItemSort.SetGlobalSortAsync(ItemSortField.ExpiryDate, SortDirection.Descending);

        FileInfo walInfo = new(Db.DatabasePath + "-wal");
        Assert.True(walInfo.Exists && walInfo.Length > 0, "Expected uncommitted WAL frames on the source database.");

        string beforeSnapshot = await DatabaseSnapshot.CaptureAsync(Db);

        string backupDirectory = Path.Combine(
            Path.GetTempPath(),
            "inventorymanager-tests",
            Guid.NewGuid().ToString("N"));
        string backupPath = Path.Combine(backupDirectory, "nested", "snapshot.db");

        try
        {
            DatabaseBackupResult result = await Db.BackupService.BackupAsync(backupPath);

            Assert.Equal(Path.GetFullPath(backupPath), result.DestinationPath);
            Assert.True(result.BytesWritten > 0);
            Assert.Equal(new FileInfo(backupPath).Length, result.BytesWritten);
            Assert.False(File.Exists(backupPath + ".partial"));

            // Original database remains open, active, and untouched.
            Assert.Equal(Db.DatabasePath, Db.Workspace.CurrentDatabasePath);
            Assert.True(File.Exists(Db.DatabasePath + "-wal"));
            await DatabaseSnapshot.AssertUnchangedAsync(Db, beforeSnapshot);

            // Release the WAL pin now that the backup finished while it was active.
            await pinTransaction.DisposeAsync();
            await walPin.CloseAsync();

            // Open the backed-up file independently as a standalone workspace.
            InventoryDatabaseLocator backupLocator = new();
            InventoryDbContextFactory backupContexts = new(backupLocator);
            JsonWorkspaceSettingsStore backupSettings = new(Path.Combine(backupDirectory, "backup-settings.json"));
            InventoryWorkspace backupWorkspace = new(
                backupLocator,
                backupSettings,
                new DatabaseInitializer(backupContexts, Clock),
                backupContexts);

            try
            {
                await backupWorkspace.OpenAsync(backupPath, remember: false);

                TreeQueryService backupTree = new(backupContexts);
                NodeDetails boxDetails = Assert.IsType<NodeDetails>(await backupTree.GetNodeAsync(boxId));
                Assert.Equal("Backup Box", boxDetails.Name);

                NodeDetails itemDetails = Assert.IsType<NodeDetails>(await backupTree.GetNodeAsync(itemId));
                Assert.Equal("Backup Beans", itemDetails.Name);
                Assert.Equal(3.5, itemDetails.Quantity);
                Assert.Equal(boxId, itemDetails.ParentContainerId);

                ItemAttachmentService backupAttachments = new(backupContexts, Clock);
                using ItemAttachmentContent copiedContent = await backupAttachments.OpenReadAsync(attachment.Id);
                using MemoryStream readBuffer = new();
                await copiedContent.Content.CopyToAsync(readBuffer);
                Assert.Equal("manual.pdf", copiedContent.Attachment.FileName);
                Assert.Equal(attachmentBytes, readBuffer.ToArray());

                MovementLogService backupMovementLog = new(backupContexts);
                MovementLogPage movements = await backupMovementLog.GetEntriesAsync(new MovementLogQuery(Limit: 20));
                Assert.Contains(movements.Entries, entry => entry.NodeId == itemId && entry.ToContainerId == boxId);
                MovementLogVerification verification = await backupMovementLog.VerifyAsync();
                Assert.True(verification.IsIntact);

                AppUserService backupUsers = new(backupContexts, Clock);
                AppUserSummary? authenticated = await backupUsers.AuthenticateAsync("alice", "CorrectHorseBattery99!");
                Assert.NotNull(authenticated);
                Assert.Equal("alice", authenticated.UserName);

                await using InventoryDbContext context = backupContexts.CreateDbContext();
                Assert.Equal(1, await context.ConsumptionLogEntries.CountAsync());
                DatabaseSettings settings = await context.DatabaseSettings
                    .AsNoTracking()
                    .SingleAsync(row => row.Id == DatabaseSettings.SingletonId);
                Assert.Equal("electronics-workshop", settings.DefaultProfileKey);
                Assert.True(settings.VirtualGroupingEnabled);
                Assert.Equal(ItemSortField.ExpiryDate, settings.ItemSortField);
                Assert.Equal(SortDirection.Descending, settings.ItemSortDirection);
            }
            finally
            {
                await backupWorkspace.CloseAsync();
                SqliteTestPools.ClearPool(backupPath);
            }
        }
        finally
        {
            if (Directory.Exists(backupDirectory))
            {
                Directory.Delete(backupDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EnsureSafeBackupDestination_RejectsNullOrWhitespace(string? destination)
    {
        Assert.ThrowsAny<ArgumentException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(destination!, Db.DatabasePath));
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsExistingDirectory()
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(Db.Directory, Db.DatabasePath));

        Assert.Contains("not a directory", exception.Message);
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsTrailingDirectorySeparator()
    {
        string trailingSeparator = Path.Combine(Db.Directory, "nonexistent-sub") + Path.DirectorySeparatorChar;

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(trailingSeparator, Db.DatabasePath));

        Assert.Contains("not a directory", exception.Message);
        Assert.False(Directory.Exists(trailingSeparator));
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsSymlinkFile_WhenSymlinksAreAvailable()
    {
        string target = Path.Combine(Db.Directory, "target.db");
        string symlink = Path.Combine(Db.Directory, "symlink-backup.db");
        File.WriteAllText(target, "target");

        try
        {
            File.CreateSymbolicLink(symlink, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        InventoryRuleException thrown = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(symlink, Db.DatabasePath));

        Assert.Contains("Symbolic links and reparse points", thrown.Message);
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsSymlinkParentDirectory_WhenSymlinksAreAvailable()
    {
        string realDirectory = Path.Combine(Db.Directory, "real-folder");
        string linkDirectory = Path.Combine(Db.Directory, "link-folder");
        Directory.CreateDirectory(realDirectory);

        try
        {
            Directory.CreateSymbolicLink(linkDirectory, realDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        string destination = Path.Combine(linkDirectory, "backup.db");
        InventoryRuleException thrown = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(destination, Db.DatabasePath));

        Assert.Contains("Symbolic links and reparse points", thrown.Message);
    }

    [Theory]
    [InlineData("backup.db:stream")]
    [InlineData("backup.db::$DATA")]
    public void EnsureSafeBackupDestination_RejectsWindowsAlternateDataStreams(string fileName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string destination = Path.Combine(Db.Directory, fileName);

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(destination, Db.DatabasePath));

        Assert.Contains("alternate data stream", exception.Message);
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsSettingsFile()
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(
                InventoryManagerPaths.SettingsPath,
                Db.DatabasePath));

        Assert.Contains("settings file", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public void EnsureSafeBackupDestination_RejectsActiveDatabaseAndSidecars(string suffix)
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(
                Db.DatabasePath + suffix,
                Db.DatabasePath));

        Assert.Contains("active inventory database", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public void EnsureSafeBackupDestination_RejectsRecentDatabaseAndSidecars(string suffix)
    {
        string recentDatabase = Path.Combine(Db.Directory, "recent", "recent.db");

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(
                recentDatabase + suffix,
                Db.DatabasePath,
                [recentDatabase]));

        Assert.Contains("inventory database", exception.Message);
    }

    [Theory]
    [InlineData("copy.db-wal")]
    [InlineData("copy.db-shm")]
    [InlineData("copy.db-journal")]
    [InlineData("copy.sqlite-wal")]
    [InlineData("copy.sqlite-shm")]
    [InlineData("copy.sqlite-journal")]
    [InlineData("copy.sqlite3-wal")]
    [InlineData("copy.sqlite3-shm")]
    [InlineData("copy.sqlite3-journal")]
    [InlineData("copy.db-wal ")]
    [InlineData("copy.sqlite-shm.")]
    [InlineData("copy.sqlite3-journal. ")]
    public void EnsureSafeBackupDestination_RejectsDatabaseSidecarFilenames(string fileName)
    {
        string destination = Path.Combine(Db.Directory, "backups", fileName);

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(destination, Db.DatabasePath));

        Assert.Contains("sidecar", exception.Message);
    }

    [Theory]
    [InlineData("other.db.bak-20260101000000000")]
    [InlineData("other.sqlite.bak-20260101000000000")]
    [InlineData("other.sqlite3.bak-20260101000000000")]
    [InlineData("other.db .bak-20260101000000000")]
    public void EnsureSafeBackupDestination_RejectsAutomaticBackupNames(string fileName)
    {
        string destination = Path.Combine(Db.Directory, "backups", fileName);

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(destination, Db.DatabasePath));

        Assert.Contains("backup", exception.Message);
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsProtectedDatabaseAutomaticBackupNames()
    {
        string recentDatabase = Path.Combine(Db.Directory, "recent", "recent.db");

        InventoryRuleException activeException = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(
                Db.DatabasePath + ".bak-20260101000000000",
                Db.DatabasePath));
        Assert.Contains("backup", activeException.Message);

        InventoryRuleException recentException = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(
                recentDatabase + ".bak-20260101000000000",
                Db.DatabasePath,
                [recentDatabase]));
        Assert.Contains("backup", recentException.Message);
    }

    [Theory]
    [InlineData("other.db", "-wal", 1)]
    [InlineData("other.sqlite", "-shm", 1)]
    [InlineData("other.sqlite3", "-journal", 16)]
    public void EnsureSafeBackupDestination_RejectsExistingDatabaseWithLiveSidecars(
        string databaseFileName,
        string sidecarSuffix,
        int sidecarBytes)
    {
        string directory = Path.Combine(Db.Directory, "live");
        Directory.CreateDirectory(directory);
        string databasePath = Path.Combine(directory, databaseFileName);
        File.WriteAllText(databasePath, "database");
        File.WriteAllBytes(databasePath + sidecarSuffix, new byte[sidecarBytes]);

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(databasePath, Db.DatabasePath));

        Assert.Contains("sidecar", exception.Message);
    }

    [Fact]
    public void EnsureSafeBackupDestination_RejectsWindowsTrailingSpaceAliasOfExistingDatabaseWithLiveSidecars()
    {
        string directory = Path.Combine(Db.Directory, "live-alias");
        Directory.CreateDirectory(directory);
        string databasePath = Path.Combine(directory, "other.db");
        string aliasPath = Path.Combine(directory, "other.db ");
        File.WriteAllText(databasePath, "database");
        File.WriteAllText(databasePath + "-wal", "wal");

        if (!File.Exists(aliasPath))
        {
            File.WriteAllText(aliasPath, "database");
            File.WriteAllText(aliasPath + "-wal", "wal");
        }

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(aliasPath, Db.DatabasePath));

        Assert.Contains("sidecar", exception.Message);
    }

    [Fact]
    public void EnsureSafeBackupDestination_AllowsExistingDatabaseWithZeroByteJournalOnly()
    {
        string directory = Path.Combine(Db.Directory, "idle-journal");
        Directory.CreateDirectory(directory);
        string databasePath = Path.Combine(directory, "previous-backup.db");
        File.WriteAllText(databasePath, "backup");
        File.WriteAllBytes(databasePath + "-journal", []);

        Exception? exception = Record.Exception(
            () => TransferDestinationGuard.EnsureSafeBackupDestination(databasePath, Db.DatabasePath));

        Assert.Null(exception);
    }

    [Fact]
    public async Task BackupAsync_OverwriteFalseFails_AndOverwriteTrueReplacesPreviousBackup()
    {
        string destination = Path.Combine(Db.Directory, "backups", "inventory-copy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(destination, "previous-sentinel");

        await Assert.ThrowsAsync<IOException>(
            () => Db.BackupService.BackupAsync(destination, overwrite: false));

        Assert.Equal("previous-sentinel", await File.ReadAllTextAsync(destination));
        Assert.False(File.Exists(destination + ".partial"));

        Guid boxId = await Db.AddContainerAsync("New Box", ReservedContainers.MainId);
        DatabaseBackupResult result = await Db.BackupService.BackupAsync(destination, overwrite: true);

        Assert.Equal(Path.GetFullPath(destination), result.DestinationPath);
        Assert.True(result.BytesWritten > 0);
        Assert.False(File.Exists(destination + ".partial"));

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite($"Data Source={destination};Mode=ReadOnly;Pooling=False")
            .Options;
        await using InventoryDbContext backupContext = new(options);
        Assert.True(await backupContext.Containers.AsNoTracking().AnyAsync(container => container.Id == boxId));
    }

    [Fact]
    public async Task BackupAsync_WhenCancelled_CleansUpPartialAndPreservesExistingDestination()
    {
        string directory = Path.Combine(Db.Directory, "cancelled");
        Directory.CreateDirectory(directory);
        string newDestination = Path.Combine(directory, "new-backup.db");
        string existingDestination = Path.Combine(directory, "existing-backup.db");
        await File.WriteAllTextAsync(existingDestination, "keep-existing");

        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Db.BackupService.BackupAsync(newDestination, cancellationToken: cts.Token));

        Assert.False(File.Exists(newDestination));
        Assert.Empty(Directory.GetFiles(directory, "*.partial*"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Db.BackupService.BackupAsync(existingDestination, overwrite: true, cancellationToken: cts.Token));

        Assert.Equal("keep-existing", await File.ReadAllTextAsync(existingDestination));
        Assert.Empty(Directory.GetFiles(directory, "*.partial*"));
    }

    [Fact]
    public async Task CopyToAsync_WhenSourceIsInvalidAfterPartialCreation_CleansUpPartialAndSidecars()
    {
        string directory = Path.Combine(Db.Directory, "failed-copy-dir");
        Directory.CreateDirectory(directory);
        string invalidSource = Path.Combine(Db.Directory, "not-a-db.txt");
        string destination = Path.Combine(directory, "failed-copy.db");
        await File.WriteAllTextAsync(invalidSource, "not a sqlite database");

        InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(
            () => DatabaseBackup.CopyToAsync(invalidSource, destination, DatabaseBackupSource.OwnedDatabase, overwrite: true));

        Assert.Contains("not an Inventory Manager database", exception.Message);
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(directory, "*.partial*"));
    }

    [Fact]
    public async Task CopyToAsync_SucceedsWhenLegacyPartialExists_AndRevalidatesDestinationBeforeMove()
    {
        string directory = Path.Combine(Db.Directory, "preexisting-partial");
        Directory.CreateDirectory(directory);
        string destination = Path.Combine(directory, "snapshot.db");
        string legacyPartial = destination + ".partial";
        await File.WriteAllTextAsync(legacyPartial, "unrelated-partial");

        await DatabaseBackup.CopyToAsync(Db.DatabasePath, destination, DatabaseBackupSource.OwnedDatabase, overwrite: true);

        Assert.True(File.Exists(destination));
        Assert.Equal("unrelated-partial", await File.ReadAllTextAsync(legacyPartial));
        Assert.Empty(Directory.GetFiles(directory, "snapshot.db.partial-*"));

        string blockedDestination = Path.Combine(directory, "blocked.db");
        int validationCalls = 0;
        InventoryRuleException validationFailure = await Assert.ThrowsAsync<InventoryRuleException>(
            () => DatabaseBackup.CopyToAsync(
                Db.DatabasePath,
                blockedDestination,
                DatabaseBackupSource.OwnedDatabase,
                overwrite: true,
                validateDestination: () =>
                {
                    validationCalls++;
                    if (validationCalls == 2)
                    {
                        throw new InventoryRuleException("Destination changed during backup.");
                    }
                }));

        Assert.Equal(2, validationCalls);
        Assert.Contains("Destination changed during backup.", validationFailure.Message);
        Assert.False(File.Exists(blockedDestination));
        Assert.Empty(Directory.GetFiles(directory, "blocked.db.partial-*"));
    }

    [Fact]
    public async Task BackupAsync_WhenWorkspaceIsUnopenedOrClosed_ThrowsInvalidOperationException()
    {
        await using TestDatabase unopened = TestDatabase.Create(Clock);
        string destination = Path.Combine(unopened.Directory, "backup.db");

        InvalidOperationException unopenedException = await Assert.ThrowsAsync<InvalidOperationException>(
            () => unopened.BackupService.BackupAsync(destination));
        Assert.Contains("No inventory database is open", unopenedException.Message);

        await Db.Workspace.CloseAsync();

        InvalidOperationException closedException = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Db.BackupService.BackupAsync(destination));
        Assert.Contains("No inventory database is open", closedException.Message);
    }
}
