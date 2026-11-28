using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Note items: creation, normalisation, the "null keeps, value replaces, blank
/// clears" update rule, length limits, container headroom, and how the details
/// pane sees them. Notes are ordinary leaf items under a container; no container
/// carries a note of its own. Every test uses a real migrated SQLite database.
/// </summary>
public sealed class ContainerNotesTests : DatabaseTest
{
    [Fact]
    public async Task CreateNoteItem_StoresTheTextAndReturnsItFromDetails()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);

        Guid itemId = await CreateNoteAsync(containerId, "Notes box", "Line one\n  indented line\nLine three   ");

        NodeDetails details = await Db.GetNodeAsync(itemId);

        Assert.Equal(NodeKind.Item, details.Kind);
        Assert.Equal(ItemKind.Note, details.ItemKind);
        Assert.Equal("Line one\n  indented line\nLine three", details.NoteText);
    }

    [Fact]
    public async Task CreateNoteItem_WithWhitespaceText_StoresNoText()
    {
        Guid containerId = await Db.AddContainerAsync("Blank notes box", ReservedContainers.MainId);

        Guid itemId = await CreateNoteAsync(containerId, "Blank notes box", "  \n\t\r\n ");

        await using InventoryDbContext context = await Db.CreateContextAsync();
        ItemNote? stored = await context.ItemNotes
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.ItemId == itemId);

        Assert.NotNull(stored);
        Assert.Null(stored.Text);
        Assert.Null((await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Fact]
    public async Task CreateNoteItem_WithoutText_StoresNull()
    {
        Guid containerId = await Db.AddContainerAsync("No text box", ReservedContainers.MainId);

        Guid itemId = await CreateNoteAsync(containerId, "No text box", noteText: null);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        ItemNote? stored = await context.ItemNotes
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.ItemId == itemId);

        Assert.NotNull(stored);
        Assert.Null(stored.Text);
        Assert.Null((await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Fact]
    public async Task CreateNoteItem_WithTextAtTheLengthLimit_IsAccepted()
    {
        Guid containerId = await Db.AddContainerAsync("Long notes box", ReservedContainers.MainId);
        string noteText = new('a', ItemContentRules.MaxNotesLength);

        Guid itemId = await CreateNoteAsync(containerId, "Long notes", noteText);

        Assert.Equal(noteText, (await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Fact]
    public async Task CreateNoteItem_WithTextOverTheLengthLimit_IsRejectedAndWritesNothing()
    {
        Guid containerId = await Db.AddContainerAsync("Too long box", ReservedContainers.MainId);
        string noteText = new('a', ItemContentRules.MaxNotesLength + 1);
        int before = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => CreateNoteAsync(containerId, "Too long", noteText));

        Assert.Contains(ItemContentRules.MaxNotesLength.ToString(), exception.Message);
        Assert.Equal(before, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateNoteItem_UnderRoot_IsRejectedAndWritesNothing()
    {
        int before = await Db.CountItemsAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => CreateNoteAsync(ReservedContainers.RootId, "Root note", "Root should not hold items"));

        Assert.Contains("Root cannot hold items", exception.Message);
        Assert.Equal(before, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateNoteItem_UnderUnallocated_IsAccepted()
    {
        Guid itemId = await CreateNoteAsync(
            ReservedContainers.UnallocatedId,
            "Loose supplies note",
            "Loose supplies live here");

        NodeDetails details = await Db.GetNodeAsync(itemId);

        Assert.Equal(ItemKind.Note, details.ItemKind);
        Assert.Equal("Loose supplies live here", details.NoteText);
        Assert.Equal(ReservedContainers.UnallocatedId, details.ParentContainerId);
    }

    [Fact]
    public async Task UpdateNoteItem_WithNullText_KeepsTheStoredText()
    {
        Guid containerId = await Db.AddContainerAsync("Keep notes box", ReservedContainers.MainId);
        Guid itemId = await CreateNoteAsync(containerId, "Keep notes", "Original");
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(await BuildUpdateAsync(itemId, name: "Renamed", noteText: null));

        Assert.Equal("Original", (await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public async Task UpdateNoteItem_WithABlankValue_ClearsTheStoredText(string replacement)
    {
        Guid containerId = await Db.AddContainerAsync("Clear notes box", ReservedContainers.MainId);
        Guid itemId = await CreateNoteAsync(containerId, "Clear notes", "Original");
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(await BuildUpdateAsync(itemId, noteText: replacement));

        Assert.Null((await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Fact]
    public async Task UpdateNoteItem_WithNonBlankText_ReplacesIt()
    {
        Guid containerId = await Db.AddContainerAsync("Replace notes box", ReservedContainers.MainId);
        Guid itemId = await CreateNoteAsync(containerId, "Replace notes", "Original");
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(
            await BuildUpdateAsync(itemId, noteText: "Replacement\nwith a second line"));

        Assert.Equal("Replacement\nwith a second line", (await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Fact]
    public async Task UpdateNoteItem_WithOverlongText_IsRejectedAndKeepsTheStoredValue()
    {
        Guid containerId = await Db.AddContainerAsync("Guard notes box", ReservedContainers.MainId);
        Guid itemId = await CreateNoteAsync(containerId, "Guard notes", "Original");
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        UpdateItemRequest request = await BuildUpdateAsync(
            itemId,
            noteText: new string('b', ItemContentRules.MaxNotesLength + 1));

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));

        Assert.Equal("Original", (await Db.GetNodeAsync(itemId)).NoteText);
    }

    [Fact]
    public async Task UpdateNoteItem_ChangingToAFoodType_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Kind guard box", ReservedContainers.MainId);
        Guid itemId = await CreateNoteAsync(containerId, "Kind guard", "Original");
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        UpdateItemRequest request = new(
            itemId,
            "Kind guard",
            TestInventory.CannedFoodTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ConfirmTypeChange: true);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));

        Assert.Contains("changed to or from a content kind", exception.Message);
        Assert.Equal(ItemKind.Note, (await Db.GetNodeAsync(itemId)).ItemKind);
    }

    [Fact]
    public async Task MoveNoteItem_IntoAContainerAtItsNoteCap_IsRejected()
    {
        Guid fullId = await Db.AddContainerAsync("Full notes box", ReservedContainers.MainId);
        Guid sourceId = await Db.AddContainerAsync("Source notes box", ReservedContainers.MainId);

        for (int index = 0; index < ItemContentRules.MaxNoteItemsPerContainer; index++)
        {
            await CreateNoteAsync(fullId, $"Note {index}", "Text");
        }

        Guid moving = await CreateNoteAsync(sourceId, "Moving note", "Text");

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(moving, fullId));

        Assert.Contains(
            $"at most {ItemContentRules.MaxNoteItemsPerContainer} Note items",
            exception.Message);
        Assert.Equal(sourceId, (await Db.GetNodeAsync(moving)).ParentContainerId);
    }

    [Fact]
    public async Task GetNode_ForAFoodItem_DoesNotExposeNoteText()
    {
        Guid containerId = await Db.AddContainerAsync("Food box", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync("Beans", containerId);

        NodeDetails details = await Db.GetNodeAsync(itemId);

        Assert.Equal(NodeKind.Item, details.Kind);
        Assert.Equal(ItemKind.Food, details.ItemKind);
        Assert.Null(details.NoteText);
        Assert.Null(details.ListEntries);
        Assert.Null(details.Attachment);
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

    private async Task<UpdateItemRequest> BuildUpdateAsync(
        Guid itemId,
        string? name = null,
        string? noteText = null)
    {
        NodeDetails details = await Db.GetNodeAsync(itemId);

        return new UpdateItemRequest(
            itemId,
            name ?? details.Name,
            details.TypeId,
            details.ParentContainerId ?? ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            [],
            NoteText: noteText);
    }
}
