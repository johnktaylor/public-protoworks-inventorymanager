using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// A List item's checklist: creation, ordering, id preservation on update, the
/// "null keeps, list replaces" rule, ownership checks, and the caps. All writes
/// go through the real service against a temporary SQLite database. Container
/// content is no longer container-owned; a List item is an ordinary leaf and its
/// entries live in <c>ItemListEntries</c> keyed by the item's id.
/// </summary>
public sealed class ContainerChecklistTests : DatabaseTest
{
    [Fact]
    public async Task CreateListItem_WithEntries_StoresThemInOrderWithNewIds()
    {
        Guid[] suppliedIds = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        Guid containerId = await CreateContainerAsync();

        Guid listItemId = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Packing list",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(suppliedIds[0], "  Water  ", false),
                new ItemListEntryInput(suppliedIds[1], "Radio", true),
                new ItemListEntryInput(null, "Batteries", false),
            ]));

        NodeDetails details = await Db.GetNodeAsync(listItemId);
        IReadOnlyList<ItemListEntryView> entries = details.ListEntries!;

        Assert.Equal(["Water", "Radio", "Batteries"], entries.Select(item => item.Text).ToArray());
        Assert.Equal([false, true, false], entries.Select(item => item.IsChecked).ToArray());
        Assert.Equal([0, 1, 2], entries.Select(item => item.DisplayOrder).ToArray());
        Assert.All(suppliedIds, id => Assert.DoesNotContain(entries, item => item.Id == id));
        Assert.Equal(3, entries.Select(item => item.Id).Distinct().Count());
    }

    [Fact]
    public async Task CreateListItem_WithTwoHundredEntries_IsAccepted()
    {
        Guid containerId = await CreateContainerAsync();
        List<ItemListEntryInput> entries = Enumerable
            .Range(0, ItemContentRules.MaxListEntriesPerListItem)
            .Select(index => new ItemListEntryInput(null, $"Entry {index}", index % 2 == 0))
            .ToList();

        Guid listItemId = await CreateListItemAsync(containerId, entries);

        Assert.Equal(
            ItemContentRules.MaxListEntriesPerListItem,
            (await Db.GetNodeAsync(listItemId)).ListEntries!.Count);
    }

    [Fact]
    public async Task CreateListItem_WithMoreThanTwoHundredEntries_IsRejectedAndWritesNothing()
    {
        Guid containerId = await CreateContainerAsync();
        List<ItemListEntryInput> entries = Enumerable
            .Range(0, ItemContentRules.MaxListEntriesPerListItem + 1)
            .Select(index => new ItemListEntryInput(null, $"Entry {index}", false))
            .ToList();
        int itemsBefore = await Db.CountItemsAsync();

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => CreateListItemAsync(containerId, entries));

        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateListItem_WithABlankEntry_IsRejected(string text)
    {
        Guid containerId = await CreateContainerAsync();

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => CreateListItemAsync(containerId, [new ItemListEntryInput(null, text, false)]));
    }

    [Fact]
    public async Task UpdateListItem_WithNullEntries_KeepsTheStoredEntries()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId,
        [
            new ItemListEntryInput(null, "First", false),
            new ItemListEntryInput(null, "Second", true),
        ]);
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(await BuildItemUpdateAsync(listItemId, listEntries: null));

        NodeDetails details = await Db.GetNodeAsync(listItemId);
        Assert.Equal(["First", "Second"], details.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([false, true], details.ListEntries!.Select(item => item.IsChecked).ToArray());
    }

    [Fact]
    public async Task UpdateListItem_ReorderingAndRetogglingSuppliedIds_PreservesTheirIds()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId,
        [
            new ItemListEntryInput(null, "First", false),
            new ItemListEntryInput(null, "Second", false),
            new ItemListEntryInput(null, "Third", false),
        ]);
        NodeDetails before = await Db.GetNodeAsync(listItemId);
        Guid[] originalIds = before.ListEntries!.Select(item => item.Id).ToArray();
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(await BuildItemUpdateAsync(
            listItemId,
            listEntries:
            [
                new ItemListEntryInput(originalIds[2], "Third", true),
                new ItemListEntryInput(originalIds[0], "First", true),
                new ItemListEntryInput(originalIds[1], "Second", false),
            ]));

        NodeDetails after = await Db.GetNodeAsync(listItemId);
        Assert.Equal([originalIds[2], originalIds[0], originalIds[1]], after.ListEntries!.Select(item => item.Id).ToArray());
        Assert.Equal(["Third", "First", "Second"], after.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([true, true, false], after.ListEntries!.Select(item => item.IsChecked).ToArray());
        Assert.Equal([0, 1, 2], after.ListEntries!.Select(item => item.DisplayOrder).ToArray());
    }

    [Fact]
    public async Task UpdateListItem_WithMixedOldAndNewEntries_KeepsOneIdAssignsTheOtherAndDropsTheOmitted()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId,
        [
            new ItemListEntryInput(null, "Keep", false),
            new ItemListEntryInput(null, "Drop", false),
        ]);
        NodeDetails before = await Db.GetNodeAsync(listItemId);
        Guid keptId = Assert.Single(before.ListEntries!, item => item.Text == "Keep").Id;
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(await BuildItemUpdateAsync(
            listItemId,
            listEntries:
            [
                new ItemListEntryInput(keptId, "Keep edited", true),
                new ItemListEntryInput(null, "Brand new", false),
            ]));

        NodeDetails after = await Db.GetNodeAsync(listItemId);
        Assert.Equal(["Keep edited", "Brand new"], after.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal(keptId, after.ListEntries![0].Id);
        Assert.NotEqual(Guid.Empty, after.ListEntries![1].Id);
        Assert.DoesNotContain(after.ListEntries!, item => item.Text == "Drop");
        Assert.Equal([true, false], after.ListEntries!.Select(item => item.IsChecked).ToArray());
    }

    [Fact]
    public async Task UpdateListItem_WithAnEntryIdOwnedByAnotherListItem_IsRejectedAndKeepsBothLists()
    {
        Guid containerId = await CreateContainerAsync();
        Guid firstItemId = await CreateListItemAsync(containerId, [new ItemListEntryInput(null, "Mine", false)]);
        Guid secondItemId = await CreateListItemAsync(containerId, [new ItemListEntryInput(null, "Theirs", true)]);
        Guid foreignId = (await Db.GetNodeAsync(secondItemId)).ListEntries!.Single().Id;
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        UpdateItemRequest request = await BuildItemUpdateAsync(
            firstItemId,
            listEntries: [new ItemListEntryInput(foreignId, "Stolen", false)]);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));

        Assert.Contains("another List item", exception.Message);
        Assert.Equal(["Mine"], (await Db.GetNodeAsync(firstItemId)).ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal(["Theirs"], (await Db.GetNodeAsync(secondItemId)).ListEntries!.Select(item => item.Text).ToArray());
    }

    [Fact]
    public async Task UpdateListItem_WithADuplicateEntryId_IsRejectedAndKeepsTheList()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId, [new ItemListEntryInput(null, "Only", false)]);
        Guid existingId = (await Db.GetNodeAsync(listItemId)).ListEntries!.Single().Id;
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        UpdateItemRequest request = await BuildItemUpdateAsync(
            listItemId,
            listEntries:
            [
                new ItemListEntryInput(existingId, "Again", false),
                new ItemListEntryInput(existingId, "And again", true),
            ]);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));

        Assert.Equal(["Only"], (await Db.GetNodeAsync(listItemId)).ListEntries!.Select(item => item.Text).ToArray());
    }

    [Fact]
    public async Task UpdateListItem_WithAGuidEmptyEntryId_IsRejected()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId, [new ItemListEntryInput(null, "Only", false)]);
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        UpdateItemRequest request = await BuildItemUpdateAsync(
            listItemId,
            listEntries: [new ItemListEntryInput(Guid.Empty, "Bad id", false)]);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));
    }

    [Fact]
    public async Task UpdateListItem_WithAnEmptyList_ClearsTheEntries()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId,
        [
            new ItemListEntryInput(null, "First", false),
            new ItemListEntryInput(null, "Second", true),
        ]);
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        await Db.Inventory.UpdateItemAsync(await BuildItemUpdateAsync(listItemId, listEntries: []));

        Assert.Empty((await Db.GetNodeAsync(listItemId)).ListEntries!);

        await using InventoryManager.Data.InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Empty(context.ItemListEntries.Where(item => item.ItemId == listItemId));
    }

    [Fact]
    public async Task UpdateListItem_WithMoreThanTwoHundredEntries_IsRejectedAndKeepsTheStoredList()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId, [new ItemListEntryInput(null, "Only", false)]);
        List<ItemListEntryInput> tooMany = Enumerable
            .Range(0, ItemContentRules.MaxListEntriesPerListItem + 1)
            .Select(index => new ItemListEntryInput(null, $"Entry {index}", false))
            .ToList();
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        UpdateItemRequest request = await BuildItemUpdateAsync(listItemId, listEntries: tooMany);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));

        Assert.Equal(["Only"], (await Db.GetNodeAsync(listItemId)).ListEntries!.Select(item => item.Text).ToArray());
    }

    [Fact]
    public async Task UpdateListItem_WithABlankEntry_IsRejectedAndKeepsTheStoredList()
    {
        Guid containerId = await CreateContainerAsync();
        Guid listItemId = await CreateListItemAsync(containerId, [new ItemListEntryInput(null, "Only", false)]);
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        UpdateItemRequest request = await BuildItemUpdateAsync(
            listItemId,
            listEntries: [new ItemListEntryInput(null, "   ", false)]);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(request));

        Assert.Equal(["Only"], (await Db.GetNodeAsync(listItemId)).ListEntries!.Select(item => item.Text).ToArray());
    }

    private Task<Guid> CreateContainerAsync() =>
        Db.Inventory.CreateContainerAsync(new CreateContainerRequest(
            "Checklist box",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

    private Task<Guid> CreateListItemAsync(Guid containerId, IReadOnlyList<ItemListEntryInput> entries) =>
        Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries: entries));

    private async Task<UpdateItemRequest> BuildItemUpdateAsync(
        Guid listItemId,
        IReadOnlyList<ItemListEntryInput>? listEntries = null)
    {
        NodeDetails details = await Db.GetNodeAsync(listItemId);

        return new UpdateItemRequest(
            listItemId,
            details.Name,
            details.TypeId,
            details.ParentContainerId!.Value,
            details.Quantity ?? 1,
            details.ExpiryDate,
            details.MaintenanceDate,
            [],
            ListEntries: listEntries);
    }
}
