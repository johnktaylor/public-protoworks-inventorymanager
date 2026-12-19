using System.Security.Cryptography;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Importing another Inventory Manager SQLite database: re-homing, id remapping,
/// schema checks, and the guarantee that the source is only ever read.
/// </summary>
public sealed class ExternalDatabaseImportTests : DatabaseTest
{
    [Fact]
    public async Task ImportDatabase_AttachesSourceContentUnderUnallocated_AndLeavesTheSourceUnchanged()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid sourceBoxId = await source.AddContainerAsync("Source box", ReservedContainers.MainId);
        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);

        ImportResult result = await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.Equal(3, result.Containers);
        Assert.Equal(2, result.Items);

        IReadOnlyList<NodeSummary> unallocated = await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        NodeSummary importedMain = Assert.Single(
            unallocated,
            child => child.Kind == NodeKind.Container && child.Name == ReservedContainers.MainName);
        Assert.NotEqual(ReservedContainers.MainId, importedMain.Id);

        Assert.Contains(
            unallocated,
            child => child.Kind == NodeKind.Item && child.Name == "Loose gear");

        IReadOnlyList<NodeSummary> importedChildren = await Db.Tree.GetChildrenAsync(importedMain.Id);
        Assert.Contains(importedChildren, child => child.Id == sourceBoxId);

        NodeSummary storage = Assert.Single(importedChildren, child => child.Name == "Storage");
        Assert.Contains(
            await Db.Tree.GetChildrenAsync(storage.Id),
            child => child.Name == "Source beans");

        Assert.Empty(await Db.Tree.GetChildrenAsync(ReservedContainers.MainId));
        Assert.Equal(3, await CountReservedAsync());

        // Reading the source through a dedicated read-only context must not
        // change a single row.
        await using InventoryDbContext targetCheck = await Db.CreateContextAsync();
        Assert.Equal(2, await targetCheck.ItemFieldValues.CountAsync());
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
    }

    [Fact]
    public async Task ImportDatabase_PreservesABuiltInIconWhenTheTargetHasNoOverride()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlInterpolatedAsync(
            $"UPDATE ContainerTypes SET IconKey = 'tent' WHERE Id = {TestInventory.ContainerTypeId("Household")};");

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.Equal(
            "tent",
            Assert.Single(
                await Db.Types.GetContainerTypesAsync(),
                type => type.Name == "Household").IconKey);
    }

    [Fact]
    public async Task ImportDatabase_PreservesUserTypeIcons()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid containerTypeId = await source.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Tent vault",
            [],
            IconKey: "tent"));
        Guid itemTypeId = await source.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Wrench gear",
            ItemKind.Equipment,
            [],
            IconKey: "wrench"));
        await source.AddContainerAsync(
            "Icon vault",
            ReservedContainers.MainId,
            containerTypeId);
        await source.AddItemAsync(
            "Icon wrench",
            ReservedContainers.MainId,
            itemTypeId);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.Equal(
            "tent",
            Assert.Single(
                await Db.Types.GetContainerTypesAsync(),
                type => type.Name == "Tent vault").IconKey);
        Assert.Equal(
            "wrench",
            Assert.Single(
                await Db.Types.GetItemTypesAsync(),
                type => type.Name == "Wrench gear").IconKey);
    }

    [Fact]
    public async Task ImportDatabase_IntoAPopulatedTarget_RemapsIdsAndLeavesExistingRecordsUntouched()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid targetContainer = await Db.AddContainerAsync("Target box", ReservedContainers.MainId);
        Guid targetItem = await Db.AddItemAsync("Target beans", targetContainer);
        NodeDetails targetItemBefore = await Db.GetNodeAsync(targetItem);

        Guid sourceBoxId = await source.AddContainerAsync("Source box", ReservedContainers.MainId);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedBox = Assert.Single(choices, choice => choice.Name == "Source box");
        Assert.NotEqual(sourceBoxId, importedBox.Id);

        ContainerChoice importedMain = Assert.Single(
            choices,
            choice => choice.Name == ReservedContainers.MainName &&
                      choice.Id != ReservedContainers.MainId &&
                      choice.ParentContainerId == ReservedContainers.UnallocatedId);
        Assert.Equal(ReservedContainers.UnallocatedId, importedMain.ParentContainerId);
        Assert.Equal(importedMain.Id, importedBox.ParentContainerId);

        NodeSummary storage = Assert.Single(
            await Db.Tree.GetChildrenAsync(importedMain.Id),
            child => child.Name == "Storage");
        NodeSummary importedItem = Assert.Single(
            await Db.Tree.GetChildrenAsync(storage.Id),
            child => child.Name == "Source beans");
        Assert.Equal(storage.Id, (await Db.GetNodeAsync(importedItem.Id)).ParentContainerId);

        // Existing target rows keep their ids, parent, and values.
        NodeDetails targetItemAfter = await Db.GetNodeAsync(targetItem);
        Assert.Equal(targetItemBefore.Name, targetItemAfter.Name);
        Assert.Equal(targetContainer, targetItemAfter.ParentContainerId);
        Assert.Equal(targetItemBefore.FieldValues.ToArray(), targetItemAfter.FieldValues.ToArray());
        Assert.NotNull(await Db.Tree.GetNodeAsync(targetContainer));
    }

    [Fact]
    public async Task ImportDatabase_OfTheOpenDatabaseItself_IsRejected()
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(Db.DatabasePath));

        Assert.Contains("same file", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task ImportDatabase_OfAnEquivalentPath_IsRejectedAsTheSameFile()
    {
        string equivalent = Path.Combine(Db.Directory, ".", "inventory.db");

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(equivalent));

        Assert.Contains("same file", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_OfASymlinkToTheTarget_IsRejectedWhenSymlinksAreAvailable()
    {
        string link = Path.Combine(Db.Directory, "target-link.db");

        try
        {
            File.CreateSymbolicLink(link, Db.DatabasePath);
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            // Creating symlinks needs a privilege on this machine; the
            // equivalent-path test still covers canonical path comparison.
            return;
        }

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(link));

        Assert.Contains("same file", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_OfAPathThroughASymlinkedDirectory_IsRejectedWhenAvailable()
    {
        string linkRoot = Path.Combine(
            Path.GetTempPath(),
            "inventorymanager-links",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(linkRoot)!);

        try
        {
            Directory.CreateSymbolicLink(linkRoot, Db.Directory);
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            // Directory symlinks need a privilege on this machine.
            return;
        }

        try
        {
            string linked = Path.Combine(linkRoot, Path.GetFileName(Db.DatabasePath));

            ImportException exception = await Assert.ThrowsAsync<ImportException>(
                () => Db.Importer.ImportDatabaseAsync(linked));

            Assert.Contains("same file", exception.Message);
        }
        finally
        {
            try
            {
                Directory.Delete(linkRoot);
            }
            catch (IOException)
            {
                // The link itself is the only thing to clean up.
            }
            catch (UnauthorizedAccessException)
            {
                // Same.
            }
        }
    }

    [Fact]
    public async Task ImportDatabase_OfACaseVariedPath_IsRejectedOnCaseInsensitivePlatforms()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        string varied = Path.Combine(
            Db.Directory,
            Path.GetFileName(Db.DatabasePath).ToUpperInvariant());

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(varied));

        Assert.Contains("same file", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_OfAForeignSqliteFile_IsRejectedAndChangesNothing()
    {
        string foreign = Path.Combine(Db.Directory, "foreign.db");
        await using (SqliteConnection connection = new($"Data Source={foreign};Mode=ReadWriteCreate"))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE SomethingElse (Id INTEGER PRIMARY KEY);";
            await command.ExecuteNonQueryAsync();
        }

        string foreignBefore = await HashAsync(foreign);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(foreign));

        Assert.Contains("not an Inventory Manager database", exception.Message);
        Assert.DoesNotContain(Db.Directory, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(foreignBefore, await HashAsync(foreign));
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAViewMasqueradingAsATable_IsRejectedWithoutReadingIt()
    {
        // A tiny file can define an expected table as a view whose text is
        // synthesised on demand. The reader must reject the object before any
        // row is materialised.
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync("DROP TABLE ItemNotes;");
        await source.ExecuteSqlAsync(
            "CREATE VIEW ItemNotes AS SELECT " +
            $"'00000000-0000-0000-0000-000000000000' AS ItemId, " +
            "printf('%.*c', 1000000, 'x') AS Text, " +
            "'2026-01-01T00:00:00.0000000Z' AS CreatedAt, " +
            "'2026-01-01T00:00:00.0000000Z' AS UpdatedAt;");

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("missing the expected table 'ItemNotes'", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_WithAGeneratedColumnProducingHugeText_IsRejectedBeforeAnyLengthProbe()
    {
        // A real table with a generated column synthesises a value many times
        // larger than the file that defines it. The reader must refuse the table
        // shape before it runs a length aggregate over the value.
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync("DROP TABLE ItemNotes;");
        await source.ExecuteSqlAsync(
            "CREATE TABLE ItemNotes (" +
            "ItemId TEXT NOT NULL PRIMARY KEY, " +
            "Text TEXT GENERATED ALWAYS AS (hex(zeroblob(20000))) VIRTUAL, " +
            "CreatedAt TEXT NOT NULL, " +
            "UpdatedAt TEXT NOT NULL);");

        await using (InventoryDbContext verify = await source.CreateContextAsync())
        {
            // The expression only runs for a row, so insert one and prove the
            // crafted table really does synthesise a value far larger than the
            // file that defines it.
            await verify.Database.ExecuteSqlRawAsync(
                "INSERT INTO ItemNotes (ItemId, CreatedAt, UpdatedAt) VALUES " +
                "('11111111-1111-1111-1111-111111111111', '2026-01-01', '2026-01-01');");

            long? generated = await verify.Database
                .SqlQueryRaw<long?>("SELECT MAX(LENGTH(Text)) AS \"Value\" FROM ItemNotes")
                .SingleAsync();
            Assert.Equal(40000, generated);
        }

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("generated", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportDatabase_WithAGeneratedHistoryTable_IsRejectedBeforeReadingIt()
    {
        // Identity is read from __EFMigrationsHistory, so its shape must be
        // verified before EF selects from it. A generated column can amplify a
        // tiny file into a huge value during that read.
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync("DROP TABLE __EFMigrationsHistory;");
        await source.ExecuteSqlAsync(
            "CREATE TABLE __EFMigrationsHistory (" +
            "MigrationId TEXT NOT NULL PRIMARY KEY, " +
            "ProductVersion TEXT NOT NULL, " +
            "Huge TEXT GENERATED ALWAYS AS (hex(zeroblob(20000))) VIRTUAL);");

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("virtual or generated table", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_WithAFloodedMigrationHistory_IsRejectedAndChangesNothing()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync(
            "WITH RECURSIVE flood(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM flood WHERE n < 1001) " +
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
            "SELECT '20260101000000_Flood' || n, '10.0.0' FROM flood;");

        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("migration history", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAnOverlongMigrationId_IsRejectedAndChangesNothing()
    {
        await using TestDatabase source = await CreateSourceAsync();

        // 600 characters: over the bounded id length, but only one history row.
        await source.ExecuteSqlAsync(
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
            "VALUES (hex(zeroblob(300)), '10.0.0');");

        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("migration history", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAVirtualTableMasqueradingAsATable_IsRejected()
    {
        // A virtual table also registers in sqlite_master with type = 'table'.
        // It must be refused before the reader queries it.
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync("DROP TABLE ItemNotes;");
        await source.ExecuteSqlAsync(
            "CREATE VIRTUAL TABLE ItemNotes USING fts5(Text);");

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("virtual or generated table", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_OfANonSqliteFile_IsRejectedAndChangesNothing()
    {
        string corrupt = Path.Combine(Db.Directory, "corrupt.db");
        await File.WriteAllTextAsync(corrupt, "this is not a SQLite database");

        string corruptBefore = await HashAsync(corrupt);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(corrupt));

        Assert.Contains("not an Inventory Manager database", exception.Message);
        Assert.Equal(corruptBefore, await HashAsync(corrupt));
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAnUndefinedItemKind_IsRejected()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlIgnoringChecksAsync(
            $"UPDATE ItemTypes SET Kind = '99' WHERE Id = {TestInventory.CannedFoodTypeId};");

        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("unsupported kind", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAnUndefinedFieldType_IsRejected()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlIgnoringChecksAsync(
            $"UPDATE ItemFieldDefinitions SET FieldType = '99' WHERE Id = {TestInventory.BrandFieldId};");

        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("unsupported field type", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_OfALockedSource_ReportsAReadFailure()
    {
        if (!OperatingSystem.IsWindows())
        {
            // The Windows sharing model makes this deterministic.
            return;
        }

        await using TestDatabase source = await CreateSourceAsync();
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        await using FileStream held = new(
            source.DatabasePath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("could not be read", exception.Message);
        Assert.DoesNotContain("not an Inventory Manager database", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_OfASourceWithAHotJournal_IsRejectedAndLeavesItUntouched()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        // A rollback journal means an unfinished write. Recovery would modify
        // the source, so the import must refuse it instead of reading it as an
        // immutable file.
        string journal = source.DatabasePath + "-journal";
        await File.WriteAllTextAsync(journal, "unfinished transaction");
        string sourceBefore = await HashAsync(source.DatabasePath);
        string journalBefore = await HashAsync(journal);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("unfinished transaction", exception.Message);
        Assert.Equal(sourceBefore, await HashAsync(source.DatabasePath));
        Assert.Equal(journalBefore, await HashAsync(journal));
        Assert.False(File.Exists(source.DatabasePath + "-wal"));
        Assert.False(File.Exists(source.DatabasePath + "-shm"));
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_FromAWALWithoutShm_IsRejectedAndLeavesTheSourceUntouched()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        string walPath = source.DatabasePath + "-wal";
        string shmPath = source.DatabasePath + "-shm";
        string savedWal = Path.Combine(Db.Directory, "saved.wal");

        // Save the WAL bytes while a committed write is open, then close. The
        // close checkpoints and removes both sidecars; putting the WAL back
        // without the -shm recreates the crashed-writer state that makes a
        // read-only open create a shared-memory file in the source directory.
        await using (SqliteConnection connection = new(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = source.DatabasePath,
                             Pooling = false,
                         }.ToString()))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE Containers SET Name = Name;";
            await command.ExecuteNonQueryAsync();
            File.Copy(walPath, savedWal, overwrite: true);
        }

        File.Copy(savedWal, walPath, overwrite: true);
        File.Delete(savedWal);
        File.Delete(shmPath);

        string sourceBefore = await HashAsync(source.DatabasePath);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("write-ahead log without its shared-memory file", exception.Message);
        Assert.Equal(sourceBefore, await HashAsync(source.DatabasePath));
        Assert.False(File.Exists(shmPath));
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_OfASourceWithAZeroLengthJournal_ImportsSuccessfully()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid sourceBoxId = await source.AddContainerAsync("Zero journal box", ReservedContainers.MainId);
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        // A clean close can leave an empty journal behind. SQLite ignores it, so
        // only a non-empty journal (the test above) means an unfinished write.
        await File.WriteAllBytesAsync(source.DatabasePath + "-journal", []);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        IReadOnlyList<NodeSummary> unallocated = await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        NodeSummary importedMain = Assert.Single(
            unallocated,
            child => child.Kind == NodeKind.Container && child.Name == ReservedContainers.MainName);

        IReadOnlyList<NodeSummary> importedChildren = await Db.Tree.GetChildrenAsync(importedMain.Id);
        Assert.Contains(importedChildren, child => child.Id == sourceBoxId);
    }

    [Fact]
    public async Task ImportDatabase_WithAControlCharacterInANodeName_IsRejectedSafely()
    {
        await using TestDatabase source = await CreateSourceAsync();

        // A hostile node name would otherwise reach the desktop dialog and MCP
        // error text as a terminal escape sequence.
        await source.ExecuteSqlAsync(
            "UPDATE Containers SET Name = 'evil' || char(7) || 'box' " +
            "WHERE Name = 'Storage';");

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("control or format characters", exception.Message);
        Assert.DoesNotContain(exception.Message, char.IsControl);
    }

    [Fact]
    public async Task ImportDatabase_WithAControlCharacterInAnAttachmentFileName_ReportsItSafely()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid boxId = await source.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        ItemAttachmentView attachment = await source.Attachments.AddAsync(
            boxId, "kit.txt", null, new MemoryStream([1, 2, 3]));

        // A hostile source row: a name with control characters and a declared
        // length that does not match the stored blob, so the reader reports it
        // before the validator ever sees the name.
        await source.ExecuteSqlInterpolatedAsync($"""
            UPDATE ItemAttachments
            SET FileName = 'evil' || char(7) || 'name.txt', Length = 1
            WHERE ItemId = {attachment.Id};
            """);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("bytes but declares", exception.Message);
        Assert.Contains("evil", exception.Message);
        Assert.DoesNotContain(exception.Message, char.IsControl);
    }

    [Fact]
    public async Task ImportDatabase_WithANonNumericEnumValue_IsRejectedAsInvalidData()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlIgnoringChecksAsync(
            $"UPDATE ItemTypes SET Kind = 'Bogus' WHERE Id = {TestInventory.CannedFoodTypeId};");

        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("invalid data", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAMalformedDate_IsRejectedAsInvalidData()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync(
            "UPDATE Items SET ExpiryDate = 'not-a-date' WHERE Id = (SELECT Id FROM Items LIMIT 1);");

        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("invalid data", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAMalformedGuid_IsRejectedAsInvalidData()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync(
            "UPDATE ItemFieldValues SET Id = 'not-a-guid' " +
            "WHERE Id = (SELECT Id FROM ItemFieldValues LIMIT 1);");

        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("invalid data", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAnUnsupportedSchemaVersion_IsRejectedAndChangesNothing()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync("DELETE FROM __EFMigrationsHistory;");
        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("unsupported schema version", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithAMissingSourceFile_IsRejected()
    {
        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(Path.Combine(Db.Directory, "missing.db")));

        Assert.Contains("was not found", exception.Message);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task ImportDatabase_LeavesTheSourceDataUnchanged()
    {
        await using TestDatabase source = await CreateSourceAsync();
        string before = await DatabaseSnapshot.CaptureAsync(source);

        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        await source.Workspace.OpenAsync(source.DatabasePath);

        // The online backup may create or touch SQLite's shared-memory sidecar,
        // but no row in the source database may change.
        await DatabaseSnapshot.AssertUnchangedAsync(source, before);
    }

    [Fact]
    public async Task ImportDatabase_FromALiveWalSource_UsesAConsistentSnapshot()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid liveBox = await source.AddContainerAsync("Live WAL box", ReservedContainers.MainId);

        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        Assert.Contains(choices, choice => choice.Name == "Live WAL box");
        Assert.Contains(choices, choice => choice.Name == "Storage");
    }

    [Fact]
    public async Task ImportDatabase_AcceptsASourceWithConsumptionLogRowsAndIgnoresItsLog()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid consumedItemId = await source.AddItemAsync(
            "Consumed beans",
            ReservedContainers.MainId,
            quantity: 10);
        await source.Inventory.ConsumeItemAsync(consumedItemId, 2.5);

        await using (InventoryDbContext sourceContext = await source.CreateContextAsync())
        {
            Assert.Equal(1, await sourceContext.ConsumptionLogEntries.CountAsync());
        }

        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);

        ImportResult result = await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.Equal(2, result.Containers);
        Assert.Equal(3, result.Items);

        // The import accepted the source's current migration set. The log is
        // local-only history: nothing was copied into the target, and the
        // source's own row and the rest of the file are untouched.
        await using InventoryDbContext targetContext = await Db.CreateContextAsync();
        Assert.Equal(0, await targetContext.ConsumptionLogEntries.CountAsync());

        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
    }

    [Fact]
    public async Task ImportDatabase_WithPreExistingTargetConsumptionEntries_LeavesThemUnchangedAndIgnoresTheSourceLog()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid sourceItemId = await source.AddItemAsync(
            "Consumed beans",
            ReservedContainers.MainId,
            quantity: 10);
        await source.Inventory.ConsumeItemAsync(sourceItemId, 2.5);

        // The target already has its own local history before the import.
        Guid targetItemId = await Db.AddItemAsync("Target beans", quantity: 10);
        await Db.Inventory.ConsumeItemAsync(targetItemId, 1.5);
        string targetLogBefore = await DatabaseSnapshot.CaptureConsumptionLogAsync(Db);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        // The target's own entries are local history and survive the import;
        // the source's entry is ignored and its own log is untouched.
        Assert.Equal(targetLogBefore, await DatabaseSnapshot.CaptureConsumptionLogAsync(Db));

        await using InventoryDbContext sourceContext = await source.CreateContextAsync();
        Assert.Equal(1, await sourceContext.ConsumptionLogEntries.CountAsync());
    }

    [Fact]
    public async Task ImportDatabase_RejectsASourceWithAnUnsupportedMigrationHistory()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync(
            "DELETE FROM __EFMigrationsHistory; " +
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
            "VALUES ('20261029211817_LegacyPreRelease', '10.0.0');");
        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);
        string targetBefore = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("unsupported schema version", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, targetBefore);
    }

    [Fact]
    public async Task ImportDatabase_PreservesTheMinimumQuantity()
    {
        await using TestDatabase source = await CreateSourceAsync();
        Guid sourceBoxId = await source.AddContainerAsync("Minimum box", ReservedContainers.MainId);
        await source.AddItemAsync("Minimum beans", sourceBoxId, quantity: 2, minimumQuantity: 7);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        NodeDetails imported = await FindImportedItemAsync("Minimum beans");
        Assert.Equal(7, imported.MinimumQuantity);
        Assert.Equal(2, imported.Quantity);
    }

    [Fact]
    public async Task ImportDatabase_WithOversizedVirtualGroupingModeText_IsRejectedByTextBudget()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync(
            "PRAGMA ignore_check_constraints = ON; " +
            "UPDATE Containers SET VirtualGroupingMode = printf('%.*c', 64, 'x') " +
            "WHERE Id = (SELECT Id FROM Containers LIMIT 1);");

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("longer than 32 characters", exception.Message);
    }

    [Fact]
    public async Task ImportDatabase_WithOversizedItemSortFieldOrDirectionText_IsRejectedByTextBudget()
    {
        await using TestDatabase sourceField = await CreateSourceAsync();
        await sourceField.ExecuteSqlAsync(
            "PRAGMA ignore_check_constraints = ON; " +
            "UPDATE Containers SET ItemSortField = printf('%.*c', 64, 'x') " +
            "WHERE Id = (SELECT Id FROM Containers LIMIT 1);");

        ImportException fieldException = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(sourceField.DatabasePath));
        Assert.Contains("longer than 32 characters", fieldException.Message);

        await using TestDatabase sourceDirection = await CreateSourceAsync();
        await sourceDirection.ExecuteSqlAsync(
            "PRAGMA ignore_check_constraints = ON; " +
            "UPDATE Containers SET ItemSortDirection = printf('%.*c', 64, 'x') " +
            "WHERE Id = (SELECT Id FROM Containers LIMIT 1);");

        ImportException directionException = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(sourceDirection.DatabasePath));
        Assert.Contains("longer than 32 characters", directionException.Message);
    }

    [Fact]
    public async Task ImportDatabase_WithQuotedAndCommentedVirtualOrGeneratedKeywords_Succeeds()
    {
        await using TestDatabase source = await CreateSourceAsync();
        await source.ExecuteSqlAsync("DROP TABLE ItemNotes;");
        await source.ExecuteSqlAsync(
            "CREATE TABLE ItemNotes (" +
            "ItemId TEXT NOT NULL PRIMARY KEY, " +
            "Text TEXT NOT NULL CHECK (Text <> 'GENERATED VIRTUAL'), " +
            "/* VIRTUAL GENERATED */ " +
            "\"VIRTUAL_GENERATED_TAG\" TEXT NULL, " +
            "CreatedAt TEXT NOT NULL, " +
            "UpdatedAt TEXT NOT NULL);");

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        NodeDetails imported = await FindImportedItemAsync("Source beans");
        Assert.Equal("Source beans", imported.Name);
    }

    private static async Task<TestDatabase> CreateSourceAsync()
    {
        TestDatabase source = await TestDatabase.CreateAsync();

        Guid box = await source.AddContainerAsync(
            "Storage",
            ReservedContainers.MainId,
            fieldValues: null);
        await source.AddItemAsync(
            "Source beans",
            box,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Source brand")]);

        await source.AddItemAsync(
            "Loose gear",
            typeId: TestInventory.LightingTypeId,
            fieldValues: [TestInventory.Text(
                TestInventory.ItemFieldId("Lighting", "Model"), "Lamp")]);

        return source;
    }

    private static async Task<string> HashAsync(string path)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        byte[] hash = await SHA256.HashDataAsync(stream);
        return Convert.ToHexString(hash);
    }

    private async Task<int> CountReservedAsync()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        return await context.Containers.CountAsync(container =>
            container.Id == ReservedContainers.RootId ||
            container.Id == ReservedContainers.MainId ||
            container.Id == ReservedContainers.UnallocatedId);
    }

    private async Task<NodeDetails> FindImportedItemAsync(string name)
    {
        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();

        foreach (ContainerChoice choice in choices)
        {
            foreach (NodeSummary child in await Db.Tree.GetChildrenAsync(choice.Id))
            {
                if (child.Kind == NodeKind.Item && child.Name == name)
                {
                    return await Db.GetNodeAsync(child.Id);
                }
            }
        }

        throw new InvalidOperationException($"The imported item '{name}' was not found.");
    }
}
