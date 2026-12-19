using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Services;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The movement log against a real migrated SQLite file: which inventory writes
/// append an entry, how entries chain, how the read side pages and filters, and
/// that tampering is both refused by the schema and detected by verification.
/// </summary>
public sealed class MovementLogServiceTests : DatabaseTest
{
    [Fact]
    public async Task MoveItem_AppendsOneEntry_RecordingBothContainerNames()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);

        await Db.Inventory.MoveItemAsync(beans, shelf);

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(beans, entry.NodeId);
        Assert.Equal(NodeKind.Item, entry.NodeKind);
        Assert.Equal("Beans", entry.NodeName);
        Assert.Equal(box, entry.FromContainerId);
        Assert.Equal("Box", entry.FromContainerName);
        Assert.Equal(shelf, entry.ToContainerId);
        Assert.Equal("Shelf", entry.ToContainerName);
        Assert.Equal(Clock.GetUtcNow(), entry.MovedAt);
    }

    [Fact]
    public async Task MoveContainer_AppendsOneEntry_ForTheContainerOnly()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid nested = await Db.AddContainerAsync("Nested", box);
        await Db.AddItemAsync("Beans", nested);

        await Db.Inventory.MoveContainerAsync(box, shelf);

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(box, entry.NodeId);
        Assert.Equal(NodeKind.Container, entry.NodeKind);
        Assert.Equal("Box", entry.NodeName);
        Assert.Equal(ReservedContainers.MainId, entry.FromContainerId);
        Assert.Equal(shelf, entry.ToContainerId);
    }

    [Fact]
    public async Task MoveItem_ToItsCurrentContainer_AppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);

        await Db.Inventory.MoveItemAsync(beans, box);

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task MoveContainer_ToItsCurrentParent_AppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        await Db.Inventory.MoveContainerAsync(box, ReservedContainers.MainId);

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task UpdateItem_WithANewContainer_AppendsOneEntry_AndARenameOnlyAppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            beans,
            "Beans renamed",
            TestInventory.CannedFoodTypeId,
            box,
            Quantity: 2,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: []));

        Assert.Empty(await EntriesAsync());

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            beans,
            "Beans renamed",
            TestInventory.CannedFoodTypeId,
            shelf,
            Quantity: 2,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: []));

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(beans, entry.NodeId);
        Assert.Equal(NodeKind.Item, entry.NodeKind);
        Assert.Equal("Beans renamed", entry.NodeName);
        Assert.Equal(box, entry.FromContainerId);
        Assert.Equal(shelf, entry.ToContainerId);
    }

    [Fact]
    public async Task UpdateContainer_WithANewParent_AppendsOneEntry_AndARenameOnlyAppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);

        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            box,
            "Box renamed",
            TestInventory.BoxContainerTypeId,
            ParentContainerId: null,
            FieldValues: []));

        Assert.Empty(await EntriesAsync());

        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            box,
            "Box renamed",
            TestInventory.BoxContainerTypeId,
            shelf,
            FieldValues: []));

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(box, entry.NodeId);
        Assert.Equal(NodeKind.Container, entry.NodeKind);
        Assert.Equal("Box renamed", entry.NodeName);
        Assert.Equal(ReservedContainers.MainId, entry.FromContainerId);
        Assert.Equal("Storage", entry.FromContainerName);
        Assert.Equal(shelf, entry.ToContainerId);
        Assert.Equal("Shelf", entry.ToContainerName);
    }

    [Fact]
    public async Task DeleteContainer_ReparentingChildren_AppendsOneEntryPerDirectChild_AndLeavesDescendantsAttached()
    {
        Guid parent = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", parent);
        Guid grandchild = await Db.AddContainerAsync("Grandchild", child);
        Guid item = await Db.AddItemAsync("Beans", parent);
        Guid note = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Packing note",
            BuiltInTypes.NoteItemTypeId,
            parent,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            NoteText: "Remember the filter"));

        await Db.Inventory.DeleteContainerAsync(parent, ContainerDeleteMode.ReparentChildren);

        List<MovementLogEntryView> entries = [.. await EntriesAsync()];
        Assert.Equal(3, entries.Count);

        MovementLogEntryView movedChild = Assert.Single(entries, entry => entry.NodeId == child);
        Assert.Equal(NodeKind.Container, movedChild.NodeKind);
        Assert.Equal("Child", movedChild.NodeName);
        Assert.Equal(parent, movedChild.FromContainerId);
        Assert.Equal("Parent", movedChild.FromContainerName);
        Assert.Equal(ReservedContainers.UnallocatedId, movedChild.ToContainerId);
        Assert.Equal("Unallocated", movedChild.ToContainerName);

        MovementLogEntryView movedItem = Assert.Single(entries, entry => entry.NodeId == item);
        Assert.Equal(NodeKind.Item, movedItem.NodeKind);
        Assert.Equal("Beans", movedItem.NodeName);
        Assert.Equal(parent, movedItem.FromContainerId);
        Assert.Equal(ReservedContainers.UnallocatedId, movedItem.ToContainerId);

        MovementLogEntryView movedNote = Assert.Single(entries, entry => entry.NodeId == note);
        Assert.Equal(NodeKind.Item, movedNote.NodeKind);
        Assert.Equal("Packing note", movedNote.NodeName);
        Assert.Equal(parent, movedNote.FromContainerId);
        Assert.Equal(ReservedContainers.UnallocatedId, movedNote.ToContainerId);

        // Only the direct children moved; the grandchild stays under its parent.
        Assert.Equal(child, (await Db.GetNodeAsync(grandchild)).ParentContainerId);
        Assert.Equal(ReservedContainers.UnallocatedId, (await Db.GetParentOfContainerAsync(child)));
    }

    [Fact]
    public async Task DeleteContainer_DeletingContents_AppendsNothing()
    {
        Guid parent = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", parent);
        await Db.AddContainerAsync("Child", parent);

        await Db.Inventory.DeleteContainerAsync(parent, ContainerDeleteMode.DeleteContents);

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task CreatingDeletingAndDuplicating_AppendNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        Guid duplicate = await Db.Inventory.DuplicateItemAsync(item);
        Guid duplicateBox = await Db.Inventory.DuplicateContainerAsync(box);
        await Db.Inventory.DeleteItemAsync(duplicate);
        await Db.Inventory.DeleteContainerAsync(duplicateBox, ContainerDeleteMode.DeleteContents);

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task RejectedMoves_LeaveTheLogUnchanged()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid nested = await Db.AddContainerAsync("Nested", top);
        Guid item = await Db.AddItemAsync("Beans", top);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveContainerAsync(top, top));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveContainerAsync(top, nested));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveContainerAsync(top, ReservedContainers.RootId));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveItemAsync(item, ReservedContainers.RootId));

        Assert.Empty(await EntriesAsync());
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(top));
        Assert.Equal(top, await Db.GetContainerOfItemAsync(item));
    }

    [Fact]
    public async Task SeveralMoves_FormAContiguousChain_ThatVerifiesAsIntact()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);

        await Db.Inventory.MoveItemAsync(beans, shelf);
        await Db.Inventory.MoveItemAsync(beans, ReservedContainers.UnallocatedId);
        await Db.Inventory.MoveContainerAsync(shelf, box);

        List<MovementLogEntryView> newestFirst = [.. await EntriesAsync()];
        Assert.Equal([3L, 2L, 1L], newestFirst.Select(entry => entry.Sequence));

        List<MovementLogEntryView> oldestFirst = [.. newestFirst];
        oldestFirst.Reverse();

        Assert.Equal(MovementLogChain.GenesisHash, oldestFirst[0].PreviousHash);

        for (int index = 1; index < oldestFirst.Count; index++)
        {
            Assert.Equal(oldestFirst[index - 1].Hash, oldestFirst[index].PreviousHash);
        }

        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();

        Assert.True(verification.IsIntact);
        Assert.Equal(3, verification.EntryCount);
        Assert.Null(verification.FirstInvalidSequence);
    }

    [Fact]
    public async Task GetEntries_ReturnsTheNewestEntryFirst()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid first = await Db.AddItemAsync("First", box);
        Guid second = await Db.AddItemAsync("Second", box);

        await Db.Inventory.MoveItemAsync(first, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(second, ReservedContainers.MainId);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(new MovementLogQuery());

        Assert.Equal(["Second", "First"], page.Entries.Select(entry => entry.NodeName));
        Assert.False(page.HasMore);
    }

    [Fact]
    public async Task GetEntries_PagesWithHasMore_AndLoadsTheNextPageFromTheOffset()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);

        await Db.Inventory.MoveItemAsync(item, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(item, box);
        await Db.Inventory.MoveItemAsync(item, ReservedContainers.UnallocatedId);

        MovementLogPage firstPage = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(Limit: 2));
        Assert.Equal([3L, 2L], firstPage.Entries.Select(entry => entry.Sequence));
        Assert.True(firstPage.HasMore);

        MovementLogPage secondPage = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(Offset: 2, Limit: 2));
        Assert.Equal([1L], secondPage.Entries.Select(entry => entry.Sequence));
        Assert.False(secondPage.HasMore);
    }

    [Fact]
    public async Task GetEntries_WithASubtreeScope_ReturnsEveryMoveIntoOutOfOrWithinIt()
    {
        Guid main = ReservedContainers.MainId;
        Guid scope = await Db.AddContainerAsync("Scope", main);
        Guid child = await Db.AddContainerAsync("Child", scope);
        Guid grandchild = await Db.AddContainerAsync("Grandchild", child);
        Guid nephew = await Db.AddContainerAsync("Nephew", child);
        Guid outside = await Db.AddContainerAsync("Outside", main);

        Guid intoScope = await Db.AddItemAsync("A into scope", outside);
        await Db.Inventory.MoveItemAsync(intoScope, scope);
        Guid intoGrandchild = await Db.AddItemAsync("B into grandchild", outside);
        await Db.Inventory.MoveItemAsync(intoGrandchild, grandchild);
        Guid outOfScope = await Db.AddItemAsync("C out of scope", scope);
        await Db.Inventory.MoveItemAsync(outOfScope, outside);
        Guid withinSubtree = await Db.AddItemAsync("D within subtree", child);
        await Db.Inventory.MoveItemAsync(withinSubtree, grandchild);
        Guid outsideToOutside = await Db.AddItemAsync("E outside", outside);
        await Db.Inventory.MoveItemAsync(outsideToOutside, main);
        Guid intoSelectedContainer = await Db.AddItemAsync("F into selected", outside);
        await Db.Inventory.MoveItemAsync(intoSelectedContainer, scope);
        Guid outOfGrandchild = await Db.AddItemAsync("G out of grandchild", grandchild);
        await Db.Inventory.MoveItemAsync(outOfGrandchild, outside);
        Guid intoChild = await Db.AddItemAsync("H into child", outside);
        await Db.Inventory.MoveItemAsync(intoChild, child);

        // A descendant container's own move, still inside the scope.
        await Db.Inventory.MoveContainerAsync(nephew, grandchild);

        // The selected container's own move has both endpoints outside its
        // subtree, so it is excluded even though the node is the scope itself.
        await Db.Inventory.MoveContainerAsync(scope, outside);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: scope, Limit: MovementLogLimits.MaxPageSize));

        Guid[] expected =
        [
            intoScope,
            intoGrandchild,
            outOfScope,
            withinSubtree,
            intoSelectedContainer,
            outOfGrandchild,
            intoChild,
            nephew,
        ];

        Assert.Equal(8, page.Entries.Count);
        Assert.Equal(
            expected.OrderBy(id => id.ToString("D")).ToArray(),
            page.Entries.Select(entry => entry.NodeId).OrderBy(id => id.ToString("D")).ToArray());
        Assert.DoesNotContain(page.Entries, entry => entry.NodeId == outsideToOutside);
        Assert.DoesNotContain(page.Entries, entry => entry.NodeId == scope);

        HashSet<Guid> subtree = [scope, child, grandchild];
        Assert.All(
            page.Entries,
            entry => Assert.True(
                subtree.Contains(entry.FromContainerId) || subtree.Contains(entry.ToContainerId),
                $"Entry {entry.Sequence} touches neither the scope nor a descendant."));
        Assert.False(page.HasMore);
        Assert.False(page.ScopeTooLarge);
    }

    [Fact]
    public async Task GetEntries_WithNodeAndSubtreeFilters_RequiresBothToMatch()
    {
        Guid main = ReservedContainers.MainId;
        Guid scope = await Db.AddContainerAsync("Scope", main);
        Guid unrelated = await Db.AddContainerAsync("Unrelated", main);
        Guid outside = await Db.AddContainerAsync("Outside", main);
        Guid inside = await Db.AddItemAsync("Inside move", outside);
        await Db.Inventory.MoveItemAsync(inside, scope);
        Guid outsideOnly = await Db.AddItemAsync("Outside move", outside);
        await Db.Inventory.MoveItemAsync(outsideOnly, main);

        MovementLogPage bothMatch = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(NodeId: inside, SubtreeContainerId: scope));
        MovementLogPage nodeOnlyOutsideSubtree = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(NodeId: outsideOnly, SubtreeContainerId: scope));
        MovementLogPage nodeInsideDifferentSubtree = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(NodeId: inside, SubtreeContainerId: unrelated));

        Assert.Equal(inside, Assert.Single(bothMatch.Entries).NodeId);
        Assert.Empty(nodeOnlyOutsideSubtree.Entries);
        Assert.Empty(nodeInsideDifferentSubtree.Entries);
    }

    [Fact]
    public async Task GetEntries_WithAnUnknownSubtreeContainer_ReturnsAnEmptyPageWithoutTheScopeError()
    {
        await Db.AddItemAsync("Beans", ReservedContainers.MainId);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: Guid.NewGuid()));

        Assert.Empty(page.Entries);
        Assert.False(page.HasMore);
        Assert.False(page.ScopeTooLarge);
    }

    [Fact]
    public async Task GetEntries_WhenTheSubtreeExceedsTheCap_ReportsTheScopeWithoutRows()
    {
        Guid scope = await Db.AddContainerAsync("Big scope", ReservedContainers.MainId);

        // Exactly the cap of 10,000 containers including the scope is allowed.
        await InsertBulkContainersAsync(scope, MovementLogLimits.MaxSubtreeContainers - 1);
        MovementLogPage atCap = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: scope));
        Assert.False(atCap.ScopeTooLarge);
        Assert.Empty(atCap.Entries);

        // One more container pushes the walk past the cap; the filter is
        // reported rather than applied partially.
        await InsertBulkContainersAsync(scope, 1);
        MovementLogPage overCap = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: scope));
        Assert.True(overCap.ScopeTooLarge);
        Assert.Empty(overCap.Entries);
        Assert.False(overCap.HasMore);
    }

    [Fact]
    public async Task GetEntries_WithASubtreeScope_UsesTheCurrentContainerTree()
    {
        Guid main = ReservedContainers.MainId;
        Guid scope = await Db.AddContainerAsync("Scope", main);
        Guid child = await Db.AddContainerAsync("Child", scope);
        Guid outside = await Db.AddContainerAsync("Outside", main);
        Guid item = await Db.AddItemAsync("Beans", outside);
        await Db.Inventory.MoveItemAsync(item, child);

        // The item's move touched the subtree when it happened, but the child is
        // now outside it. Only the child's own move out (source still the scope)
        // matches the current tree.
        await Db.Inventory.MoveContainerAsync(child, outside);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: scope));

        MovementLogEntryView entry = Assert.Single(page.Entries);
        Assert.Equal(child, entry.NodeId);
        Assert.Equal(scope, entry.FromContainerId);
        Assert.Equal(outside, entry.ToContainerId);
    }

    [Fact]
    public async Task GetEntries_WithASubtreeScope_PagesNewestFirstWithOffsetContinuation()
    {
        Guid scope = await Db.AddContainerAsync("Paged scope", ReservedContainers.MainId);
        Guid outside = await Db.AddContainerAsync("Paged outside", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Paged beans", outside);

        for (int index = 0; index < 55; index++)
        {
            await Db.Inventory.MoveItemAsync(item, index % 2 == 0 ? scope : outside);
        }

        MovementLogPage first = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: scope, Offset: 0, Limit: 10));
        MovementLogPage second = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(
                SubtreeContainerId: scope,
                Offset: first.Entries.Count,
                Limit: 10));
        MovementLogPage last = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(SubtreeContainerId: scope, Offset: 50, Limit: 10));

        Assert.Equal(10, first.Entries.Count);
        Assert.True(first.HasMore);
        Assert.Equal(
            Enumerable.Range(46, 10).Reverse().Select(value => (long)value).ToArray(),
            first.Entries.Select(entry => entry.Sequence).ToArray());

        Assert.Equal(10, second.Entries.Count);
        Assert.True(second.HasMore);
        Assert.Equal(
            Enumerable.Range(36, 10).Reverse().Select(value => (long)value).ToArray(),
            second.Entries.Select(entry => entry.Sequence).ToArray());

        Assert.Equal(5, last.Entries.Count);
        Assert.False(last.HasMore);
        Assert.Equal(
            [5L, 4L, 3L, 2L, 1L],
            last.Entries.Select(entry => entry.Sequence).ToArray());

        // The second page continues the first without overlap, and every row
        // still touches the scoped subtree.
        Assert.Equal(first.Entries[^1].Sequence - 1, second.Entries[0].Sequence);
        long[] firstTwoPages =
        [
            .. first.Entries.Select(entry => entry.Sequence),
            .. second.Entries.Select(entry => entry.Sequence),
        ];
        Assert.Equal(
            Enumerable.Range(36, 20).Reverse().Select(value => (long)value).ToArray(),
            firstTwoPages);
        Assert.All(
            first.Entries.Concat(second.Entries).Concat(last.Entries),
            entry => Assert.True(
                entry.FromContainerId == scope || entry.ToContainerId == scope,
                $"Entry {entry.Sequence} does not touch the scoped subtree."));
    }

    [Fact]
    public async Task GetEntries_WithACraftedContainerCycle_TerminatesWithAnEmptyPage()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        Guid selfParented = Guid.NewGuid();
        await InsertCraftedContainersAsync(
            (first, second),
            (second, first),
            (selfParented, selfParented));

        // A two-node parent cycle and a self-parented row are both reachable
        // only by bypassing the schema guards. The subtree walk must still stop
        // at the visited set instead of looping.
        MovementLogPage cyclePage = await Db.MovementLog
            .GetEntriesAsync(new MovementLogQuery(SubtreeContainerId: first))
            .WaitAsync(TimeSpan.FromSeconds(10));
        MovementLogPage selfPage = await Db.MovementLog
            .GetEntriesAsync(new MovementLogQuery(SubtreeContainerId: selfParented))
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(cyclePage.Entries);
        Assert.False(cyclePage.ScopeTooLarge);
        Assert.False(cyclePage.HasMore);
        Assert.Empty(selfPage.Entries);
        Assert.False(selfPage.ScopeTooLarge);
        Assert.False(selfPage.HasMore);
    }

    [Fact]
    public async Task GetEntries_WithANodeFilter_ReturnsOnlyThatNode()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", box);

        await Db.Inventory.MoveItemAsync(beans, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(rice, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(beans, box);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(NodeId: beans));

        Assert.Equal(2, page.Entries.Count);
        Assert.All(page.Entries, entry => Assert.Equal(beans, entry.NodeId));
        Assert.Equal([3L, 1L], page.Entries.Select(entry => entry.Sequence));
    }

    [Fact]
    public async Task GetEntries_ClampsAnInvalidLimitAndOffset()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await Db.Inventory.MoveItemAsync(item, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(item, box);

        MovementLogPage clampedToMinimum = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(Offset: -10, Limit: 0));

        Assert.Single(clampedToMinimum.Entries);
        Assert.Equal(2, clampedToMinimum.Entries[0].Sequence);
        Assert.True(clampedToMinimum.HasMore);
    }

    [Fact]
    public async Task GetEntries_ClampsAnOversizedLimitToTheMaximumPageSize()
    {
        await InsertRawEntriesAsync(MovementLogLimits.MaxPageSize + 1);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(Limit: int.MaxValue));

        Assert.Equal(MovementLogLimits.MaxPageSize, page.Entries.Count);
        Assert.True(page.HasMore);
        Assert.Equal(MovementLogLimits.MaxPageSize + 1, page.Entries[0].Sequence);
    }

    [Fact]
    public async Task ReadingAndVerifying_DoNotChangeTheDatabaseFile()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await Db.Inventory.MoveItemAsync(item, ReservedContainers.MainId);

        byte[] before = await ReadSharedAsync(Db.DatabasePath);

        await Db.MovementLog.GetEntriesAsync(new MovementLogQuery());
        await Db.MovementLog.VerifyAsync();

        Assert.Equal(before, await ReadSharedAsync(Db.DatabasePath));
    }

    [Fact]
    public async Task VerifyAsync_WithAnUpdatedRow_ReportsTheFirstInvalidSequence()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", box);
        await Db.Inventory.MoveItemAsync(beans, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(rice, ReservedContainers.MainId);

        // Simulate tampering that got past the triggers: the verifier must still
        // detect the changed content at its sequence.
        await Db.ExecuteSqlAsync("DROP TRIGGER \"TR_MovementLogEntries_NoUpdate\";");
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE MovementLogEntries SET NodeName = 'Tampered' WHERE Sequence = 2;");

        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
        Assert.Equal(2, verification.FirstInvalidSequence);
        Assert.Equal("its stored hash does not match its content", verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_WithADeletedMiddleRow_ReportsTheGapAtItsSuccessor()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", box);
        Guid oats = await Db.AddItemAsync("Oats", box);
        await Db.Inventory.MoveItemAsync(beans, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(rice, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(oats, ReservedContainers.MainId);

        await Db.ExecuteSqlAsync("DROP TRIGGER \"TR_MovementLogEntries_NoDelete\";");
        await Db.ExecuteSqlAsync("DELETE FROM MovementLogEntries WHERE Sequence = 2;");

        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
        Assert.Equal(3, verification.FirstInvalidSequence);
        Assert.Equal("entry 3 was expected to be entry 2", verification.Reason);
    }

    [Fact]
    public async Task Export_ContainsNoMovementLogRecords()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await Db.Inventory.MoveItemAsync(item, ReservedContainers.MainId);

        string path = Path.Combine(Db.Directory, "export.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(path);

        string[] lines = await File.ReadAllLinesAsync(path);
        Assert.NotEmpty(lines);

        // The log is local audit history, not inventory: no record type names it.
        Assert.DoesNotContain(lines, line => line.Contains("movement", StringComparison.OrdinalIgnoreCase));

        JsonObject manifest = JsonNode.Parse(lines[0])!.AsObject();
        Assert.Equal("manifest", (string?)manifest["recordType"]);
        Assert.All(
            lines.Skip(1),
            line => Assert.False(string.IsNullOrWhiteSpace((string?)JsonNode.Parse(line)!["recordType"])));
    }

    [Fact]
    public async Task ImportJsonLines_LeavesTheTargetMovementLogUntouched()
    {
        Guid box = await Db.AddContainerAsync("Exported box", ReservedContainers.MainId);
        await Db.AddItemAsync("Exported beans", box);
        string path = Path.Combine(Db.Directory, "export.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(path);

        await using TestDatabase target = await TestDatabase.CreateSeparateAsync(Clock);
        Guid targetBox = await target.AddContainerAsync("Target box", ReservedContainers.MainId);
        Guid targetItem = await target.AddItemAsync("Target beans", targetBox);
        await target.Inventory.MoveItemAsync(targetItem, ReservedContainers.MainId);

        MovementLogPage before = await target.MovementLog.GetEntriesAsync(new MovementLogQuery());

        await target.Importer.ImportJsonLinesAsync(path);

        MovementLogPage after = await target.MovementLog.GetEntriesAsync(new MovementLogQuery());
        Assert.Equal(
            before.Entries.Select(entry => (entry.Sequence, entry.Hash)),
            after.Entries.Select(entry => (entry.Sequence, entry.Hash)));
        Assert.True((await target.MovementLog.VerifyAsync()).IsIntact);
    }

    [Fact]
    public async Task ImportDatabase_FromASourceWithLogEntries_DoesNotImportThemAndLeavesTheSourceUnchanged()
    {
        await using TestDatabase source = await TestDatabase.CreateSeparateAsync(Clock);
        Guid sourceBox = await source.AddContainerAsync("Source box", ReservedContainers.MainId);
        Guid sourceItem = await source.AddItemAsync("Source beans", sourceBox);
        await source.Inventory.MoveItemAsync(sourceItem, ReservedContainers.MainId);
        Assert.Single((await source.MovementLog.GetEntriesAsync(new MovementLogQuery())).Entries);

        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);

        ImportResult result = await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.True(result.Items > 0);
        Assert.Empty(await EntriesAsync());
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
    }

    [Fact]
    public async Task AddingAnAttachment_AppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        await Db.Attachments.AddAsync(
            box,
            "manual.txt",
            "text/plain",
            new MemoryStream([1, 2, 3]));

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task ReplacingAttachmentBytesInPlace_AppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            box,
            "manual.txt",
            "text/plain",
            new MemoryStream([1, 2, 3]));

        await Db.Attachments.ReplaceAsync(
            added.Id,
            "Renamed manual",
            "renamed.txt",
            "text/plain",
            new MemoryStream([4, 5]));

        await Db.Attachments.ReplaceAsync(
            added.Id,
            "Renamed manual",
            "renamed.txt",
            "text/plain",
            new MemoryStream([6]),
            newContainerId: box);

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task ReplacingAttachmentBytesWithANewContainer_AppendsOneEntry_AndTheChainVerifies()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            box,
            "manual.txt",
            "text/plain",
            new MemoryStream([1, 2, 3]));

        await Db.Attachments.ReplaceAsync(
            added.Id,
            "Moved manual",
            "moved.txt",
            "text/plain",
            new MemoryStream([4, 5, 6]),
            newContainerId: shelf);

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(added.Id, entry.NodeId);
        Assert.Equal(NodeKind.Item, entry.NodeKind);
        Assert.Equal("Moved manual", entry.NodeName);
        Assert.Equal(box, entry.FromContainerId);
        Assert.Equal("Box", entry.FromContainerName);
        Assert.Equal(shelf, entry.ToContainerId);
        Assert.Equal("Shelf", entry.ToContainerName);
        Assert.Equal(shelf, await Db.GetContainerOfItemAsync(added.Id));

        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();
        Assert.True(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
    }

    [Fact]
    public async Task ReplacingAttachmentBytesIntoRoot_IsRejectedAndAppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            box,
            "manual.txt",
            "text/plain",
            new MemoryStream([1, 2, 3]));

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "Moved manual",
                "moved.txt",
                "text/plain",
                new MemoryStream([4, 5, 6]),
                newContainerId: ReservedContainers.RootId));

        Assert.Empty(await EntriesAsync());
        Assert.Equal(box, await Db.GetContainerOfItemAsync(added.Id));
    }

    [Fact]
    public async Task ReplacingAttachmentBytesWithAMissingPayload_IsRejectedAndAppendsNothing()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            box,
            "manual.txt",
            "text/plain",
            new MemoryStream([1, 2, 3]));
        await Db.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM ItemAttachments WHERE ItemId = {added.Id};");

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "Moved manual",
                "moved.txt",
                "text/plain",
                new MemoryStream([4, 5, 6]),
                newContainerId: shelf));

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task GetEntries_TruncatesACraftedOversizedName_AndVerificationReportsThatEntry()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await Db.Inventory.MoveItemAsync(item, ReservedContainers.MainId);

        string oversized = new('n', MovementLogLimits.MaxStoredNameLength + 88);
        await Db.ExecuteSqlAsync("DROP TRIGGER \"TR_MovementLogEntries_NoUpdate\";");
        await Db.ExecuteSqlInterpolatedAsync($"""
            UPDATE MovementLogEntries
            SET NodeName = {oversized},
                FromContainerName = {oversized},
                ToContainerName = {oversized}
            WHERE Sequence = 1;
            """);

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(MovementLogLimits.MaxStoredNameLength, entry.NodeName.Length);
        Assert.Equal(MovementLogLimits.MaxStoredNameLength, entry.FromContainerName.Length);
        Assert.Equal(MovementLogLimits.MaxStoredNameLength, entry.ToContainerName.Length);

        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();
        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.FirstInvalidSequence);
        Assert.Equal("its stored hash does not match its content", verification.Reason);
    }

    [Fact]
    public async Task MovingWithACraftedName_StoresDisplaySafeTextTruncatedBeforeHashing_AndVerifies()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);

        // Bypass NameRules on the write side the way an imported or crafted
        // database can: a control character, a bidi override, and an overlong
        // name. The log writer must sanitise and truncate before hashing.
        string craftedItemName =
            "bad\u0007name\u202E" + new string('x', NameRules.MaxNodeNameLength);
        string craftedContainerName = "Box\u0007Name";
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE Items SET Name = {craftedItemName} WHERE Id = {item};");
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE Containers SET Name = {craftedContainerName} WHERE Id = {box};");

        await Db.Inventory.MoveItemAsync(item, shelf);

        MovementLogEntryView entry = Assert.Single(await EntriesAsync());
        Assert.Equal(NameRules.MaxNodeNameLength, entry.NodeName.Length);
        Assert.StartsWith("bad\uFFFDname\uFFFD", entry.NodeName);
        Assert.DoesNotContain('\u0007', entry.NodeName);
        Assert.DoesNotContain('\u202E', entry.NodeName);
        Assert.Equal("Box\uFFFDName", entry.FromContainerName);
        Assert.Equal("Shelf", entry.ToContainerName);

        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();
        Assert.True(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
    }

    [Fact]
    public async Task TwoParallelMoves_ProduceAContiguousChainOrOneCleanFailure()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", box);

        // Separate service instances and contexts, started together so the two
        // writer transactions overlap when the scheduler allows it.
        InventoryService firstService = Db.Inventory;
        InventoryService secondService = Db.Inventory;
        Task first = firstService.MoveItemAsync(beans, shelf);
        Task second = secondService.MoveItemAsync(rice, shelf);

        Exception? firstFailure = await CaptureFailureAsync(first);
        Exception? secondFailure = await CaptureFailureAsync(second);

        Assert.True(
            firstFailure is null || secondFailure is null,
            $"Both parallel moves failed: {firstFailure?.Message} / {secondFailure?.Message}");

        Guid? beansParent = await Db.GetContainerOfItemAsync(beans);
        Guid? riceParent = await Db.GetContainerOfItemAsync(rice);
        List<MovementLogEntryView> entries = [.. await EntriesAsync()];

        int successes = (beansParent == shelf ? 1 : 0) + (riceParent == shelf ? 1 : 0);
        Assert.InRange(successes, 1, 2);
        Assert.Equal(successes, entries.Count);

        // Newest first, contiguous, no duplicate sequence: exactly one ordered
        // chain no matter which writer won.
        long[] expectedSequences = Enumerable
            .Range(1, entries.Count)
            .Reverse()
            .Select(value => (long)value)
            .ToArray();
        Assert.Equal(expectedSequences, entries.Select(entry => entry.Sequence).ToArray());

        if (firstFailure is not null)
        {
            Assert.Equal(box, beansParent);
            Assert.DoesNotContain(entries, entry => entry.NodeId == beans);
        }

        if (secondFailure is not null)
        {
            Assert.Equal(box, riceParent);
            Assert.DoesNotContain(entries, entry => entry.NodeId == rice);
        }

        Assert.True((await Db.MovementLog.VerifyAsync()).IsIntact);
    }

    [Fact]
    public async Task AMoveWhoseLaterWriteFails_LeavesNoLogRow()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);

        // The log entry is appended to the same context before SaveChanges. A
        // database-side failure of the item write must roll the entry back with
        // it, so a failed move never leaves a log row behind.
        await Db.ExecuteSqlAsync(
            "CREATE TRIGGER \"TR_Test_RejectItemUpdate\" BEFORE UPDATE ON \"Items\" " +
            "BEGIN SELECT RAISE(ABORT, 'forced failure'); END;");

        await Assert.ThrowsAsync<DbUpdateException>(
            () => Db.Inventory.MoveItemAsync(item, shelf));

        Assert.Empty(await EntriesAsync());
        Assert.Equal(box, await Db.GetContainerOfItemAsync(item));
    }

    private async Task<IReadOnlyList<MovementLogEntryView>> EntriesAsync() =>
        (await Db.MovementLog.GetEntriesAsync(
            new MovementLogQuery(Limit: MovementLogLimits.MaxPageSize))).Entries;

    /// <summary>
    /// Inserts containers whose parent references are impossible through the
    /// service: a two-node cycle and a self-parented row. Foreign keys are off so
    /// the pair can reference each other, and check constraints are off for the
    /// self-parent guard, matching the technique used for other corrupt-state tests.
    /// </summary>
    private async Task InsertCraftedContainersAsync(
        params (Guid Id, Guid ParentContainerId)[] rows)
    {
        DateTimeOffset now = Clock.GetUtcNow();

        await using InventoryDbContext context = await Db.CreateContextAsync();
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
        await context.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;");

        try
        {
            foreach ((Guid id, Guid parentContainerId) in rows)
            {
                string name = "Crafted " + id.ToString("N")[..8];
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Containers
                        (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt)
                    VALUES
                        ({id}, {name}, {TestInventory.BoxContainerTypeId},
                         {parentContainerId}, {now}, {now});
                    """);
            }
        }
        finally
        {
            await context.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;");
            await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
        }
    }

    /// <summary>
    /// Inserts ordinary containers straight into the table, bypassing the
    /// per-node service so a subtree can exceed the reader's cap quickly.
    /// </summary>
    private async Task InsertBulkContainersAsync(Guid parentId, int count)
    {
        const int batchSize = 1000;
        string timestamp = Clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);
        string parent = parentId.ToString().ToUpperInvariant();
        string typeId = TestInventory.BoxContainerTypeId.ToString().ToUpperInvariant();

        for (int start = 0; start < count; start += batchSize)
        {
            int end = Math.Min(start + batchSize, count);
            StringBuilder sql = new(
                "INSERT INTO Containers " +
                "(Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt) VALUES ");

            for (int index = start; index < end; index++)
            {
                if (index > start)
                {
                    sql.Append(',');
                }

                string id = Guid.NewGuid().ToString().ToUpperInvariant();
                sql.Append(CultureInfo.InvariantCulture,
                    $"('{id}', 'Bulk {index:D5}', '{typeId}', '{parent}', '{timestamp}', '{timestamp}')");
            }

            sql.Append(';');
            await Db.ExecuteSqlAsync(sql.ToString());
        }
    }

    /// <summary>
    /// Writes syntactically valid rows straight into the append-only table. The
    /// hash values are deliberately not a real chain; tests that insert this way
    /// only exercise the read side's bounds.
    /// </summary>
    private async Task InsertRawEntriesAsync(int count)
    {
        const int batchSize = 200;
        string hash = new('a', MovementLogChain.HashLength);
        string timestamp = "2026-10-29T12:00:00.0000000+00:00";

        for (int start = 1; start <= count; start += batchSize)
        {
            int end = Math.Min(start + batchSize - 1, count);
            StringBuilder sql = new(
                "INSERT INTO MovementLogEntries " +
                "(Sequence, NodeId, NodeKind, NodeName, FromContainerId, FromContainerName, " +
                "ToContainerId, ToContainerName, MovedAt, PreviousHash, Hash) VALUES ");

            for (int sequence = start; sequence <= end; sequence++)
            {
                if (sequence > start)
                {
                    sql.Append(',');
                }

                string nodeId = Guid.NewGuid().ToString().ToUpperInvariant();

                sql.Append(CultureInfo.InvariantCulture,
                    $"({sequence}, '{nodeId}', 'Item', 'Item {sequence}', '{nodeId}', 'Home', " +
                    $"'{nodeId}', 'Unallocated', '{timestamp}', '{hash}', '{hash}')");
            }

            sql.Append(';');
            await Db.ExecuteSqlAsync(sql.ToString());
        }
    }

    private static async Task<byte[]> ReadSharedAsync(string path)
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

    private static async Task<Exception?> CaptureFailureAsync(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
