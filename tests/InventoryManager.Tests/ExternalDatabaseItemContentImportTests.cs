using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Transfer;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Importing another Inventory Manager database that carries Note, List, and
/// Attachment items: the content re-homes under Unallocated with its owning item,
/// ids are remapped for a populated target, the source is never written, and a
/// source missing the current migration is refused.
/// </summary>
public sealed class ExternalDatabaseItemContentImportTests : DatabaseTest
{
    [Fact]
    public async Task ImportDatabase_ImportsContentItemsUnderUnallocated()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        (Guid gearBoxId, byte[] bytes) = await PopulateSourceAsync(source);

        ImportResult result = await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.Equal(2, result.Containers);

        IReadOnlyList<NodeSummary> unallocated = await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        NodeSummary importedHome = Assert.Single(unallocated, child => child.Name == ReservedContainers.MainName);
        NodeDetails home = await Db.GetNodeAsync(importedHome.Id);
        NodeDetails homeNote = await FindContentItemAsync(Db, importedHome.Id, BuiltInTypes.NoteItemTypeId);
        Assert.Equal("Home notes survive a database import", homeNote.NoteText);
        Assert.Equal(ItemKind.Note, homeNote.ItemKind);
        Assert.NotEqual(ReservedContainers.MainId, home.Id);

        NodeDetails imported = await FindContainerAsync(Db, "Gear box");
        NodeDetails list = await FindContentItemAsync(Db, imported.Id, BuiltInTypes.ListItemTypeId);
        Assert.Equal(["Water", "Radio"], list.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([false, true], list.ListEntries!.Select(item => item.IsChecked).ToArray());

        NodeDetails attachmentItem = await FindContentItemAsync(
            Db,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        ItemAttachmentView attachment = attachmentItem.Attachment!;
        Assert.Equal("kit.txt", attachment.FileName);
        Assert.Equal(bytes.LongLength, attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), attachment.Sha256);
        Assert.Equal(bytes, await ReadAttachmentAsync(Db, attachment.Id));

        // The source is never written.
        Assert.Equal(gearBoxId, (await FindContainerAsync(source, "Gear box")).Id);
    }

    [Fact]
    public async Task ImportDatabase_FromUnallocated_AttachesTheContentItemsToTheTargetUnallocated()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await source.Inventory.CreateItemAsync(new CreateItemRequest(
            "Loose note",
            BuiltInTypes.NoteItemTypeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            [],
            NoteText: "Loose note text"));

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        NodeSummary imported = Assert.Single(
            await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId),
            child => child.Name == "Loose note");
        NodeDetails details = await Db.GetNodeAsync(imported.Id);
        Assert.Equal("Loose note text", details.NoteText);
        Assert.Equal(ReservedContainers.UnallocatedId, details.ParentContainerId);
    }

    [Fact]
    public async Task ImportDatabase_IntoAPopulatedTarget_RemapsContentIdsAndKeepsTheTargetsOwnContent()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        (Guid sourceContainerId, byte[] bytes) = await PopulateSourceAsync(source);
        Guid sourceAttachmentItemId = (
            await FindContentItemAsync(
                source,
                sourceContainerId,
                BuiltInTypes.AttachmentItemTypeId)).Id;

        Guid localId = await Db.AddContainerAsync("Local box", ReservedContainers.MainId);
        ItemAttachmentView localAttachment = await Db.Attachments.AddAsync(
            localId, "local.txt", null, new MemoryStream([4, 5, 6]));

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        NodeDetails imported = await FindContainerAsync(Db, "Gear box");
        Assert.NotEqual(sourceContainerId, imported.Id);

        NodeDetails list = await FindContentItemAsync(Db, imported.Id, BuiltInTypes.ListItemTypeId);
        Assert.Equal(["Water", "Radio"], list.ListEntries!.Select(item => item.Text).ToArray());

        NodeDetails attachmentItem = await FindContentItemAsync(
            Db,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        Assert.NotEqual(sourceAttachmentItemId, attachmentItem.Id);
        Assert.Equal(bytes, await ReadAttachmentAsync(Db, attachmentItem.Attachment!.Id));

        NodeDetails local = await Db.GetNodeAsync(localId);
        NodeDetails localItem = await FindContentItemAsync(
            Db,
            localId,
            BuiltInTypes.AttachmentItemTypeId);
        Assert.Equal(localAttachment.Id, localItem.Attachment!.Id);
        Assert.Equal([4, 5, 6], await ReadAttachmentAsync(Db, localAttachment.Id));
        Assert.Equal(localId, local.Id);
    }

    [Fact]
    public async Task ImportDatabase_WithSeveralAttachments_ImportsEveryBlob()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid containerId = await source.AddContainerAsync("Gear box", ReservedContainers.MainId);

        byte[][] blobs = [[1], [2, 3], [4, 5, 6]];
        for (int index = 0; index < blobs.Length; index++)
        {
            await source.Attachments.AddAsync(
                containerId,
                $"kit-{index}.bin",
                null,
                new MemoryStream(blobs[index]));
        }

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        NodeDetails imported = await FindContainerAsync(Db, "Gear box");
        IReadOnlyList<NodeSummary> children = await Db.Tree.GetChildrenAsync(imported.Id);
        List<NodeSummary> attachments = children
            .Where(child => child.TypeId == BuiltInTypes.AttachmentItemTypeId)
            .ToList();

        Assert.Equal(blobs.Length, attachments.Count);

        List<byte[]> importedBlobs = [];
        foreach (NodeSummary attachment in attachments)
        {
            NodeDetails details = await Db.GetNodeAsync(attachment.Id);
            importedBlobs.Add(await ReadAttachmentAsync(Db, details.Attachment!.Id));
        }

        Assert.Equal(
            blobs.OrderBy(blob => blob.Length).Select(blob => Convert.ToBase64String(blob)),
            importedBlobs.OrderBy(blob => blob.Length).Select(blob => Convert.ToBase64String(blob)));
    }

    [Fact]
    public async Task ImportDatabase_LeavesTheSourcesContentUnchanged()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await PopulateSourceAsync(source);
        string before = await DatabaseSnapshot.CaptureAsync(source);

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        await DatabaseSnapshot.AssertUnchangedAsync(source, before);
    }

    [Fact]
    public async Task ImportDatabase_FromASourceWithAnUnsupportedMigrationHistory_IsRejectedAndChangesNothing()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await PopulateSourceAsync(source);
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
    public async Task ImportDatabase_OverTheConfiguredAttachmentBudget_IsRejectedAndChangesNothing()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid containerId = await source.AddContainerAsync("Budget box", ReservedContainers.MainId);
        await source.Attachments.AddAsync(
            containerId, "one.bin", null, new MemoryStream(new byte[700]));
        await source.Attachments.AddAsync(
            containerId, "two.bin", null, new MemoryStream(new byte[700]));

        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.ImporterWithLimits(new ImportLimits { MaxAttachmentBytes = 1024 })
                .ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("exceeds the import limit", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task ImportDatabase_WithABlobLargerThanItsDeclaredLength_IsRejectedBeforeWriting()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid containerId = await source.AddContainerAsync("Mismatch box", ReservedContainers.MainId);
        byte[] stored = BuildBytes(100);

        // Bypass the service, which enforces the declared length, so the row
        // declares one byte but stores a hundred. The reader must notice before
        // it materialises the blob.
        await using (InventoryDbContext context = await source.CreateContextAsync())
        {
            Guid itemId = Guid.NewGuid();

            context.Items.Add(new Item
            {
                Id = itemId,
                Name = "mismatch.bin",
                ItemTypeId = BuiltInTypes.AttachmentItemTypeId,
                ContainerId = containerId,
                Quantity = 1,
                CreatedAt = source.Clock.GetUtcNow(),
                UpdatedAt = source.Clock.GetUtcNow(),
            });

            context.ItemAttachments.Add(new ItemAttachment
            {
                ItemId = itemId,
                FileName = "mismatch.bin",
                ContentType = null,
                Length = 1,
                Sha256 = ItemContentRules.ComputeSha256(stored),
                Content = stored,
                CreatedAt = source.Clock.GetUtcNow(),
            });

            await context.SaveChangesAsync();
        }

        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportDatabaseAsync(source.DatabasePath));

        Assert.Contains("has 100 bytes but declares 1", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task ImportDatabase_FromACleanlyClosedWalSource_LeavesNoNewSidecars()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await PopulateSourceAsync(source);
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        // The database keeps WAL journal mode in its header, but a clean close
        // checkpoints the sidecars away. Opening it read-only for the snapshot
        // must not recreate them.
        Assert.False(File.Exists(source.DatabasePath + "-wal"));
        Assert.False(File.Exists(source.DatabasePath + "-shm"));
        string[] before = Directory.GetFiles(source.Directory)
            .Select(Path.GetFileName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray()!;

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        string[] after = Directory.GetFiles(source.Directory)
            .Select(Path.GetFileName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray()!;

        Assert.Equal(before, after);
    }

    private static async Task<(Guid ContainerId, byte[] Bytes)> PopulateSourceAsync(TestDatabase source)
    {
        byte[] bytes = BuildBytes(1800);

        await source.Inventory.CreateItemAsync(new CreateItemRequest(
            "Home notes",
            BuiltInTypes.NoteItemTypeId,
            ReservedContainers.MainId,
            1,
            null,
            null,
            [],
            NoteText: "Home notes survive a database import"));

        Guid containerId = await source.Inventory.CreateContainerAsync(new CreateContainerRequest(
            "Gear box",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

        await source.Inventory.CreateItemAsync(new CreateItemRequest(
            "Gear box checklist",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(null, "Water", false),
                new ItemListEntryInput(null, "Radio", true),
            ]));

        await source.Attachments.AddAsync(
            containerId, "kit.txt", null, new MemoryStream(bytes));

        return (containerId, bytes);
    }

    private static async Task<NodeDetails> FindContainerAsync(TestDatabase database, string name)
    {
        IReadOnlyList<ContainerChoice> choices = await database.Tree.GetContainerChoicesAsync();
        ContainerChoice match = Assert.Single(choices, choice => choice.Name == name);
        return await database.GetNodeAsync(match.Id);
    }

    private static async Task<NodeDetails> FindContentItemAsync(
        TestDatabase database,
        Guid containerId,
        Guid typeId)
    {
        IReadOnlyList<NodeSummary> children = await database.Tree.GetChildrenAsync(containerId);
        Guid itemId = Assert.Single(children, child => child.TypeId == typeId).Id;
        return await database.GetNodeAsync(itemId);
    }

    private static async Task<byte[]> ReadAttachmentAsync(TestDatabase database, Guid attachmentId)
    {
        using ItemAttachmentContent content = await database.Attachments.OpenReadAsync(attachmentId);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static byte[] BuildBytes(int length)
    {
        byte[] bytes = new byte[length];

        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)((index * 23 + 7) % 251);
        }

        return bytes;
    }
}
