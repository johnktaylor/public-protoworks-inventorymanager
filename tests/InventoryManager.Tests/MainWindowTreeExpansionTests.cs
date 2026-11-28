using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The single-node Expand and Collapse commands behind the container context
/// menu. They act on the selected node exactly like the chevron: only that
/// node's expansion changes, lazy loading still runs, and their availability
/// follows the selected node rather than a stale selection.
/// </summary>
public sealed class MainWindowTreeExpansionTests : ViewModelTest
{
    [Fact]
    public async Task ExpandSelectedCommand_ExpandsOnlyTheSelectedContainer()
    {
        (Guid top, Guid middle) = await AddNestedTreeAsync();
        await App.InitializeAsync();
        await LoadWholeNestedTreeAsync(top, middle);

        InventoryNodeViewModel topNode = App.FindNode(top)!;
        InventoryNodeViewModel middleNode = App.FindNode(middle)!;

        // Collapse both levels the way the chevron would, so a descendant that
        // wrongly got expanded would be visible as a changed state.
        middleNode.IsExpanded = false;
        topNode.IsExpanded = false;
        await App.SelectAsync(top, "Top");

        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.True(App.ViewModel.ExpandSelectedCommand.CanExecute(null));

        App.ViewModel.ExpandSelectedCommand.Execute(null);

        Assert.True(topNode.IsExpanded);
        Assert.False(middleNode.IsExpanded);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task CollapseSelectedCommand_CollapsesOnlyTheSelectedContainer()
    {
        (Guid top, Guid middle) = await AddNestedTreeAsync();
        await App.InitializeAsync();
        await LoadWholeNestedTreeAsync(top, middle);
        await App.SelectAsync(top, "Top");

        InventoryNodeViewModel topNode = App.FindNode(top)!;
        InventoryNodeViewModel middleNode = App.FindNode(middle)!;
        Assert.True(topNode.IsExpanded);
        Assert.True(middleNode.IsExpanded);
        Assert.True(App.ViewModel.CollapseSelectedCommand.CanExecute(null));

        App.ViewModel.CollapseSelectedCommand.Execute(null);

        Assert.False(topNode.IsExpanded);
        Assert.True(middleNode.IsExpanded);
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task ExpandAndCollapseSelected_AreUnavailableForAnItemLeaf()
    {
        Guid item = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(item, "Beans");

        InventoryNodeViewModel itemNode = App.FindNode(item)!;
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.False(App.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseSelectedCommand.CanExecute(null));

        // Even a direct invocation must leave a leaf alone.
        App.ViewModel.ExpandSelectedCommand.Execute(null);
        Assert.False(itemNode.IsExpanded);
    }

    [Fact]
    public async Task ExpandAndCollapseSelected_AreUnavailableForAnEmptyContainer()
    {
        Guid empty = await Db.AddContainerAsync("Empty", ReservedContainers.MainId);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(empty, "Empty");

        Assert.Equal(0, App.FindNode(empty)!.ChildCount);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.False(App.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseSelectedCommand.CanExecute(null));

        App.ViewModel.ExpandSelectedCommand.Execute(null);
        Assert.False(App.FindNode(empty)!.IsExpanded);
    }

    [Fact]
    public async Task ExpandAndCollapseSelected_AreUnavailableForAPlaceholderNode()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);

        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        InventoryNodeViewModel placeholder = Assert.Single(
            boxNode.Children,
            child => child.IsPlaceholder);
        Assert.True(placeholder.IsPlaceholder);

        App.ViewModel.SelectedNode = placeholder;

        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.False(App.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExpandAndCollapseSelected_AreUnavailableWithoutADatabase()
    {
        TestDatabase database = await TestDatabase.CreateAsync();
        Guid box = await database.AddContainerAsync("Box", ReservedContainers.MainId);
        await database.AddItemAsync("Child", box);

        await using TestApp app = TestApp.Create(database);
        NodeSummary summary = Assert.Single(
            await database.Tree.GetChildrenAsync(ReservedContainers.MainId),
            child => child.Id == box);
        InventoryNodeViewModel node = new(database.Tree, summary, _ => { });

        app.ViewModel.SelectedNode = node;

        Assert.False(app.ViewModel.HasDatabase);
        Assert.True(node.IsContainer);
        Assert.Equal(1, node.ChildCount);
        Assert.False(app.ViewModel.CanExpandSelectedNode);
        Assert.False(app.ViewModel.CanCollapseSelectedNode);
        Assert.False(app.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(app.ViewModel.CollapseSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExpandAndCollapseSelected_AreAvailableForSystemContainersWithChildren()
    {
        await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        await App.SelectAsync(ReservedContainers.RootId, ReservedContainers.RootName);
        InventoryNodeViewModel root = App.FindNode(ReservedContainers.RootId)!;
        Assert.True(root.IsExpanded);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.CanCollapseSelectedNode);

        root.IsExpanded = false;
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);

        await App.SelectAsync(ReservedContainers.MainId, ReservedContainers.MainName);
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);

        await App.SelectAsync(
            ReservedContainers.UnallocatedId,
            ReservedContainers.UnallocatedName);
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task ExpansionAvailability_FollowsTheSelectedNodesOwnExpansionState()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(box, "Box");

        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);

        // This is the same state change the chevron makes.
        boxNode.IsExpanded = true;
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.CanCollapseSelectedNode);

        await TestApp.WaitForPropertyAsync(
            boxNode,
            nameof(InventoryNodeViewModel.HasLoadedChildren),
            () => boxNode.HasLoadedChildren);

        boxNode.IsExpanded = false;
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task ExpansionAvailability_FollowsAChildCountChangeAfterARefresh()
    {
        Guid empty = await Db.AddContainerAsync("Empty", ReservedContainers.MainId);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(empty, "Empty");

        InventoryNodeViewModel node = App.FindNode(empty)!;
        Assert.Equal(0, node.ChildCount);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);

        await Db.AddItemAsync("Late item", empty);
        await node.RefreshAsync();

        Assert.Equal(1, node.ChildCount);
        Assert.True(node.HasPlaceholder);
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task ExpansionAvailability_KeepsTrackingTheCurrentSelectionWhenAnOldNodeChanges()
    {
        Guid first = await Db.AddContainerAsync("First", ReservedContainers.MainId);
        await Db.AddItemAsync("First child", first);
        Guid second = await Db.AddContainerAsync("Second", ReservedContainers.MainId);
        await Db.AddItemAsync("Second child", second);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);

        InventoryNodeViewModel firstNode = App.FindNode(first)!;
        await App.SelectAsync(first, "First");
        Assert.True(App.ViewModel.CanExpandSelectedNode);

        await App.SelectAsync(second, "Second");
        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);

        InventoryNodeViewModel secondNode = App.FindNode(second)!;
        secondNode.IsExpanded = true;
        await TestApp.WaitForPropertyAsync(
            secondNode,
            nameof(InventoryNodeViewModel.HasLoadedChildren),
            () => secondNode.HasLoadedChildren);

        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.CanCollapseSelectedNode);

        // The menu always reflects the current selection: mutating the previous
        // node changes nothing. This is behaviour, not a proof that the old
        // subscription was dropped (a leaked handler would still read the
        // current SelectedNode).
        firstNode.IsExpanded = true;
        firstNode.ChildCount = 0;

        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task Dispose_ThenChangingTheSelectedNode_DoesNotThrow()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(box, "Box");

        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        App.ViewModel.Dispose();

        // This only proves the detached node cannot make the disposed view model
        // throw; the guard test below covers a late selection assignment.
        Exception? exception = Record.Exception(() =>
        {
            boxNode.IsExpanded = true;
            boxNode.ChildCount = 0;
        });

        Assert.Null(exception);
    }

    [Fact]
    public async Task SelectedNode_AssignedAfterDispose_DoesNotUpdateTheExpansionFlags()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        Guid item = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);

        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        await TestApp.ExpandAsync(boxNode);
        boxNode.IsExpanded = false;
        await App.SelectAsync(item, "Beans");

        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);

        App.ViewModel.Dispose();
        App.ViewModel.SelectedNode = boxNode;

        // The property still holds the late value, but the disposed view model
        // neither subscribes nor recomputes the menu flags for it.
        Assert.Same(boxNode, App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.False(App.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseSelectedCommand.CanExecute(null));

        boxNode.IsExpanded = true;

        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task SwitchingDatabases_ClearsTheExpansionFlagsAndDisablesTheCommands()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(box, "Box");

        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.ExpandSelectedCommand.CanExecute(null));

        App.Files.SaveDatabasePath = Path.Combine(Db.Directory, "switched.db");
        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasDatabase);
        Assert.Null(App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.False(App.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task FailedDatabaseOpen_ClearsTheExpansionFlagsAndKeepsThePreviousDatabase()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await App.SelectAsync(box, "Box");

        Assert.True(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.ExpandSelectedCommand.CanExecute(null));

        App.Files.OpenDatabasePath = Path.Combine(Db.Directory, "missing.db");
        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        // RestorePreviousAsync clears the selection before reopening the
        // previous database, so the menu state cannot survive the failure.
        Assert.True(App.ViewModel.HasError);
        Assert.True(App.ViewModel.HasDatabase);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.Null(App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.False(App.ViewModel.CanCollapseSelectedNode);
        Assert.False(App.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExpandSelectedCommand_LoadsLazyChildrenAndRemovesThePlaceholder()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        await App.InitializeAsync();

        InventoryNodeViewModel home = App.FindNode(ReservedContainers.MainId)!;
        await App.SelectAsync(ReservedContainers.MainId, ReservedContainers.MainName);

        Assert.False(home.HasLoadedChildren);
        Assert.True(home.HasPlaceholder);
        Assert.True(App.ViewModel.CanExpandSelectedNode);

        App.ViewModel.ExpandSelectedCommand.Execute(null);

        Assert.True(home.IsExpanded);
        await TestApp.WaitForPropertyAsync(
            home,
            nameof(InventoryNodeViewModel.HasLoadedChildren),
            () => home.HasLoadedChildren);

        Assert.False(home.HasPlaceholder);
        Assert.Contains(home.Children, child => child.Id == box);
        Assert.NotNull(App.FindNode(box));
        Assert.False(App.ViewModel.CanExpandSelectedNode);
        Assert.True(App.ViewModel.CanCollapseSelectedNode);
    }

    [Fact]
    public async Task ExpandAllCommand_OnAVeryDeepChain_ExpandsEveryContainer()
    {
        await App.InitializeAsync();

        // A chain this deep would overflow the call stack if the traversal were
        // recursive. Children are preloaded, so expansion is synchronous and the
        // old implementation would recurse on one stack.
        InventoryNodeViewModel top = BuildDeepInMemoryChain(Db.Tree, depth: 20_000);
        App.ViewModel.SelectedNode = top;

        await App.ViewModel.ExpandAllCommand.ExecuteAsync(null);

        Assert.All(Flatten(top), node => Assert.True(node.IsExpanded));
    }

    [Fact]
    public async Task CollapseAllCommand_OnAVeryDeepChain_CollapsesEveryContainer()
    {
        await App.InitializeAsync();

        InventoryNodeViewModel top = BuildDeepInMemoryChain(Db.Tree, depth: 20_000);
        App.ViewModel.SelectedNode = top;
        await App.ViewModel.ExpandAllCommand.ExecuteAsync(null);
        Assert.All(Flatten(top), node => Assert.True(node.IsExpanded));

        App.ViewModel.CollapseAllCommand.Execute(null);

        Assert.All(Flatten(top), node => Assert.False(node.IsExpanded));
    }

    /// <summary>
    /// A fully loaded in-memory container chain, so expansion exercises only the
    /// traversal and never the database.
    /// </summary>
    private static InventoryNodeViewModel BuildDeepInMemoryChain(ITreeQueryService tree, int depth)
    {
        InventoryNodeViewModel? child = null;

        for (int index = depth - 1; index >= 0; index--)
        {
            NodeSummary summary = new(
                Guid.NewGuid(),
                NodeKind.Container,
                $"Level {index}",
                TestInventory.BoxContainerTypeId,
                "Box",
                child is null ? 0 : 1,
                IsSystem: false);

            InventoryNodeViewModel node = new(tree, summary, _ => { });
            node.HasLoadedChildren = true;

            if (child is not null)
            {
                node.Children.Add(child);
            }

            child = node;
        }

        return child!;
    }

    private static List<InventoryNodeViewModel> Flatten(InventoryNodeViewModel root)
    {
        List<InventoryNodeViewModel> nodes = [];
        Stack<InventoryNodeViewModel> pending = new();
        pending.Push(root);

        while (pending.Count > 0)
        {
            InventoryNodeViewModel node = pending.Pop();
            nodes.Add(node);

            foreach (InventoryNodeViewModel child in node.Children)
            {
                pending.Push(child);
            }
        }

        return nodes;
    }

    private async Task<(Guid Top, Guid Middle)> AddNestedTreeAsync()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid middle = await Db.AddContainerAsync("Middle", top);
        await Db.AddItemAsync("Beans", middle);

        return (top, middle);
    }

    private async Task LoadWholeNestedTreeAsync(Guid top, Guid middle)
    {
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        await TestApp.ExpandAsync(App.FindNode(top)!);
        await TestApp.ExpandAsync(App.FindNode(middle)!);
    }
}
