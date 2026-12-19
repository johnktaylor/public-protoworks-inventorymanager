using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Read-side queries: ordering, child counts, ancestors/paths, parent choices,
/// and missing-node handling.
/// </summary>
public sealed class TreeQueryTests : DatabaseTest
{
    [Fact]
    public async Task GetChildren_ReturnsContainersFirstThenItems_EachGroupSortedCaseInsensitively()
    {
        Guid main = ReservedContainers.MainId;
        Guid zebra = await Db.AddContainerAsync("Zebra", main);
        Guid alpha = await Db.AddContainerAsync("alpha", main);
        Guid beta = await Db.AddItemAsync("Beta", main);
        Guid apple = await Db.AddItemAsync("apple", main);

        IReadOnlyList<NodeSummary> children = await Db.Tree.GetChildrenAsync(main);

        Assert.Equal(
            [NodeKind.Container, NodeKind.Container, NodeKind.Item, NodeKind.Item],
            children.Select(child => child.Kind).ToArray());
        Assert.Equal(["alpha", "Zebra", "apple", "Beta"], children.Select(child => child.Name).ToArray());
        Assert.Equal([alpha, zebra, apple, beta], children.Select(child => child.Id).ToArray());
    }

    [Fact]
    public async Task GetChildren_ChildCountIncludesBothContainersAndItems()
    {
        Guid parent = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        await Db.AddContainerAsync("Child container", parent);
        await Db.AddItemAsync("Child item", parent);
        await Db.AddItemAsync("Second child item", parent);

        IReadOnlyList<NodeSummary> mainChildren = await Db.Tree.GetChildrenAsync(ReservedContainers.MainId);
        NodeSummary summary = Assert.Single(mainChildren, child => child.Id == parent);
        Assert.Equal(3, summary.ChildCount);
    }

    [Fact]
    public async Task GetAncestorsAndPath_ReturnRootFirst()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid middle = await Db.AddContainerAsync("Middle", top);
        Guid leaf = await Db.AddContainerAsync("Leaf", middle);
        Guid item = await Db.AddItemAsync("Beans", middle);

        IReadOnlyList<ContainerPathNode> ancestors = await Db.Tree.GetAncestorsAsync(leaf);
        Assert.Equal(
            [ReservedContainers.RootId, ReservedContainers.MainId, top, middle],
            ancestors.Select(node => node.Id).ToArray());
        Assert.Equal(["Root", "Storage", "Top", "Middle"], ancestors.Select(node => node.Name).ToArray());

        IReadOnlyList<ContainerPathNode> containerPath = await Db.Tree.GetPathAsync(leaf);
        Assert.Equal(ancestors.Select(node => node.Id).ToArray(), containerPath.Select(node => node.Id).ToArray());

        IReadOnlyList<ContainerPathNode> itemPath = await Db.Tree.GetPathAsync(item);
        Assert.Equal(
            [ReservedContainers.RootId, ReservedContainers.MainId, top, middle],
            itemPath.Select(node => node.Id).ToArray());
    }

    [Fact]
    public async Task TypeIconKeyFlowsThroughSummariesAndDetails_AndRefreshesAfterATypeEdit()
    {
        Guid itemTypeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Icon gear",
            ItemKind.Equipment,
            [],
            IconKey: "tent"));
        Guid containerTypeId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Icon vault",
            [],
            IconKey: "shelf"));
        Guid itemId = await Db.AddItemAsync(
            "Icon radio",
            ReservedContainers.MainId,
            itemTypeId);
        Guid containerId = await Db.AddContainerAsync(
            "Icon cellar",
            ReservedContainers.MainId,
            containerTypeId);

        IReadOnlyList<NodeSummary> children = await Db.Tree.GetChildrenAsync(ReservedContainers.MainId);
        NodeSummary itemSummary = Assert.Single(children, node => node.Id == itemId);
        NodeSummary containerSummary = Assert.Single(children, node => node.Id == containerId);
        Assert.Equal("tent", itemSummary.TypeIconKey);
        Assert.Equal("shelf", containerSummary.TypeIconKey);

        NodeDetails itemDetails = await Db.GetNodeAsync(itemId);
        NodeDetails containerDetails = await Db.GetNodeAsync(containerId);
        Assert.Equal("tent", itemDetails.TypeIconKey);
        Assert.Equal("shelf", containerDetails.TypeIconKey);

        InventoryNodeViewModel node = new(Db.Tree, itemSummary, _ => { });
        Assert.Equal("tent", node.IconKey);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            itemTypeId,
            "Icon gear",
            ItemKind.Equipment,
            [],
            IconKey: "wrench"));
        await node.RefreshSummaryAsync();

        Assert.Equal("wrench", node.TypeIconKey);
        Assert.Equal("wrench", node.IconKey);
    }

    [Fact]
    public async Task GetContainerChoices_IncludesRootForPathBuilding_AndEveryContainer()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();

        Assert.Equal(4, choices.Count);
        ContainerChoice root = Assert.Single(choices, choice => choice.Id == ReservedContainers.RootId);
        Assert.Null(root.ParentContainerId);
        Assert.Contains(choices, choice => choice.Id == box && choice.ParentContainerId == ReservedContainers.MainId);
        Assert.Contains(
            choices,
            choice => choice.Id == ReservedContainers.UnallocatedId && choice.IsSystem);
        Assert.All(choices, choice => Assert.False(string.IsNullOrWhiteSpace(choice.TypeName)));
    }

    [Fact]
    public async Task GetContainerChoices_IsOrderedByNameThenId_AndStaysStableWhenOneIsInserted()
    {
        Guid zulu = await Db.AddContainerAsync("Zulu", ReservedContainers.MainId);
        Guid alpha = await Db.AddContainerAsync("Alpha", ReservedContainers.MainId);
        Guid mike = await Db.AddContainerAsync("Mike", ReservedContainers.MainId);

        IReadOnlyList<ContainerChoice> before = await Db.Tree.GetContainerChoicesAsync();

        // Paging depends on a deterministic order, or a page boundary can skip or
        // repeat an entry.
        Assert.True(IndexOf(before, alpha) < IndexOf(before, mike));
        Assert.True(IndexOf(before, mike) < IndexOf(before, zulu));

        Guid bravo = await Db.AddContainerAsync("Bravo", ReservedContainers.MainId);
        IReadOnlyList<ContainerChoice> after = await Db.Tree.GetContainerChoicesAsync();

        List<Guid> beforeIds = before.Select(choice => choice.Id).ToList();
        List<Guid> afterIds = after
            .Select(choice => choice.Id)
            .Where(beforeIds.Contains)
            .ToList();

        Assert.Equal(beforeIds, afterIds);
        Assert.True(IndexOf(after, alpha) < IndexOf(after, bravo));
        Assert.True(IndexOf(after, bravo) < IndexOf(after, mike));
    }

    private static int IndexOf(IReadOnlyList<ContainerChoice> choices, Guid id)
    {
        for (int index = 0; index < choices.Count; index++)
        {
            if (choices[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    [Fact]
    public async Task GetNode_ReturnsDetailsForItemsAndContainers_AndNullWhenMissing()
    {
        Guid item = await Db.AddItemAsync("Beans", quantity: 2);
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        NodeDetails itemDetails = await Db.GetNodeAsync(item);
        Assert.Equal(NodeKind.Item, itemDetails.Kind);
        Assert.Equal(2, itemDetails.Quantity);
        Assert.Equal(0, itemDetails.ChildCount);

        NodeDetails containerDetails = await Db.GetNodeAsync(box);
        Assert.Equal(NodeKind.Container, containerDetails.Kind);
        Assert.Equal(0, containerDetails.ChildCount);

        Assert.Null(await Db.Tree.GetNodeAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Search_ReturnsMatchesWithTheirAncestors_AndExcludesUnrelatedSiblings()
    {
        Guid box = await Db.AddContainerAsync("Inventory box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", ReservedContainers.MainId);

        InventorySearchResult result = await Db.Tree.SearchAsync("bean");
        HashSet<Guid> nodeIds = result.Nodes.Select(node => node.Id).ToHashSet();

        Assert.Contains(beans, nodeIds);
        Assert.Contains(box, nodeIds);
        Assert.Contains(ReservedContainers.MainId, nodeIds);
        Assert.Contains(ReservedContainers.RootId, nodeIds);
        Assert.DoesNotContain(rice, nodeIds);

        Assert.Contains(beans, result.MatchIds);
        Assert.DoesNotContain(box, result.MatchIds);
        Assert.DoesNotContain(ReservedContainers.MainId, result.MatchIds);

        NodeSummary beansSummary = Assert.Single(result.Nodes, node => node.Id == beans);
        Assert.Equal(box, beansSummary.ParentContainerId);

        NodeSummary rootSummary = Assert.Single(result.Nodes, node => node.Id == ReservedContainers.RootId);
        Assert.Null(rootSummary.ParentContainerId);

        InventorySearchResult byType = await Db.Tree.SearchAsync("Canned Food");
        Assert.Contains(beans, byType.MatchIds);

        InventorySearchResult none = await Db.Tree.SearchAsync("nothing here");
        Assert.Empty(none.Nodes);
        Assert.Empty(none.MatchIds);
    }

    [Fact]
    public async Task Search_IncludesNoteTextAndListEntryText()
    {
        Guid box = await Db.AddContainerAsync("Content box", ReservedContainers.MainId);
        Guid note = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Packing notes",
            BuiltInTypes.NoteItemTypeId,
            box,
            1,
            null,
            null,
            [],
            NoteText: "Remember the water filter"));
        Guid list = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Packing list",
            BuiltInTypes.ListItemTypeId,
            box,
            1,
            null,
            null,
            [],
            ListEntries: [new ItemListEntryInput(null, "Spare radio batteries", false)]));

        InventorySearchResult byNote = await Db.Tree.SearchAsync("water filter");
        Assert.Contains(note, byNote.MatchIds);
        Assert.Contains(box, byNote.Nodes.Select(node => node.Id));

        InventorySearchResult byEntry = await Db.Tree.SearchAsync("radio");
        Assert.Contains(list, byEntry.MatchIds);
        Assert.Contains(box, byEntry.Nodes.Select(node => node.Id));
    }

    [Fact]
    public async Task Search_ByACompleteGuid_FindsTheNodeAndKeepsItsAncestors()
    {
        Guid box = await Db.AddContainerAsync("Id box", ReservedContainers.MainId);
        Guid nested = await Db.AddContainerAsync("Id nested", box);
        Guid rice = await Db.AddItemAsync("Id rice", ReservedContainers.MainId);

        InventorySearchResult containerResult = await Db.Tree.SearchAsync(nested.ToString());

        Assert.Equal(nested, Assert.Single(containerResult.MatchIds));
        Assert.Equal(
            new[] { ReservedContainers.RootId, ReservedContainers.MainId, box, nested }
                .OrderBy(id => id.ToString("D"))
                .ToArray(),
            containerResult.Nodes.Select(node => node.Id).OrderBy(id => id.ToString("D")).ToArray());

        InventorySearchResult itemResult = await Db.Tree.SearchAsync(rice.ToString().ToUpperInvariant());

        Assert.Equal(rice, Assert.Single(itemResult.MatchIds));
        Assert.Contains(ReservedContainers.MainId, itemResult.Nodes.Select(node => node.Id));
        Assert.Contains(ReservedContainers.RootId, itemResult.Nodes.Select(node => node.Id));
    }

    [Fact]
    public async Task Search_ByAPrefixOfAtLeastEightHexDigits_FindsTheNode_IgnoringDashesAndCase()
    {
        Guid box = await Db.AddContainerAsync("Prefix box", ReservedContainers.MainId);
        string hex = box.ToString("N");
        string prefix = hex[..8].ToUpperInvariant();
        string prefixWithDashes = $"{hex[..8]}-{hex[8..12]}";

        InventorySearchResult plain = await Db.Tree.SearchAsync(prefix);
        InventorySearchResult dashed = await Db.Tree.SearchAsync(prefixWithDashes);

        Assert.Contains(box, plain.MatchIds);
        Assert.Contains(box, plain.Nodes.Select(node => node.Id));
        Assert.Contains(ReservedContainers.MainId, plain.Nodes.Select(node => node.Id));
        Assert.Contains(box, dashed.MatchIds);
    }

    [Fact]
    public async Task Search_ByAnUndashedPrefixOfTwelveHexDigits_FindsTheNode()
    {
        Guid box = await Db.AddContainerAsync("Undashed prefix box", ReservedContainers.MainId);

        // Twelve digits cross the first canonical dash, so a raw prefix compare
        // against the stored "xxxxxxxx-xxxx-…" text would never match.
        string prefix = box.ToString("N")[..12].ToUpperInvariant();

        InventorySearchResult result = await Db.Tree.SearchAsync(prefix);

        Assert.Contains(box, result.MatchIds);
    }

    [Fact]
    public async Task Search_ByAPrefixWithNoncanonicalDashes_FindsTheNode()
    {
        Guid box = await Db.AddContainerAsync("Odd dash prefix box", ReservedContainers.MainId);
        string hex = box.ToString("N");
        string prefix = $"{hex[..3]}-{hex[3..9]}-{hex[9..12]}";

        InventorySearchResult result = await Db.Tree.SearchAsync(prefix);

        Assert.Contains(box, result.MatchIds);
    }

    [Fact]
    public async Task Search_ByAnExactCaseNonAsciiName_FindsTheNode()
    {
        Guid box = await Db.AddContainerAsync("Äpfel", ReservedContainers.MainId);

        // The database folds only ASCII, so the search term must be folded the
        // same way; a Unicode-aware fold would turn "Äpfel" into "äpfel" and
        // stop matching the stored name.
        InventorySearchResult result = await Db.Tree.SearchAsync("Äpfel");

        Assert.Contains(box, result.MatchIds);
    }

    [Fact]
    public async Task Search_ByAnAsciiName_RemainsCaseInsensitive()
    {
        Guid beans = await Db.AddItemAsync("Beans", ReservedContainers.MainId);

        InventorySearchResult result = await Db.Tree.SearchAsync("BEANS");

        Assert.Contains(beans, result.MatchIds);
    }

    [Fact]
    public async Task Search_WithASevenCharacterHexPrefix_StaysATextSearch()
    {
        Guid box = await Db.AddContainerAsync("Short prefix box", ReservedContainers.MainId);
        string prefix = box.ToString("N")[..7];

        InventorySearchResult result = await Db.Tree.SearchAsync(prefix);

        Assert.Empty(result.Nodes);
        Assert.Empty(result.MatchIds);
    }

    [Fact]
    public async Task Search_ByAnUnknownGuid_ReturnsNothing()
    {
        await Db.AddContainerAsync("Some box", ReservedContainers.MainId);

        InventorySearchResult result = await Db.Tree.SearchAsync(Guid.NewGuid().ToString());

        Assert.Empty(result.Nodes);
        Assert.Empty(result.MatchIds);
    }

    [Fact]
    public async Task Search_WithOneCharacter_StillMatchesNames()
    {
        Guid beans = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await Db.AddItemAsync("Rice", ReservedContainers.MainId);

        InventorySearchResult result = await Db.Tree.SearchAsync("b");

        Assert.Contains(beans, result.MatchIds);
        Assert.DoesNotContain(result.MatchIds, id => id != beans);
    }

    [Fact]
    public async Task Search_WithATermOf256Characters_RunsTheSearch_And257MatchesNothing()
    {
        Guid box = await Db.AddContainerAsync("Limit box", ReservedContainers.MainId);

        // The stored text is longer than both terms, so the 257-character query
        // would match if the cap were absent; only the cap makes it empty.
        string text = new('q', 260);
        Guid note = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Long note",
            BuiltInTypes.NoteItemTypeId,
            box,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            NoteText: text));

        InventorySearchResult atLimit = await Db.Tree.SearchAsync(text[..256]);
        InventorySearchResult overLimit = await Db.Tree.SearchAsync(text[..257]);

        Assert.Contains(note, atLimit.MatchIds);
        Assert.Empty(overLimit.Nodes);
        Assert.Empty(overLimit.MatchIds);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("' OR 1=1 --")]
    [InlineData("\" OR 1=1 --")]
    public async Task Search_WithAWildcardOrSqlShapedTerm_MatchesNothingAndDoesNotThrow(string term)
    {
        await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        InventorySearchResult result = await Db.Tree.SearchAsync(term);

        Assert.Empty(result.Nodes);
        Assert.Empty(result.MatchIds);
    }

    [Fact]
    public async Task Queries_OfAMissingContainer_AreRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Tree.GetChildrenAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Tree.GetAncestorsAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Tree.GetPathAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Tree.GetSubtreeSummaryAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ContainerTotals_SumOrdinaryItemsAcrossSubContainers_AndExcludeContentItems()
    {
        Guid garage = await Db.AddContainerAsync("Garage", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", garage);
        Guid bin = await Db.AddContainerAsync("Bin", shelf);
        Guid emptyBox = await Db.AddContainerAsync("Empty Box", ReservedContainers.MainId);
        Guid notesOnlyBox = await Db.AddContainerAsync("Notes Only", ReservedContainers.MainId);

        await Db.AddItemAsync("Beans", garage, TestInventory.CannedFoodTypeId, quantity: 2.5);
        await Db.AddItemAsync(
            "Lantern",
            shelf,
            TestInventory.LightingTypeId,
            quantity: 1.5,
            fieldValues: [TestInventory.Text(TestInventory.LightingModelFieldId, "L-1")]);
        await Db.AddItemAsync("Batteries", bin, TestInventory.CannedFoodTypeId, quantity: 4);
        await Db.AddItemAsync("Zero-count spare", bin, TestInventory.CannedFoodTypeId, quantity: 0);

        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Shelf note",
            BuiltInTypes.NoteItemTypeId,
            shelf,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            NoteText: "Keep dry"));
        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Box checklist",
            BuiltInTypes.ListItemTypeId,
            notesOnlyBox,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            ListEntries: [new ItemListEntryInput(null, "Check seal", false)]));
        await using MemoryStream attachmentStream = new([1, 2, 3, 4]);
        await Db.Attachments.AddAsync(
            notesOnlyBox,
            "manual.pdf",
            "application/pdf",
            attachmentStream,
            itemName: "Manual");

        NodeDetails garageDetails = (await Db.Tree.GetNodeAsync(garage))!;
        Assert.Equal(2, garageDetails.ChildCount);
        Assert.Equal(4, garageDetails.TotalItemCount);
        Assert.Equal(8.0, garageDetails.TotalItemQuantity, 6);

        NodeDetails shelfDetails = (await Db.Tree.GetNodeAsync(shelf))!;
        Assert.Equal(3, shelfDetails.ChildCount);
        Assert.Equal(3, shelfDetails.TotalItemCount);
        Assert.Equal(5.5, shelfDetails.TotalItemQuantity, 6);

        NodeDetails emptyDetails = (await Db.Tree.GetNodeAsync(emptyBox))!;
        Assert.Equal(0, emptyDetails.ChildCount);
        Assert.Equal(0, emptyDetails.TotalItemCount);
        Assert.Equal(0.0, emptyDetails.TotalItemQuantity, 6);

        NodeDetails notesOnlyDetails = (await Db.Tree.GetNodeAsync(notesOnlyBox))!;
        Assert.Equal(2, notesOnlyDetails.ChildCount);
        Assert.Equal(0, notesOnlyDetails.TotalItemCount);
        Assert.Equal(0.0, notesOnlyDetails.TotalItemQuantity, 6);

        IReadOnlyList<NodeSummary> mainChildren = await Db.Tree.GetChildrenAsync(ReservedContainers.MainId);
        NodeSummary garageSummary = Assert.Single(mainChildren, node => node.Id == garage);
        NodeSummary emptySummary = Assert.Single(mainChildren, node => node.Id == emptyBox);
        NodeSummary notesOnlySummary = Assert.Single(mainChildren, node => node.Id == notesOnlyBox);
        Assert.Equal(4, garageSummary.TotalItemCount);
        Assert.Equal(8.0, garageSummary.TotalItemQuantity, 6);
        Assert.Equal(0, emptySummary.TotalItemCount);
        Assert.Equal(0.0, emptySummary.TotalItemQuantity, 6);
        Assert.Equal(0, notesOnlySummary.TotalItemCount);
        Assert.Equal(0.0, notesOnlySummary.TotalItemQuantity, 6);

        ContainerChildrenView mainView = await Db.Tree.GetContainerChildrenViewAsync(ReservedContainers.MainId);
        Assert.Equal(4, mainView.TotalItemCount);
        Assert.Equal(8.0, mainView.TotalItemQuantity, 6);
        NodeSummary mainViewGarage = Assert.Single(mainView.Containers, node => node.Id == garage);
        Assert.Equal(4, mainViewGarage.TotalItemCount);
        Assert.Equal(8.0, mainViewGarage.TotalItemQuantity, 6);

        ContainerChildrenView binView = await Db.Tree.GetContainerChildrenViewAsync(bin);
        Assert.Equal(2, binView.TotalItemCount);
        Assert.Equal(4.0, binView.TotalItemQuantity, 6);
    }
}
