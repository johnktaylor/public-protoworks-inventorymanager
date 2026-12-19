using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The tree invariants from AGENTS.md: one parent per node, one root, the
/// reserved scaffolding, and the two delete paths.
/// </summary>
public sealed class DomainTreeTests : DatabaseTest
{
    [Fact]
    public async Task Root_IsTheOnlyParentlessContainer_WithMainAndUnallocatedAsParallelChildren()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();

        List<Container> parentless = await context.Containers
            .AsNoTracking()
            .Where(container => container.ParentContainerId == null)
            .ToListAsync();

        Container root = Assert.Single(parentless);
        Assert.Equal(ReservedContainers.RootId, root.Id);
        Assert.Equal(ReservedContainers.RootName, root.Name);

        List<Container> rootChildren = await context.Containers
            .AsNoTracking()
            .Where(container => container.ParentContainerId == root.Id)
            .ToListAsync();

        Assert.Equal(2, rootChildren.Count);
        Assert.Contains(rootChildren, child => child.Id == ReservedContainers.MainId);
        Assert.Contains(rootChildren, child => child.Id == ReservedContainers.UnallocatedId);
        Assert.All(rootChildren, child => Assert.Equal(root.Id, child.ParentContainerId));

        Container main = Assert.Single(rootChildren, child => child.Id == ReservedContainers.MainId);
        Container unallocated = Assert.Single(rootChildren, child => child.Id == ReservedContainers.UnallocatedId);
        Assert.NotEqual(main.ContainerTypeId, unallocated.ContainerTypeId);
        Assert.Equal(ReservedContainerTypes.UnallocatedId, unallocated.ContainerTypeId);
    }

    [Fact]
    public async Task CreateItem_WithoutAContainer_LandsInUnallocated()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetContainerOfItemAsync(itemId));
    }

    [Fact]
    public async Task CreateContainer_WithoutAParent_LandsInUnallocated()
    {
        Guid containerId = await Db.AddContainerAsync("Spare box");

        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetParentOfContainerAsync(containerId));
    }

    [Fact]
    public async Task CreateItem_WithRootAsContainer_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync("Beans", containerId: ReservedContainers.RootId));

        Assert.Contains("Root", exception.Message);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateContainer_WithRootAsParent_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddContainerAsync("Not under root", parentId: ReservedContainers.RootId));

        Assert.Contains("Root", exception.Message);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task MoveContainer_IntoItself_IsRejectedAndLeavesTheTreeUnchanged()
    {
        Guid containerId = await Db.AddContainerAsync("Box A", ReservedContainers.MainId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveContainerAsync(containerId, containerId));

        Assert.Contains("itself", exception.Message);
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(containerId));
    }

    [Fact]
    public async Task MoveContainer_IntoADeepDescendant_IsRejectedAndLeavesTheTreeUnchanged()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid middle = await Db.AddContainerAsync("Middle", top);
        Guid deep = await Db.AddContainerAsync("Deep", middle);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveContainerAsync(top, deep));

        Assert.Contains("descendant", exception.Message);
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(top));
        Assert.Equal(top, await Db.GetParentOfContainerAsync(middle));
        Assert.Equal(middle, await Db.GetParentOfContainerAsync(deep));
    }

    [Fact]
    public async Task MoveContainer_UnderRoot_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveContainerAsync(containerId, ReservedContainers.RootId));

        Assert.Contains("Root", exception.Message);
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(containerId));
    }

    [Fact]
    public async Task MoveItem_ToItsCurrentContainer_DoesNotChangeUpdatedAt()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        DateTimeOffset before = (await Db.GetNodeAsync(item)).UpdatedAt;

        Clock.Advance(TimeSpan.FromMinutes(5));
        await Db.Inventory.MoveItemAsync(item, source);

        Assert.Equal(before, (await Db.GetNodeAsync(item)).UpdatedAt);
        Assert.Equal(source, await Db.GetContainerOfItemAsync(item));
    }

    [Fact]
    public async Task MoveContainer_ToItsCurrentParent_DoesNotChangeUpdatedAt()
    {
        Guid parent = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        Guid container = await Db.AddContainerAsync("Child", parent);
        DateTimeOffset before = (await Db.GetNodeAsync(container)).UpdatedAt;

        Clock.Advance(TimeSpan.FromMinutes(5));
        await Db.Inventory.MoveContainerAsync(container, parent);

        Assert.Equal(before, (await Db.GetNodeAsync(container)).UpdatedAt);
        Assert.Equal(parent, await Db.GetParentOfContainerAsync(container));
    }

    [Fact]
    public async Task MoveItem_ToAnotherBranch_ChangesOnlyItsContainer()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        Guid sibling = await Db.AddItemAsync("Rice", source);

        await Db.Inventory.MoveItemAsync(item, target);

        Assert.Equal(target, await Db.GetContainerOfItemAsync(item));
        Assert.Equal(source, await Db.GetContainerOfItemAsync(sibling));
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(target));
    }

    [Fact]
    public async Task MoveItem_UnderRoot_IsRejectedAndLeavesTheItemUnchanged()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(item, ReservedContainers.RootId));

        Assert.Equal(source, await Db.GetContainerOfItemAsync(item));
    }

    [Fact]
    public async Task MoveItem_ToAMissingContainer_IsRejected()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(item, Guid.NewGuid()));

        Assert.Equal(source, await Db.GetContainerOfItemAsync(item));
    }

    public static TheoryData<string> ReservedMoveTargets() =>
    [
        ReservedContainers.MainId.ToString("D"),
        ReservedContainers.UnallocatedId.ToString("D"),
    ];

    [Theory]
    [MemberData(nameof(ReservedMoveTargets))]
    public async Task MoveItem_ToAReservedContainer_ChangesOnlyItsContainerAndTimestamp(string targetIdText)
    {
        Guid targetId = Guid.Parse(targetIdText);
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        NodeDetails created = await Db.GetNodeAsync(item);
        Clock.Advance(TimeSpan.FromHours(1));

        await Db.Inventory.MoveItemAsync(item, targetId);

        NodeDetails moved = await Db.GetNodeAsync(item);
        Assert.Equal(targetId, await Db.GetContainerOfItemAsync(item));
        Assert.Equal(Clock.GetUtcNow(), moved.UpdatedAt);
        Assert.Equal(created.CreatedAt, moved.CreatedAt);
        Assert.Equal("Beans", moved.Name);
    }

    [Fact]
    public async Task MoveItem_WhenTheItemDoesNotExist_IsRejectedAndChangesNothing()
    {
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(Guid.NewGuid(), target));

        Assert.Contains("item was not found", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task MoveItem_WhenTheTargetIsMissingOrRoot_IsRejectedAndLeavesParentAndTimestampUnchanged()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        NodeDetails created = await Db.GetNodeAsync(item);
        Clock.Advance(TimeSpan.FromHours(1));
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(item, Guid.NewGuid()));
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(item, ReservedContainers.RootId));
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);

        NodeDetails unchanged = await Db.GetNodeAsync(item);
        Assert.Equal(source, unchanged.ParentContainerId);
        Assert.Equal(created.UpdatedAt, unchanged.UpdatedAt);
    }

    [Fact]
    public async Task MoveContainer_ToAnotherBranch_UpdatesOneParentAndKeepsDescendants()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", source);
        Guid grandchild = await Db.AddContainerAsync("Grandchild", child);
        Guid item = await Db.AddItemAsync("Soup", containerId: grandchild);

        await Db.Inventory.MoveContainerAsync(source, target);

        Assert.Equal(target, await Db.GetParentOfContainerAsync(source));
        Assert.Equal(source, await Db.GetParentOfContainerAsync(child));
        Assert.Equal(child, await Db.GetParentOfContainerAsync(grandchild));
        Assert.Equal(grandchild, await Db.GetContainerOfItemAsync(item));
    }

    [Fact]
    public async Task RenameAndRetype_OfRootOrUnallocated_IsRejected()
    {
        Guid boxTypeId = TestInventory.BoxContainerTypeId;

        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.UpdateContainerAsync(
            new UpdateContainerRequest(ReservedContainers.RootId, "Renamed", boxTypeId, null, [])));

        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.UpdateContainerAsync(
            new UpdateContainerRequest(ReservedContainers.UnallocatedId, "Renamed", boxTypeId, null, [])));

        NodeDetails root = await Db.GetNodeAsync(ReservedContainers.RootId);
        NodeDetails unallocated = await Db.GetNodeAsync(ReservedContainers.UnallocatedId);
        Assert.Equal(ReservedContainers.RootName, root.Name);
        Assert.Equal(ReservedContainers.UnallocatedName, unallocated.Name);
    }

    [Fact]
    public async Task ReservedContainers_CannotBeDeletedOrDuplicated()
    {
        Guid[] reserved =
        [
            ReservedContainers.RootId,
            ReservedContainers.MainId,
            ReservedContainers.UnallocatedId,
        ];

        foreach (Guid id in reserved)
        {
            await Assert.ThrowsAsync<InventoryRuleException>(
                () => Db.Inventory.DeleteContainerAsync(id, ContainerDeleteMode.DeleteContents));
            await Assert.ThrowsAsync<InventoryRuleException>(
                () => Db.Inventory.DuplicateContainerAsync(id));
        }

        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task MainContainer_CanBeRenamed_ButNotMoved()
    {
        NodeDetails main = await Db.GetNodeAsync(ReservedContainers.MainId);

        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            ReservedContainers.MainId,
            "Our home",
            main.TypeId,
            ReservedContainers.RootId,
            []));

        NodeDetails renamed = await Db.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Our home", renamed.Name);
        Assert.Equal(ReservedContainers.RootId, renamed.ParentContainerId);

        Guid outside = await Db.AddContainerAsync("Outside", ReservedContainers.UnallocatedId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
                ReservedContainers.MainId,
                "Our home",
                main.TypeId,
                outside,
                [])));

        Assert.Contains("main container", exception.Message);
        Assert.Equal(
            ReservedContainers.RootId,
            await Db.GetParentOfContainerAsync(ReservedContainers.MainId));
    }

    [Fact]
    public async Task DeleteContainer_DeleteContents_RemovesTheWholeMixedSubtree()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid nested = await Db.AddContainerAsync("Nested", top);
        await Db.AddItemAsync("Item in top", containerId: top);
        await Db.AddItemAsync("Item in nested", containerId: nested);

        DeleteContainerResult result = await Db.Inventory.DeleteContainerAsync(
            top,
            ContainerDeleteMode.DeleteContents);

        Assert.Equal(2, result.DeletedContainers);
        Assert.Equal(2, result.DeletedItems);
        Assert.Equal(0, result.ReparentedContainers);
        Assert.Equal(0, result.ReparentedItems);
        Assert.Null(await Db.Tree.GetNodeAsync(top));
        Assert.Null(await Db.Tree.GetNodeAsync(nested));
        Assert.Equal(0, await Db.CountItemsAsync());
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task DeleteContainer_ReparentChildren_MovesDirectChildrenOnlyToUnallocated()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid directContainer = await Db.AddContainerAsync("Direct container", top);
        Guid nested = await Db.AddContainerAsync("Nested", directContainer);
        Guid directItem = await Db.AddItemAsync("Direct item", containerId: top);
        Guid nestedItem = await Db.AddItemAsync("Nested item", containerId: nested);

        DeleteContainerResult result = await Db.Inventory.DeleteContainerAsync(
            top,
            ContainerDeleteMode.ReparentChildren);

        Assert.Equal(1, result.DeletedContainers);
        Assert.Equal(0, result.DeletedItems);
        Assert.Equal(1, result.ReparentedContainers);
        Assert.Equal(1, result.ReparentedItems);

        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetParentOfContainerAsync(directContainer));
        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetContainerOfItemAsync(directItem));

        // Descendants stay attached to the direct child that moved.
        Assert.Equal(directContainer, await Db.GetParentOfContainerAsync(nested));
        Assert.Equal(nested, await Db.GetContainerOfItemAsync(nestedItem));

        Assert.Null(await Db.Tree.GetNodeAsync(top));
        Assert.NotNull(await Db.Tree.GetNodeAsync(directContainer));
    }

    [Fact]
    public async Task DeleteContainer_EmptyContainer_ReparentsAndDeletesNothingElse()
    {
        Guid empty = await Db.AddContainerAsync("Empty", ReservedContainers.MainId);

        DeleteContainerResult result = await Db.Inventory.DeleteContainerAsync(
            empty,
            ContainerDeleteMode.ReparentChildren);

        Assert.Equal(1, result.DeletedContainers);
        Assert.Equal(0, result.DeletedItems);
        Assert.Equal(0, result.ReparentedContainers);
        Assert.Equal(0, result.ReparentedItems);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task DeleteContainer_WithFieldValues_DeletesTheValuesWithTheSubtree()
    {
        Guid container = await Db.AddContainerAsync(
            "Annotated",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BoxLabelFieldId, "Shelf A")]);

        Guid item = await Db.AddItemAsync(
            "Soup",
            containerId: container,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await Db.Inventory.DeleteContainerAsync(container, ContainerDeleteMode.DeleteContents);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Equal(0, await context.ContainerFieldValues.CountAsync());
        Assert.Equal(0, await context.ItemFieldValues.CountAsync());
        Assert.Null(await context.Items.FirstOrDefaultAsync(row => row.Id == item));
    }

    [Fact]
    public async Task GetSubtreeSummary_CountsTheContainerItselfAndSplitsDirectFromTotal()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", top);
        Guid grandchild = await Db.AddContainerAsync("Grandchild", child);
        await Db.AddItemAsync("Direct", containerId: top);
        await Db.AddItemAsync("Deep", containerId: grandchild);

        SubtreeSummary summary = await Db.Tree.GetSubtreeSummaryAsync(top);

        Assert.Equal(3, summary.ContainerCount);
        Assert.Equal(2, summary.ItemCount);
        Assert.Equal(1, summary.DirectChildContainerCount);
        Assert.Equal(1, summary.DirectChildItemCount);
    }

    [Fact]
    public async Task DeleteContainer_WithAnUnknownMode_RejectsAndLeavesTheTreeUnchanged()
    {
        Guid container = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.DeleteContainerAsync(
            container,
            (ContainerDeleteMode)99));

        Assert.NotNull(await Db.Tree.GetNodeAsync(container));
        Assert.Equal(4, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task Items_AreLeaves_AndNeverAppearAsParents()
    {
        Guid item = await Db.AddItemAsync("Beans");

        IReadOnlyList<NodeSummary> children = await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        NodeSummary summary = Assert.Single(children, child => child.Id == item);

        Assert.Equal(NodeKind.Item, summary.Kind);
        Assert.Equal(0, summary.ChildCount);
        Assert.DoesNotContain(
            await Db.Tree.GetContainerChoicesAsync(),
            choice => choice.Id == item);
    }
}
