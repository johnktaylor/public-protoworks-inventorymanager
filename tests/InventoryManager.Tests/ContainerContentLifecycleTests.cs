using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Content items across the container lifecycle: duplicating a subtree copies
/// each Note, List, and Attachment item with its payload and new ids, and both
/// delete modes leave no orphaned content rows. Content is no longer owned by a
/// container; a container's content is its child items of the matching kind.
/// </summary>
public sealed class ContainerContentLifecycleTests : DatabaseTest
{
    [Fact]
    public async Task DuplicateContainer_CopiesContentItemsWithNewIds()
    {
        Guid sourceId = await CreateContainerWithContentAsync("Bug-out box", ReservedContainers.MainId);
        NodeDetails sourceNote = await FindContentItemAsync(sourceId, BuiltInTypes.NoteItemTypeId);
        NodeDetails sourceList = await FindContentItemAsync(sourceId, BuiltInTypes.ListItemTypeId);
        NodeDetails sourceAttachment = await FindContentItemAsync(sourceId, BuiltInTypes.AttachmentItemTypeId);
        byte[] sourceBytes = await ReadAttachmentAsync(sourceAttachment.Attachment!.Id);
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        Guid copyId = await Db.Inventory.DuplicateContainerAsync(sourceId, "Bug-out box (copy)");

        Assert.NotEqual(sourceId, copyId);

        NodeDetails copyNote = await FindContentItemAsync(copyId, BuiltInTypes.NoteItemTypeId);
        Assert.NotEqual(sourceNote.Id, copyNote.Id);
        Assert.Equal(sourceNote.NoteText, copyNote.NoteText);

        NodeDetails copyList = await FindContentItemAsync(copyId, BuiltInTypes.ListItemTypeId);
        Assert.NotEqual(sourceList.Id, copyList.Id);
        Assert.Equal(
            sourceList.ListEntries!.Select(item => (item.Text, item.IsChecked, item.DisplayOrder)),
            copyList.ListEntries!.Select(item => (item.Text, item.IsChecked, item.DisplayOrder)));
        Assert.All(sourceList.ListEntries!, item => Assert.DoesNotContain(copyList.ListEntries!, row => row.Id == item.Id));

        NodeDetails copyAttachment = await FindContentItemAsync(copyId, BuiltInTypes.AttachmentItemTypeId);
        Assert.NotEqual(sourceAttachment.Id, copyAttachment.Id);
        Assert.NotEqual(sourceAttachment.Attachment!.Id, copyAttachment.Attachment!.Id);
        Assert.Equal(sourceAttachment.Attachment.FileName, copyAttachment.Attachment.FileName);
        Assert.Equal(sourceAttachment.Attachment.ContentType, copyAttachment.Attachment.ContentType);
        Assert.Equal(sourceAttachment.Attachment.Length, copyAttachment.Attachment.Length);
        Assert.Equal(sourceAttachment.Attachment.Sha256, copyAttachment.Attachment.Sha256);
        Assert.Equal(sourceBytes, await ReadAttachmentAsync(copyAttachment.Attachment.Id));

        // The source is untouched.
        NodeDetails sourceAfter = await Db.GetNodeAsync(sourceId);
        Assert.Equal(sourceNote.Id, (await FindContentItemAsync(sourceId, BuiltInTypes.NoteItemTypeId)).Id);
        Assert.Equal(sourceNote.NoteText, (await FindContentItemAsync(sourceId, BuiltInTypes.NoteItemTypeId)).NoteText);
    }

    [Fact]
    public async Task DuplicateContainer_OfANestedSubtree_CopiesContentForEveryDescendant()
    {
        Guid parentId = await CreateContainerWithContentAsync("Parent", ReservedContainers.MainId);
        Guid childId = await CreateContainerWithContentAsync("Child", parentId);
        Guid grandchildId = await CreateContainerWithContentAsync("Grandchild", childId);

        Guid copyId = await Db.Inventory.DuplicateContainerAsync(parentId, "Parent (copy)");

        Guid copyChildId = Assert.Single(
            (await Db.Tree.GetChildrenAsync(copyId))
                .Where(child => child.Kind == NodeKind.Container)
                .Select(child => child.Id));
        Guid copyGrandchildId = Assert.Single(
            (await Db.Tree.GetChildrenAsync(copyChildId))
                .Where(child => child.Kind == NodeKind.Container)
                .Select(child => child.Id));

        await AssertEquivalentContentAsync(parentId, copyId);
        await AssertEquivalentContentAsync(childId, copyChildId);
        await AssertEquivalentContentAsync(grandchildId, copyGrandchildId);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Equal(6, await context.ItemAttachments.CountAsync());
        Assert.Equal(12, await context.ItemListEntries.CountAsync());
        Assert.Equal(3, await context.Containers.CountAsync(container =>
            container.Id == parentId || container.Id == childId || container.Id == grandchildId));
    }

    [Fact]
    public async Task DeleteContainer_Cascade_RemovesContentItemsForTheWholeSubtree()
    {
        Guid parentId = await CreateContainerWithContentAsync("Parent", ReservedContainers.MainId);
        Guid childId = await CreateContainerWithContentAsync("Child", parentId);
        Guid survivorId = await CreateContainerWithContentAsync("Survivor", ReservedContainers.MainId);

        DeleteContainerResult result = await Db.Inventory.DeleteContainerAsync(
            parentId,
            ContainerDeleteMode.DeleteContents);

        Assert.Equal(2, result.DeletedContainers);
        Assert.Equal(0, result.ReparentedContainers);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        List<Guid> deletedItemIds = await context.Items
            .Where(item => item.ContainerId == parentId || item.ContainerId == childId)
            .Select(item => item.Id)
            .ToListAsync();
        Assert.Empty(context.ItemListEntries.Where(item => deletedItemIds.Contains(item.ItemId)));
        Assert.Empty(context.ItemAttachments.Where(attachment => deletedItemIds.Contains(attachment.ItemId)));

        List<Guid> survivorItemIds = await context.Items
            .Where(item => item.ContainerId == survivorId)
            .Select(item => item.Id)
            .ToListAsync();
        Assert.Equal(2, await context.ItemListEntries.CountAsync(item => survivorItemIds.Contains(item.ItemId)));
        Assert.Single(await context.ItemAttachments.Where(attachment => survivorItemIds.Contains(attachment.ItemId)).ToListAsync());
        Assert.Equal(0, await CountOrphanedListItemsAsync(context));
        Assert.Equal(0, await CountOrphanedAttachmentsAsync(context));
    }

    [Fact]
    public async Task DeleteContainer_ReparentChildren_MovesContentItemsToUnallocated()
    {
        Guid parentId = await CreateContainerWithContentAsync("Parent", ReservedContainers.MainId);
        Guid childId = await CreateContainerWithContentAsync("Child", parentId);
        NodeDetails parentList = await FindContentItemAsync(parentId, BuiltInTypes.ListItemTypeId);
        int childEntryCount = (await FindContentItemAsync(childId, BuiltInTypes.ListItemTypeId)).ListEntries!.Count;

        DeleteContainerResult result = await Db.Inventory.DeleteContainerAsync(
            parentId,
            ContainerDeleteMode.ReparentChildren);

        Assert.Equal(1, result.DeletedContainers);
        Assert.Equal(1, result.ReparentedContainers);
        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetParentOfContainerAsync(childId));

        // The parent's content items survive and move to Unallocated with their
        // entries and bytes intact.
        NodeDetails reparentedList = await Db.GetNodeAsync(parentList.Id);
        Assert.Equal(ReservedContainers.UnallocatedId, reparentedList.ParentContainerId);
        Assert.Equal(parentList.ListEntries!.Select(item => item.Text), reparentedList.ListEntries!.Select(item => item.Text));

        NodeDetails childList = await FindContentItemAsync(childId, BuiltInTypes.ListItemTypeId);
        Assert.Equal(childEntryCount, childList.ListEntries!.Count);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Equal(0, await CountOrphanedListItemsAsync(context));
        Assert.Equal(0, await CountOrphanedAttachmentsAsync(context));
    }

    [Fact]
    public async Task DeleteContainer_EmptyContainer_SucceedsInBothModes()
    {
        Guid cascadeId = await Db.AddContainerAsync("Empty cascade", ReservedContainers.MainId);
        Guid reparentId = await Db.AddContainerAsync("Empty reparent", ReservedContainers.MainId);

        DeleteContainerResult cascade = await Db.Inventory.DeleteContainerAsync(
            cascadeId,
            ContainerDeleteMode.DeleteContents);
        DeleteContainerResult reparent = await Db.Inventory.DeleteContainerAsync(
            reparentId,
            ContainerDeleteMode.ReparentChildren);

        Assert.Equal(1, cascade.DeletedContainers);
        Assert.Equal(1, reparent.DeletedContainers);
        Assert.Null(await Db.Tree.GetNodeAsync(cascadeId));
        Assert.Null(await Db.Tree.GetNodeAsync(reparentId));
    }

    [Fact]
    public async Task DeleteContainer_ReparentChildren_WhenUnallocatedIsAtTheNoteCap_IsRejectedAndKeepsBothContainers()
    {
        for (int index = 0; index < ItemContentRules.MaxNoteItemsPerContainer; index++)
        {
            await CreateNoteAsync(ReservedContainers.UnallocatedId, $"Loose note {index}");
        }

        Guid parentId = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(parentId, "Overflow note");

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.DeleteContainerAsync(parentId, ContainerDeleteMode.ReparentChildren));

        Assert.Contains(
            $"Unallocated can hold at most {ItemContentRules.MaxNoteItemsPerContainer} Note items",
            exception.Message);
        Assert.NotNull(await Db.Tree.GetNodeAsync(parentId));
        Assert.Equal(parentId, (await Db.GetNodeAsync(noteId)).ParentContainerId);
    }

    [Fact]
    public async Task DeleteContainer_ReparentChildren_WhenUnallocatedIsAtItsAttachmentByteBudget_IsRejected()
    {
        for (int index = 0; index < 10; index++)
        {
            await SeedStoredAttachmentAsync(
                ReservedContainers.UnallocatedId,
                ItemContentRules.MaxAttachmentBytes);
        }

        Guid parentId = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        Guid attachmentId = await AddSmallAttachmentAsync(parentId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.DeleteContainerAsync(parentId, ContainerDeleteMode.ReparentChildren));

        Assert.Contains("Unallocated can hold at most", exception.Message);
        Assert.NotNull(await Db.Tree.GetNodeAsync(parentId));
        Assert.Equal(parentId, (await Db.GetNodeAsync(attachmentId)).ParentContainerId);
    }

    /// <summary>
    /// Creates a container carrying one Note item, one List item with two entries,
    /// and one Attachment item, and returns its id.
    /// </summary>
    private async Task<Guid> CreateContainerWithContentAsync(string name, Guid parentId)
    {
        Guid containerId = await Db.Inventory.CreateContainerAsync(new CreateContainerRequest(
            name,
            TestInventory.BoxContainerTypeId,
            parentId,
            []));

        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Notes",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: $"Notes for {name}"));

        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "List",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(null, $"{name} step one", false),
                new ItemListEntryInput(null, $"{name} step two", true),
            ]));

        await Db.Attachments.AddAsync(
            containerId,
            $"{name}.txt",
            contentType: null,
            new MemoryStream(BuildBytes(512)));

        return containerId;
    }

    private async Task<NodeDetails> FindContentItemAsync(Guid containerId, Guid typeId)
    {
        IReadOnlyList<NodeSummary> children = await Db.Tree.GetChildrenAsync(containerId);
        Guid itemId = Assert.Single(children, child => child.TypeId == typeId).Id;
        return await Db.GetNodeAsync(itemId);
    }

    private async Task AssertEquivalentContentAsync(Guid sourceContainerId, Guid copyContainerId)
    {
        NodeDetails sourceNote = await FindContentItemAsync(sourceContainerId, BuiltInTypes.NoteItemTypeId);
        NodeDetails copyNote = await FindContentItemAsync(copyContainerId, BuiltInTypes.NoteItemTypeId);
        Assert.NotEqual(sourceNote.Id, copyNote.Id);
        Assert.Equal(sourceNote.NoteText, copyNote.NoteText);

        NodeDetails sourceList = await FindContentItemAsync(sourceContainerId, BuiltInTypes.ListItemTypeId);
        NodeDetails copyList = await FindContentItemAsync(copyContainerId, BuiltInTypes.ListItemTypeId);
        Assert.NotEqual(sourceList.Id, copyList.Id);
        Assert.Equal(
            sourceList.ListEntries!.Select(item => (item.Text, item.IsChecked, item.DisplayOrder)),
            copyList.ListEntries!.Select(item => (item.Text, item.IsChecked, item.DisplayOrder)));
        Assert.All(sourceList.ListEntries!, item => Assert.DoesNotContain(copyList.ListEntries!, row => row.Id == item.Id));

        NodeDetails sourceAttachment = await FindContentItemAsync(sourceContainerId, BuiltInTypes.AttachmentItemTypeId);
        NodeDetails copyAttachment = await FindContentItemAsync(copyContainerId, BuiltInTypes.AttachmentItemTypeId);
        Assert.NotEqual(sourceAttachment.Attachment!.Id, copyAttachment.Attachment!.Id);
        Assert.Equal(sourceAttachment.Attachment.Sha256, copyAttachment.Attachment.Sha256);
        Assert.Equal(
            await ReadAttachmentAsync(sourceAttachment.Attachment.Id),
            await ReadAttachmentAsync(copyAttachment.Attachment.Id));
    }

    private async Task<byte[]> ReadAttachmentAsync(Guid attachmentItemId)
    {
        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(attachmentItemId);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private Task<Guid> CreateNoteAsync(Guid containerId, string name) =>
        Db.Inventory.CreateItemAsync(new CreateItemRequest(
            name,
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: $"Notes for {name}"));

    private async Task<Guid> AddSmallAttachmentAsync(Guid containerId)
    {
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            "small.txt",
            null,
            new MemoryStream([1]));
        return added.Id;
    }

    /// <summary>
    /// Writes an Attachment item whose counted <c>Length</c> places a container
    /// at a budget boundary without storing a huge blob.
    /// </summary>
    private async Task SeedStoredAttachmentAsync(Guid containerId, long length)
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
    }

    private static Task<int> CountOrphanedListItemsAsync(InventoryDbContext context) =>
        context.ItemListEntries.CountAsync(item => !context.Items.Any(parent => parent.Id == item.ItemId));

    private static Task<int> CountOrphanedAttachmentsAsync(InventoryDbContext context) =>
        context.ItemAttachments.CountAsync(attachment =>
            !context.Items.Any(parent => parent.Id == attachment.ItemId));

    private static byte[] BuildBytes(int length)
    {
        byte[] bytes = new byte[length];

        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)((index * 17 + 5) % 251);
        }

        return bytes;
    }
}
