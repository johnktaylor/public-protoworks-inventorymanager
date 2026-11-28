using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Background refresh when another process changes the open database. The file
/// watcher is faked so these tests never depend on FileSystemWatcher timing; the
/// database and services are real.
/// </summary>
public sealed class MainWindowRefreshTests : ViewModelTest
{
    [Fact]
    public async Task InitializeAsync_StartsWatchingTheActiveDatabase()
    {
        await App.InitializeAsync();

        Assert.Equal([Db.DatabasePath], App.Changes.StartedPaths);
    }

    [Fact]
    public async Task ExternalChange_RefreshesLoadedBranchesInPlace_AndKeepsSelectionAndExpansion()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        await TestApp.ExpandAsync(boxNode);
        await App.SelectAsync(box, "Box");

        Guid rice = await Db.AddItemAsync("Rice", box);
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            box,
            "Renamed box",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();

        Assert.Same(main, App.FindNode(ReservedContainers.MainId));
        Assert.Same(boxNode, App.FindNode(box));
        Assert.True(main.IsExpanded);
        Assert.True(boxNode.IsExpanded);
        Assert.Equal("Renamed box", boxNode.Name);
        Assert.Contains(boxNode.Children, child => child.Id == beans);
        Assert.Contains(boxNode.Children, child => child.Id == rice);
        Assert.Same(boxNode, App.ViewModel.SelectedNode);
        Assert.Equal("Renamed box", App.ViewModel.SelectedName);
        Assert.Equal("Refreshed from disk.", App.ViewModel.StatusMessage);
        Assert.False(App.ViewModel.IsBusy);
    }

    [Fact]
    public async Task ExternalMove_RecreatesTheMovedBranchWithItsExpansionAndSelection()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", source);
        Guid item = await Db.AddItemAsync("Beans", child);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel childNode = App.FindNode(child)!;
        await TestApp.ExpandAsync(childNode);
        await TestApp.ExpandAsync(App.FindNode(target)!);
        await App.SelectAsync(child, "Child");

        await Db.Inventory.MoveContainerAsync(source, target);

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();
        await App.WaitForSelectionAsync("Child");

        InventoryNodeViewModel movedSource = App.FindNode(source)!;
        InventoryNodeViewModel movedChild = App.FindNode(child)!;

        Assert.NotSame(sourceNode, movedSource);
        Assert.Equal(target, movedSource.ParentContainerId);
        Assert.True(movedSource.IsExpanded);
        Assert.True(movedSource.HasLoadedChildren);
        Assert.NotSame(childNode, movedChild);
        Assert.True(movedChild.IsExpanded);
        Assert.Contains(movedChild.Children, node => node.Id == item);
        Assert.Same(movedChild, App.ViewModel.SelectedNode);
        Assert.Equal("Child", App.ViewModel.SelectedName);
    }

    [Fact]
    public async Task ExternalChange_WhenTheSelectedNodeWasDeleted_ClearsSelection()
    {
        Guid item = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(item, "Beans");

        await Db.Inventory.DeleteItemAsync(item);

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();

        Assert.Null(App.FindNode(item));
        Assert.Null(App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.HasSelection);
        Assert.Null(App.ViewModel.SelectedName);
    }

    [Fact]
    public async Task ExternalChange_WhileFiltered_ReappliesTheSearchAndKeepsSelection()
    {
        Guid box = await Db.AddContainerAsync("Inventory box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        await TestApp.ExpandAsync(boxNode);

        App.ViewModel.SearchText = "Beans";
        await App.ViewModel.SearchCommand.ExecuteAsync(null);
        Assert.True(App.ViewModel.IsFiltered);

        await App.SelectAsync(beans, "Beans");

        await Db.AddItemAsync("Rice", box);

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();
        await App.WaitForSelectionAsync("Beans");

        Assert.True(App.ViewModel.IsFiltered);
        Assert.Equal("Beans", App.ViewModel.SearchText);
        Assert.Equal(ReservedContainers.RootId, App.ViewModel.RootNode!.Id);
        Assert.Equal(beans, App.ViewModel.SelectedNode!.Id);
        Assert.NotNull(App.FindNode(beans));
        Assert.DoesNotContain(
            App.ViewModel.RootNode.Children.SelectMany(Flatten),
            node => node.Name == "Rice");
    }

    private static IEnumerable<InventoryNodeViewModel> Flatten(InventoryNodeViewModel node)
    {
        yield return node;

        foreach (InventoryNodeViewModel child in node.Children)
        {
            foreach (InventoryNodeViewModel descendant in Flatten(child))
            {
                yield return descendant;
            }
        }
    }

    [Fact]
    public async Task ExternalChange_WhileFiltered_ThenClearSearch_ShowsTheFullTreeAgain()
    {
        Guid box = await Db.AddContainerAsync("Inventory box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        await TestApp.ExpandAsync(App.FindNode(box)!);

        App.ViewModel.SearchText = "Beans";
        await App.ViewModel.SearchCommand.ExecuteAsync(null);
        Assert.True(App.ViewModel.IsFiltered);
        await App.SelectAsync(beans, "Beans");

        Guid rice = await Db.AddItemAsync("Rice", box);

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();
        Assert.True(App.ViewModel.IsFiltered);

        App.ViewModel.ClearSearchCommand.Execute(null);

        Assert.False(App.ViewModel.IsFiltered);
        Assert.Null(App.ViewModel.FilterStatusText);
        Assert.Equal(ReservedContainers.RootId, App.ViewModel.RootNode!.Id);
        Assert.NotNull(App.FindNode(box));
        Assert.NotNull(App.FindNode(beans));
        Assert.NotNull(App.FindNode(rice));

        // The selection survives because the node is still in the restored tree.
        await App.WaitForSelectionAsync("Beans");
        Assert.Equal(beans, App.ViewModel.SelectedNode!.Id);
    }

    [Fact]
    public async Task ExternalChange_WhileFiltered_ThenRefresh_ShowsTheFullTreeAgain()
    {
        Guid box = await Db.AddContainerAsync("Inventory box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        await TestApp.ExpandAsync(App.FindNode(box)!);

        App.ViewModel.SearchText = "Beans";
        await App.ViewModel.SearchCommand.ExecuteAsync(null);
        Assert.True(App.ViewModel.IsFiltered);

        Guid rice = await Db.AddItemAsync("Rice", box);

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();

        await App.ViewModel.RefreshTreeCommand.ExecuteAsync(null);

        Assert.False(App.ViewModel.IsFiltered);
        Assert.Equal(ReservedContainers.RootId, App.ViewModel.RootNode!.Id);
        Assert.NotNull(App.FindNode(box));
        Assert.NotNull(App.FindNode(rice));
    }

    [Fact]
    public async Task ExternalRefresh_AfterAFailure_ClearsTheErrorBanner()
    {
        await App.InitializeAsync();

        // Stand in for a failure banner left by an earlier load or refresh.
        App.ViewModel.ErrorMessage = "The selected node could not be loaded. Refresh and try again.";
        Assert.True(App.ViewModel.HasError);

        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();

        Assert.Null(App.ViewModel.ErrorMessage);
        Assert.False(App.ViewModel.HasError);
    }

    [Fact]
    public async Task ManageTypes_WhenTheEditorSavesAType_RefreshesTheLabels()
    {
        await App.InitializeAsync();

        App.Dialogs.OnShowTypeEditor = async editor =>
        {
            editor.Name = "Renamed canned food";
            await editor.SaveCommand.ExecuteAsync(null);
        };

        await App.ViewModel.ManageTypesCommand.ExecuteAsync(null);

        Assert.True(App.Dialogs.TypeEditors[0].HasSavedChanges);
        Assert.Equal("Types updated.", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ManageTypes_WhenTheEditorSavesNothing_KeepsTheChangeNotice()
    {
        await App.InitializeAsync();
        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();
        Assert.True(App.ViewModel.HasExternalChangeNotice);

        // Opening and closing the editor without saving must not dismiss the
        // notice the user has not read yet.
        App.Dialogs.OnShowTypeEditor = _ => Task.CompletedTask;
        await App.ViewModel.ManageTypesCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasExternalChangeNotice);
    }

    [Fact]
    public async Task InitializeAsync_WhenTheWatcherCannotStart_StillOpensTheDatabaseAndShowsANotice()
    {
        FakeDatabaseChangeMonitor monitor = new()
        {
            StartFailure = new IOException("The watcher could not start."),
        };

        await using TestApp app = await TestApp.CreateAsync(Clock, changes: monitor);
        await app.InitializeAsync();

        Assert.True(app.ViewModel.HasDatabase);
        Assert.NotNull(app.ViewModel.RootNode);
        Assert.True(app.ViewModel.HasExternalChangeNotice);
        Assert.Contains("Refresh", app.ViewModel.ExternalChangeNotice);
    }

    [Fact]
    public async Task ManageTypes_WhenTheEditorSavesNothing_DoesNotMarkALocalWrite()
    {
        await App.InitializeAsync();

        App.Dialogs.OnShowTypeEditor = _ => Task.CompletedTask;

        await App.ViewModel.ManageTypesCommand.ExecuteAsync(null);

        Assert.Equal(0, App.Changes.BeginWriteCount);
        Assert.Equal(0, App.Changes.LocalWriteCount);
    }

    [Fact]
    public async Task ExternalChange_DuringACommand_IsRefreshedAfterTheCommandFinishes()
    {
        await App.InitializeAsync();

        App.Dialogs.OnShowItemEditor = async editor =>
        {
            editor.Name = "Beans";
            await editor.SaveCommand.ExecuteAsync(null);

            // The watcher reports a change while the add command is still busy.
            App.Changes.RaiseChanged();
            return editor.Result is not null;
        };

        await App.ViewModel.AddItemCommand.ExecuteAsync(null);
        await WaitForExternalRefreshAsync();

        Assert.Equal(1, App.Changes.BeginWriteCount);
        Assert.Equal(1, App.Changes.LocalWriteCount);
        Assert.True(App.ViewModel.HasExternalChangeNotice);
        Assert.Equal(1, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task OpeningAnotherDatabase_StopsObservingTheOldOneAndStartsTheNewOne()
    {
        await App.InitializeAsync();
        int stopsBefore = App.Changes.StopCount;

        await using TestDatabase second = await TestDatabase.CreateAsync(Clock);
        App.Files.OpenDatabasePath = second.DatabasePath;
        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.Changes.StopCount > stopsBefore);
        Assert.Equal(second.DatabasePath, App.Changes.LastStartedPath);
        Assert.Equal([Db.DatabasePath, second.DatabasePath], App.Changes.StartedPaths);
    }

    [Fact]
    public async Task Dispose_StopsObservationOnlyOnce()
    {
        await App.InitializeAsync();
        int stopsBefore = App.Changes.StopCount;

        App.ViewModel.Dispose();
        App.ViewModel.Dispose();

        Assert.Equal(stopsBefore + 1, App.Changes.StopCount);
    }

    [Fact]
    public async Task DismissExternalChangeNotice_HidesTheBanner()
    {
        await App.InitializeAsync();
        App.Changes.RaiseChanged();
        await WaitForExternalRefreshAsync();

        Assert.True(App.ViewModel.HasExternalChangeNotice);

        App.ViewModel.DismissExternalChangeNoticeCommand.Execute(null);

        Assert.False(App.ViewModel.HasExternalChangeNotice);
        Assert.Null(App.ViewModel.ExternalChangeNotice);
    }

    private Task WaitForExternalRefreshAsync() =>
        TestApp.WaitForPropertyAsync(
            App.ViewModel,
            nameof(App.ViewModel.IsBusy),
            () => !App.ViewModel.IsBusy && App.ViewModel.StatusMessage == "Refreshed from disk.");
}
