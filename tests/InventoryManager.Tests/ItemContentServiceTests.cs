using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Content items treated as ordinary leaves by the item services: duplicate,
/// delete, move, and the per-container caps. A Note, List, or Attachment item is
/// created and edited through <see cref="IInventoryService"/> (attachments add
/// their bytes through <see cref="IItemAttachmentService"/>), so the same tree
/// rules apply to it as to a food or equipment item.
/// </summary>
public sealed class ItemContentServiceTests : DatabaseTest
{
    [Fact]
    public async Task DuplicateItem_OfANote_CopiesTheTextWithANewItemId()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Packing notes", "Remember the filter");
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        Guid copyId = await Db.Inventory.DuplicateItemAsync(noteId);

        Assert.NotEqual(noteId, copyId);
        NodeDetails copy = await Db.GetNodeAsync(copyId);
        Assert.Equal(ItemKind.Note, copy.ItemKind);
        Assert.Equal("Packing notes", copy.Name);
        Assert.Equal(containerId, copy.ParentContainerId);
        Assert.Equal("Remember the filter", copy.NoteText);
        Assert.Equal("Remember the filter", (await Db.GetNodeAsync(noteId)).NoteText);
    }

    [Fact]
    public async Task DuplicateItem_OfAList_CopiesTheEntriesInOrderWithNewIds()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.MainId);
        Guid listId = await CreateListAsync(
            containerId,
            new ItemListEntryInput(null, "Water", false),
            new ItemListEntryInput(null, "Radio", true),
            new ItemListEntryInput(null, "Batteries", false));
        NodeDetails source = await Db.GetNodeAsync(listId);
        Guid[] sourceEntryIds = source.ListEntries!.Select(entry => entry.Id).ToArray();
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        Guid copyId = await Db.Inventory.DuplicateItemAsync(listId);

        NodeDetails copy = await Db.GetNodeAsync(copyId);
        Assert.Equal(source.Name, copy.Name);
        Assert.Equal(["Water", "Radio", "Batteries"], copy.ListEntries!.Select(entry => entry.Text).ToArray());
        Assert.Equal([false, true, false], copy.ListEntries!.Select(entry => entry.IsChecked).ToArray());
        Assert.Equal([0, 1, 2], copy.ListEntries!.Select(entry => entry.DisplayOrder).ToArray());
        Assert.All(copy.ListEntries!, entry => Assert.DoesNotContain(entry.Id, sourceEntryIds));
    }

    [Fact]
    public async Task DuplicateItem_OfAnAttachment_CopiesTheBytesWithANewItemId()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        byte[] bytes = BuildBytes(733);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "kit.txt", null, new MemoryStream(bytes));
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        Guid copyId = await Db.Inventory.DuplicateItemAsync(added.Id);

        NodeDetails copy = await Db.GetNodeAsync(copyId);
        Assert.NotEqual(added.Id, copyId);
        Assert.Equal(ItemKind.Attachment, copy.ItemKind);
        Assert.Equal("kit.txt", copy.Name);
        Assert.NotEqual(added.Id, copy.Attachment!.Id);
        Assert.Equal("kit.txt", copy.Attachment.FileName);
        Assert.Equal(bytes.LongLength, copy.Attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), copy.Attachment.Sha256);
        Assert.Equal(bytes, await ReadAttachmentAsync(Db, copy.Attachment.Id));
        Assert.Equal(bytes, await ReadAttachmentAsync(Db, added.Id));
    }

    [Fact]
    public async Task DuplicateItem_OfAnAttachment_WhenTheContainerIsAtItsCountCap_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Full attachment box", ReservedContainers.MainId);

        for (int index = 0; index < ItemContentRules.MaxAttachmentsPerContainer; index++)
        {
            await SeedStoredAttachmentAsync(containerId, length: 1);
        }

        Guid sourceId = (
            await Db.Tree.GetChildrenAsync(containerId))
            .Where(child => child.TypeId == BuiltInTypes.AttachmentItemTypeId)
            .Select(child => child.Id)
            .First();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.DuplicateItemAsync(sourceId));

        Assert.Contains(
            $"at most {ItemContentRules.MaxAttachmentsPerContainer} Attachment items",
            exception.Message);
        Assert.Equal(
            ItemContentRules.MaxAttachmentsPerContainer,
            (await Db.Tree.GetChildrenAsync(containerId))
                .Count(child => child.TypeId == BuiltInTypes.AttachmentItemTypeId));
    }

    [Fact]
    public async Task DeleteItem_OfANote_DeletesItsTextRow()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Notes", "Text to delete");

        await Db.Inventory.DeleteItemAsync(noteId);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Null(await context.Items.SingleOrDefaultAsync(item => item.Id == noteId));
        Assert.Null(await context.ItemNotes.SingleOrDefaultAsync(note => note.ItemId == noteId));
    }

    [Fact]
    public async Task DeleteItem_OfAList_DeletesItsEntries()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.MainId);
        Guid listId = await CreateListAsync(
            containerId,
            new ItemListEntryInput(null, "First", false),
            new ItemListEntryInput(null, "Second", true));

        await Db.Inventory.DeleteItemAsync(listId);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Null(await context.Items.SingleOrDefaultAsync(item => item.Id == listId));
        Assert.Empty(context.ItemListEntries.Where(entry => entry.ItemId == listId));
    }

    [Fact]
    public async Task DeleteItem_OfAnAttachment_DeletesItsBytes()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "gone.txt", null, new MemoryStream(BuildBytes(200)));

        await Db.Inventory.DeleteItemAsync(added.Id);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Null(await context.Items.SingleOrDefaultAsync(item => item.Id == added.Id));
        Assert.Null(await context.ItemAttachments.SingleOrDefaultAsync(row => row.ItemId == added.Id));
        Assert.Null(await Db.Attachments.GetAsync(added.Id));
    }

    [Fact]
    public async Task DeleteItem_OfAnAttachment_BumpsTheContainersUpdatedAt()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment stamp box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "stamp.txt", null, new MemoryStream(BuildBytes(20)));

        DateTimeOffset afterAdd = (await Db.GetNodeAsync(containerId)).UpdatedAt;
        Db.Clock.Advance(TimeSpan.FromMinutes(5));

        await Db.Inventory.DeleteItemAsync(added.Id);

        DateTimeOffset afterDelete = (await Db.GetNodeAsync(containerId)).UpdatedAt;
        Assert.NotEqual(afterAdd, afterDelete);
        Assert.Equal(Db.Clock.GetUtcNow(), afterDelete);
    }

    [Fact]
    public async Task MoveItem_OfANote_KeepsItsText()
    {
        Guid sourceId = await Db.AddContainerAsync("Source box", ReservedContainers.MainId);
        Guid targetId = await Db.AddContainerAsync("Target box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(sourceId, "Notes", "Carry me over");

        await Db.Inventory.MoveItemAsync(noteId, targetId);

        NodeDetails moved = await Db.GetNodeAsync(noteId);
        Assert.Equal(targetId, moved.ParentContainerId);
        Assert.Equal("Carry me over", moved.NoteText);
    }

    [Fact]
    public async Task MoveItem_OfAList_KeepsItsEntries()
    {
        Guid sourceId = await Db.AddContainerAsync("Source box", ReservedContainers.MainId);
        Guid targetId = await Db.AddContainerAsync("Target box", ReservedContainers.MainId);
        Guid listId = await CreateListAsync(
            sourceId,
            new ItemListEntryInput(null, "Water", false),
            new ItemListEntryInput(null, "Radio", true));

        await Db.Inventory.MoveItemAsync(listId, targetId);

        NodeDetails moved = await Db.GetNodeAsync(listId);
        Assert.Equal(targetId, moved.ParentContainerId);
        Assert.Equal(["Water", "Radio"], moved.ListEntries!.Select(entry => entry.Text).ToArray());
        Assert.Equal([false, true], moved.ListEntries!.Select(entry => entry.IsChecked).ToArray());
    }

    [Fact]
    public async Task MoveItem_OfAnAttachment_IntoAContainerWithoutByteHeadroom_IsRejected()
    {
        Guid sourceId = await Db.AddContainerAsync("Source box", ReservedContainers.MainId);
        Guid targetId = await Db.AddContainerAsync("Full box", ReservedContainers.MainId);
        Guid moving = await SeedStoredAttachmentAsync(sourceId, length: 1);

        for (int index = 0; index < 10; index++)
        {
            await SeedStoredAttachmentAsync(targetId, ItemContentRules.MaxAttachmentBytes);
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(moving, targetId));

        Assert.Contains("A container can hold at most", exception.Message);
        Assert.Equal(sourceId, await Db.GetContainerOfItemAsync(moving));
    }

    [Fact]
    public async Task CreateNoteItem_WhenTheContainerAlreadyHasItsNoteCap_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Full notes box", ReservedContainers.MainId);

        for (int index = 0; index < ItemContentRules.MaxNoteItemsPerContainer; index++)
        {
            await CreateNoteAsync(containerId, $"Note {index}", "Text");
        }

        int itemsBefore = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => CreateNoteAsync(containerId, "One more", "Text"));

        Assert.Contains(
            $"at most {ItemContentRules.MaxNoteItemsPerContainer} Note items",
            exception.Message);
        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateListItem_WhenTheContainerAlreadyHasItsListCap_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Full list box", ReservedContainers.MainId);

        for (int index = 0; index < ItemContentRules.MaxListItemsPerContainer; index++)
        {
            await CreateListAsync(containerId, new ItemListEntryInput(null, "Entry", false));
        }

        int itemsBefore = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => CreateListAsync(containerId, new ItemListEntryInput(null, "Extra", false)));

        Assert.Contains(
            $"at most {ItemContentRules.MaxListItemsPerContainer} List items",
            exception.Message);
        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateItem_WithNoteTextOnAFoodType_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Food box", ReservedContainers.MainId);
        int itemsBefore = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.CreateItemAsync(new CreateItemRequest(
                "Beans",
                TestInventory.CannedFoodTypeId,
                containerId,
                1,
                null,
                null,
                [],
                NoteText: "Not a note item")));

        Assert.Contains("Only a Note item", exception.Message);
        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateItem_WithListEntriesOnANoteType_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);
        int itemsBefore = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.CreateItemAsync(new CreateItemRequest(
                "Notes",
                BuiltInTypes.NoteItemTypeId,
                containerId,
                1,
                null,
                null,
                [],
                ListEntries: [new ItemListEntryInput(null, "Entry", false)])));

        Assert.Contains("Only a List item", exception.Message);
        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateItem_WithTheAttachmentKind_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        int itemsBefore = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.CreateItemAsync(new CreateItemRequest(
                "Loose file",
                BuiltInTypes.AttachmentItemTypeId,
                containerId,
                1,
                null,
                null,
                [])));

        Assert.Contains("attachment service", exception.Message);
        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task UpdateItem_WithNoteTextOnAnAttachment_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "kit.txt", null, new MemoryStream([1, 2, 3]));
        NodeDetails details = await Db.GetNodeAsync(added.Id);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                added.Id,
                details.Name,
                details.TypeId,
                containerId,
                1,
                null,
                null,
                [],
                NoteText: "not allowed")));

        Assert.Contains("Only a Note item", exception.Message);
        Assert.Null((await Db.GetNodeAsync(added.Id)).NoteText);
    }

    [Fact]
    public async Task CreateNoteItem_WithQuantityAndDates_StoresContentDefaults()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);

        Guid noteId = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Notes",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            5,
            new DateOnly(2027, 1, 1),
            new DateOnly(2027, 2, 1),
            [],
            NoteText: "Text"));

        NodeDetails details = await Db.GetNodeAsync(noteId);
        Assert.Equal(1, details.Quantity);
        Assert.Null(details.ExpiryDate);
        Assert.Null(details.MaintenanceDate);
    }

    [Fact]
    public async Task CreateListItem_WithQuantityAndDates_StoresContentDefaults()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.MainId);

        Guid listId = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            BuiltInTypes.ListItemTypeId,
            containerId,
            5,
            new DateOnly(2027, 1, 1),
            new DateOnly(2027, 2, 1),
            [],
            ListEntries: [new ItemListEntryInput(null, "Entry", false)]));

        NodeDetails details = await Db.GetNodeAsync(listId);
        Assert.Equal(1, details.Quantity);
        Assert.Null(details.ExpiryDate);
        Assert.Null(details.MaintenanceDate);
    }

    private Task<Guid> CreateNoteAsync(Guid containerId, string name, string? noteText) =>
        Db.Inventory.CreateItemAsync(new CreateItemRequest(
            name,
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: noteText));

    private Task<Guid> CreateListAsync(Guid containerId, params ItemListEntryInput[] entries) =>
        Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries: entries));

    /// <summary>
    /// Writes an Attachment item whose counted <c>Length</c> places a container
    /// or database at a budget boundary without storing a huge blob.
    /// </summary>
    private async Task<Guid> SeedStoredAttachmentAsync(Guid containerId, long length)
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();

        Guid itemId = Guid.NewGuid();

        context.Items.Add(new Item
        {
            Id = itemId,
            Name = "seed.bin",
            ItemTypeId = BuiltInTypes.AttachmentItemTypeId,
            ContainerId = containerId,
            Quantity = 1,
            CreatedAt = Db.Clock.GetUtcNow(),
            UpdatedAt = Db.Clock.GetUtcNow(),
        });

        context.ItemAttachments.Add(new ItemAttachment
        {
            ItemId = itemId,
            FileName = "seed.bin",
            ContentType = null,
            Length = length,
            Sha256 = ItemContentRules.ComputeSha256([1]),
            Content = [1],
            CreatedAt = Db.Clock.GetUtcNow(),
        });

        await context.SaveChangesAsync();
        return itemId;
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
            bytes[index] = (byte)((index * 19 + 3) % 251);
        }

        return bytes;
    }
}
