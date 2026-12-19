using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using InventoryManager.Converters;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Headless regressions for the realized tree: lazy expanders and selection
/// stability, reparented-item selection, and drag/drop payload validation,
/// highlighting, and moves.
/// </summary>
[Collection("Headless UI tests")]
public sealed class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task SelectingANode_ShowsItsIdInTheDetailsPane()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();
        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        harness.Tree.SelectedItem = main;
        await harness.PumpAsync();
        await app.WaitForSelectionAsync("Storage");
        await harness.PumpAsync();

        SelectableTextBlock idText = harness.Window.GetVisualDescendants()
            .OfType<SelectableTextBlock>()
            .Single(control => AutomationProperties.GetName(control) == "Selected node ID");

        Assert.Equal(ReservedContainers.MainId.ToString("D"), idText.Text);
        Assert.True(idText.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task RealizedTreeNodesAndToolbarButtonsUseVectorIcons()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid containerId = await app.Database.AddContainerAsync("Icon box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Icon beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        InventoryNodeViewModel container = app.FindNode(containerId)!;
        PathIcon nodeIcon = harness.FindItem(container).GetVisualDescendants()
            .OfType<PathIcon>()
            .First();

        Assert.NotNull(nodeIcon.Data);
        Assert.NotNull(nodeIcon.Foreground);

        IReadOnlyList<Button> iconButtons = harness.Window.GetVisualDescendants()
            .OfType<Button>()
            .Where(button => button.GetVisualDescendants().OfType<PathIcon>().Any())
            .ToList();

        string[] expectedNames =
        [
            "Add container",
            "Add item",
            "Edit selected node",
            "Duplicate selected node",
            "Delete selected node",
            "Manage item and container types",
            "Search inventory",
            "Create a new database",
            "Open a database",
            "Export inventory as JSON Lines",
            "Import JSON Lines",
            "Import another database",
        ];

        foreach (string expectedName in expectedNames)
        {
            Assert.Contains(
                iconButtons,
                button => AutomationProperties.GetName(button) == expectedName);
        }

        Assert.All(
            iconButtons.SelectMany(button => button.GetVisualDescendants().OfType<PathIcon>()),
            icon => Assert.NotNull(icon.Foreground));
    }

    [AvaloniaFact]
    public void ThemeService_MapsPreferencesToThemeVariants()
    {
        ThemeService service = new();

        try
        {
            service.Apply(ThemePreference.System);
            Assert.Equal(ThemeVariant.Default, Application.Current!.RequestedThemeVariant);
            service.Apply(ThemePreference.Light);
            Assert.Equal(ThemeVariant.Light, Application.Current.RequestedThemeVariant);
            service.Apply(ThemePreference.Dark);
            Assert.Equal(ThemeVariant.Dark, Application.Current.RequestedThemeVariant);
        }
        finally
        {
            service.Apply(ThemePreference.System);
        }
    }

    [AvaloniaFact]
    public async Task ThemeCombo_UpdatesTheApplicationTheme()
    {
        await using TestApp app = await TestApp.CreateAsync(themeService: new ThemeService());
        await app.InitializeAsync();
        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        ComboBox themeCombo = harness.Window.GetVisualDescendants()
            .OfType<ComboBox>()
            .Single(combo => AutomationProperties.GetName(combo) == "Theme");
        Assert.Same(ThemeCatalog.System, themeCombo.SelectedItem);

        try
        {
            themeCombo.SelectedItem = ThemeCatalog.For(ThemePreference.Light);
            await harness.PumpAsync();
            Assert.Equal(ThemeVariant.Light, Application.Current!.RequestedThemeVariant);

            themeCombo.SelectedItem = ThemeCatalog.For(ThemePreference.Dark);
            await harness.PumpAsync();
            Assert.Equal(ThemeVariant.Dark, Application.Current.RequestedThemeVariant);

            themeCombo.SelectedItem = ThemeCatalog.System;
            await harness.PumpAsync();
            Assert.Equal(ThemeVariant.Default, Application.Current.RequestedThemeVariant);
        }
        finally
        {
            themeCombo.SelectedItem = ThemeCatalog.System;
            await harness.PumpAsync();
        }
    }

    [AvaloniaFact]
    public void EveryCatalogueIconResolvesToGeometry()
    {
        IconKeyConverter converter = new();
        IEnumerable<string> keys = IconCatalog.All
            .Select(choice => choice.GlyphKey)
            .Concat(TypeIconKeys.All)
            .Concat(ThemeCatalog.All.Select(choice => choice.IconKey))
            .Distinct(StringComparer.Ordinal);

        foreach (string key in keys)
        {
            object? geometry = converter.Convert(
                key,
                typeof(object),
                parameter: null,
                CultureInfo.InvariantCulture);

            Assert.IsType<Geometry>(geometry, exactMatch: false);
        }
    }

    [AvaloniaFact]
    public async Task MainContainerUsesItsTypeIconAfterRetyping()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        Assert.Equal("room", main.IconKey);

        await app.Database.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            ReservedContainers.MainId,
            "Storage",
            TestInventory.ContainerTypeId("Family"),
            ReservedContainers.RootId,
            FieldValues: [],
            ConfirmTypeChange: true));

        await main.RefreshAsync();
        await harness.PumpAsync();

        Assert.Equal("people", main.IconKey);
        PathIcon icon = harness.FindItem(main).GetVisualDescendants()
            .OfType<PathIcon>()
            .First();
        Assert.NotNull(icon.Data);
    }

    [AvaloniaFact]
    public async Task TypeEditor_ShowsTheIconPickerWithTheSelectedIcon()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        TypeEditorViewModel editor = new(
            database.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor());
        await editor.InitializeAsync();

        TypeEditorWindow window = new() { DataContext = editor };
        window.Show();
        window.UpdateLayout();

        try
        {
            ComboBox picker = window.GetVisualDescendants()
                .OfType<ComboBox>()
                .Single(box => AutomationProperties.GetName(box) == "Type icon");

            Assert.Equal(IconCatalog.All.Count, editor.IconChoices.Count);
            Assert.NotNull(editor.SelectedIcon);
            Assert.Same(editor.SelectedIcon, picker.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TreeNodeReflectsAStoredIconAfterATypeEditorSave()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid typeId = await app.Database.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Icon room",
            [],
            IconKey: "box"));
        Guid containerId = await app.Database.AddContainerAsync(
            "Icon room",
            ReservedContainers.MainId,
            typeId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        InventoryNodeViewModel node = app.FindNode(containerId)!;
        Assert.Equal("box", node.IconKey);

        app.Dialogs.OnShowTypeEditor = async editor =>
        {
            editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);
            editor.SelectedIcon = IconCatalog.For("tent");
            await editor.SaveCommand.ExecuteAsync(null);
        };

        await app.ViewModel.ManageTypesCommand.ExecuteAsync(null);
        await harness.PumpAsync();

        InventoryNodeViewModel refreshed = app.FindNode(containerId)!;
        Assert.Equal("tent", refreshed.IconKey);

        PathIcon icon = harness.FindItem(refreshed).GetVisualDescendants()
            .OfType<PathIcon>()
            .First();
        Assert.NotNull(icon.Data);
    }

    [AvaloniaFact]
    public async Task LazyContainer_ShowsExpandChevronBeforeChildrenLoad_ThenRealizesThemOnExpand()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid shelf = await app.Database.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid beans = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel home = app.FindNode(ReservedContainers.MainId)!;
        TreeViewItem homeItem = harness.FindItem(home);

        Assert.False(home.HasLoadedChildren);
        Assert.True(home.HasPlaceholder);
        Assert.True(homeItem.ItemCount > 0);
        Assert.True(HeadlessMainWindow.FindExpandChevron(homeItem).IsVisible);

        await harness.ExpandAsync(home);

        Assert.True(home.HasLoadedChildren);
        Assert.False(home.HasPlaceholder);
        Assert.Equal(2, home.ChildCount);
        Assert.Contains(home.Children, child => child.Id == shelf);
        Assert.Contains(home.Children, child => child.Id == beans);

        InventoryNodeViewModel shelfNode = app.FindNode(shelf)!;
        InventoryNodeViewModel beansNode = app.FindNode(beans)!;
        Assert.NotNull(harness.FindItem(shelfNode));
        Assert.NotNull(harness.FindItem(beansNode));
        Assert.True(HeadlessMainWindow.FindExpandChevron(harness.FindItem(home)).IsVisible);
    }

    [AvaloniaFact]
    public async Task ItemSelection_IsNotClearedWhenItsContainerIsPreparedAfterSelection()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid beans = await app.Database.AddItemAsync(
            "Beans",
            ReservedContainers.UnallocatedId,
            quantity: 3,
            expiryDate: new DateOnly(2027, 4, 30));
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel unallocated = app.FindNode(ReservedContainers.UnallocatedId)!;

        // Load the lazy branch without expanding it in the tree: the item view
        // model exists, but its TreeViewItem has not been prepared yet.
        await unallocated.EnsureChildrenLoadedAsync();
        InventoryNodeViewModel beansNode = app.FindNode(beans)!;

        // Selection goes through the TreeView, as a reveal after a command does.
        harness.Tree.SelectedItem = beansNode;
        await harness.PumpAsync();
        await app.WaitForSelectionAsync("Beans");
        await harness.PumpAsync();

        Assert.Same(beansNode, app.ViewModel.SelectedNode);
        Assert.True(app.ViewModel.ShowSelectedInventoryFields);
        Assert.False(app.ViewModel.IsContainerSelected);
        Assert.Equal("Beans", app.ViewModel.SelectedName);
        Assert.Equal("Canned Food", app.ViewModel.SelectedTypeName);
        Assert.Equal("3", app.ViewModel.SelectedQuantityText);
        Assert.Equal("2027-04-30", app.ViewModel.SelectedExpiryText);

        // Preparing the container used to feed its style-bound IsSelected=false
        // back into the tree, removing the selected item and clearing the pane.
        TreeViewItem unallocatedItem = harness.FindItem(unallocated);
        unallocatedItem.IsExpanded = true;
        await harness.PumpAsync();

        Assert.Same(beansNode, app.ViewModel.SelectedNode);
        Assert.True(app.ViewModel.ShowSelectedInventoryFields);
        Assert.False(app.ViewModel.IsContainerSelected);
        Assert.Equal("Beans", app.ViewModel.SelectedName);
        Assert.Equal("Canned Food", app.ViewModel.SelectedTypeName);
        Assert.Equal("3", app.ViewModel.SelectedQuantityText);
        Assert.Equal("2027-04-30", app.ViewModel.SelectedExpiryText);
        Assert.True(harness.FindItem(beansNode).IsSelected);

        // A collapse/expand keeps the same item selected and its details loaded.
        unallocatedItem.IsExpanded = false;
        await harness.PumpAsync();
        unallocatedItem.IsExpanded = true;
        await harness.PumpAsync();

        Assert.Same(beansNode, app.ViewModel.SelectedNode);
        Assert.True(app.ViewModel.ShowSelectedInventoryFields);
        Assert.False(app.ViewModel.IsContainerSelected);
        Assert.Equal("Beans", app.ViewModel.SelectedName);
        Assert.True(harness.FindItem(beansNode).IsSelected);
    }

    [AvaloniaFact]
    public async Task DropPayload_MustMatchTheTrackedSource()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await app.Database.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid targetId = await app.Database.AddContainerAsync("Target", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel source = app.FindNode(sourceId)!;
        InventoryNodeViewModel target = app.FindNode(targetId)!;

        DataTransfer realPayload = HeadlessMainWindow.CreateDragData(source);
        Assert.True(harness.IsDropPayloadValid(realPayload, source, target));

        DataTransfer missingPayload = new();
        Assert.False(harness.IsDropPayloadValid(missingPayload, source, target));

        DataTransfer foreignPayload = TreeDragPayload.Create(Guid.NewGuid());
        Assert.False(harness.IsDropPayloadValid(foreignPayload, source, target));
    }

    [AvaloniaFact]
    public async Task DropTargetHighlight_IsVisibleOnTheRealizedNodeBorder()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid targetId = await app.Database.AddContainerAsync("Drop target", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel target = app.FindNode(targetId)!;
        TreeViewItem targetItem = harness.FindItem(target);

        Border border = targetItem.GetVisualDescendants()
            .OfType<Border>()
            .First(candidate => candidate.Classes.Contains("node"));

        target.IsDropTarget = true;
        await harness.PumpAsync();

        Assert.Contains("drop-target", border.Classes);

        target.IsDropTarget = false;
        await harness.PumpAsync();

        Assert.DoesNotContain("drop-target", border.Classes);
    }

    [AvaloniaFact]
    public async Task DragOverAndDrop_WithMissingOrForeignPayload_RejectsWithoutMoving()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await app.Database.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid targetId = await app.Database.AddContainerAsync("Target", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel source = app.FindNode(sourceId)!;
        InventoryNodeViewModel target = app.FindNode(targetId)!;

        harness.BeginDrag(source);

        DataTransfer missingPayload = new();
        harness.RaiseDrag(target, RawDragEventType.DragOver, missingPayload);
        await harness.PumpAsync();
        Assert.False(target.IsDropTarget);

        harness.RaiseDrag(target, RawDragEventType.Drop, missingPayload);
        await harness.PumpAsync();
        Assert.Equal(ReservedContainers.MainId, await app.Database.GetParentOfContainerAsync(sourceId));

        harness.EndDrag();

        harness.BeginDrag(source);
        DataTransfer foreignPayload = TreeDragPayload.Create(Guid.NewGuid());
        harness.RaiseDrag(target, RawDragEventType.DragOver, foreignPayload);
        await harness.PumpAsync();
        Assert.False(target.IsDropTarget);

        harness.RaiseDrag(target, RawDragEventType.Drop, foreignPayload);
        await harness.PumpAsync();
        Assert.Equal(ReservedContainers.MainId, await app.Database.GetParentOfContainerAsync(sourceId));

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DragOver_OnAValidContainer_HighlightsItAndDragLeaveClearsIt()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid targetId = await app.Database.AddContainerAsync("Drop target", ReservedContainers.MainId);
        Guid itemId = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel target = app.FindNode(targetId)!;
        InventoryNodeViewModel item = app.FindNode(itemId)!;
        Border border = harness.FindNodeBorder(target);

        harness.BeginDrag(item);
        harness.RaiseDrag(target, RawDragEventType.DragOver);
        await harness.PumpAsync();

        Assert.True(target.IsDropTarget);
        Assert.Contains("drop-target", border.Classes);

        harness.RaiseDrag(target, RawDragEventType.DragLeave);
        await harness.PumpAsync();

        Assert.False(target.IsDropTarget);
        Assert.DoesNotContain("drop-target", border.Classes);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DragOverAndDrop_OnAnItemOrRoot_ShowsNoTargetAndDoesNotMove()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid itemId = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        Guid otherItemId = await app.Database.AddItemAsync("Rice", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel item = app.FindNode(itemId)!;
        InventoryNodeViewModel otherItem = app.FindNode(otherItemId)!;
        InventoryNodeViewModel root = app.FindNode(ReservedContainers.RootId)!;

        harness.BeginDrag(item);
        harness.RaiseDrag(otherItem, RawDragEventType.DragOver);
        await harness.PumpAsync();

        Assert.False(otherItem.IsDropTarget);
        Assert.DoesNotContain("drop-target", harness.FindNodeBorder(otherItem).Classes);

        harness.RaiseDrag(otherItem, RawDragEventType.Drop);
        await harness.PumpAsync();

        Assert.Equal(ReservedContainers.MainId, await app.Database.GetContainerOfItemAsync(itemId));
        Assert.Equal("That move is not allowed.", app.ViewModel.StatusMessage);
        harness.EndDrag();
        await harness.PumpAsync();

        harness.BeginDrag(item);
        harness.RaiseDrag(root, RawDragEventType.DragOver);
        await harness.PumpAsync();

        Assert.False(root.IsDropTarget);
        Assert.DoesNotContain("drop-target", harness.FindNodeBorder(root).Classes);
        Assert.False(otherItem.IsDropTarget);

        harness.RaiseDrag(root, RawDragEventType.Drop);
        await harness.PumpAsync();

        Assert.Equal(ReservedContainers.MainId, await app.Database.GetContainerOfItemAsync(itemId));
        Assert.Equal("That move is not allowed.", app.ViewModel.StatusMessage);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task Drop_OnAValidContainer_MovesTheItemAndClearsTheHighlight()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid targetId = await app.Database.AddContainerAsync("Drop target", ReservedContainers.MainId);
        Guid itemId = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel target = app.FindNode(targetId)!;
        InventoryNodeViewModel item = app.FindNode(itemId)!;

        harness.BeginDrag(item);
        harness.RaiseDrag(target, RawDragEventType.DragOver);
        await harness.PumpAsync();
        Assert.True(target.IsDropTarget);

        harness.RaiseDrag(target, RawDragEventType.Drop);
        await harness.PumpAsync();
        await TestApp.WaitForPropertyAsync(
            app.ViewModel,
            nameof(app.ViewModel.StatusMessage),
            () => app.ViewModel.StatusMessage.StartsWith("Moved", StringComparison.Ordinal));
        await harness.PumpAsync();

        Assert.Equal(targetId, await app.Database.GetContainerOfItemAsync(itemId));
        Assert.Equal(itemId, app.ViewModel.SelectedNode!.Id);
        Assert.False(target.IsDropTarget);
        Assert.DoesNotContain("drop-target", harness.FindNodeBorder(target).Classes);
        Assert.Equal("Moved 'Beans' to 'Drop target'.", app.ViewModel.StatusMessage);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task Drop_OnSelfOrADescendant_IsRejectedWithoutMoving()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid topId = await app.Database.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid childId = await app.Database.AddContainerAsync("Child", topId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel top = app.FindNode(topId)!;
        await harness.ExpandAsync(top);
        InventoryNodeViewModel child = app.FindNode(childId)!;

        harness.BeginDrag(top);
        harness.RaiseDrag(child, RawDragEventType.DragOver);
        await harness.PumpAsync();

        Assert.False(child.IsDropTarget);
        Assert.DoesNotContain("drop-target", harness.FindNodeBorder(child).Classes);

        harness.RaiseDrag(child, RawDragEventType.Drop);
        await harness.PumpAsync();

        Assert.Equal(ReservedContainers.MainId, await app.Database.GetParentOfContainerAsync(topId));
        Assert.Equal(topId, await app.Database.GetParentOfContainerAsync(childId));
        Assert.Equal("That move is not allowed.", app.ViewModel.StatusMessage);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task ReparentedItem_CanBeSelectedAndShowsItsDetailsAfterDeletingItsContainer()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid doomed = await app.Database.AddContainerAsync("Doomed", ReservedContainers.UnallocatedId);
        Guid survivor = await app.Database.AddItemAsync(
            "Survivor",
            doomed,
            quantity: 2,
            expiryDate: new DateOnly(2028, 1, 15));
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        InventoryNodeViewModel unallocated = app.FindNode(ReservedContainers.UnallocatedId)!;
        await harness.ExpandAsync(unallocated);

        InventoryNodeViewModel doomedNode = app.FindNode(doomed)!;
        await harness.SelectAsync(app, doomedNode, "Doomed");

        app.Dialogs.OnShowDeleteContainer = _ =>
            Task.FromResult<ContainerDeleteMode?>(ContainerDeleteMode.ReparentChildren);

        await app.ViewModel.DeleteCommand.ExecuteAsync(null);
        await harness.PumpAsync();

        Assert.Equal("Container removed.", app.ViewModel.StatusMessage);
        Assert.Equal(
            ReservedContainers.UnallocatedId,
            await app.Database.GetContainerOfItemAsync(survivor));

        // The delete command refreshes Unallocated; realize the surviving item in
        // that refreshed branch before selecting it through the tree.
        await unallocated.RefreshAsync();
        TreeViewItem unallocatedItem = harness.FindItem(unallocated);
        unallocatedItem.IsExpanded = true;
        await harness.PumpAsync();

        InventoryNodeViewModel survivorNode = app.FindNode(survivor)!;
        Assert.NotNull(harness.FindItem(survivorNode));

        await harness.SelectAsync(app, survivorNode, "Survivor");

        Assert.Same(survivorNode, app.ViewModel.SelectedNode);
        Assert.True(app.ViewModel.ShowSelectedInventoryFields);
        Assert.False(app.ViewModel.IsContainerSelected);
        Assert.Equal("Survivor", app.ViewModel.SelectedName);
        Assert.Equal("Canned Food", app.ViewModel.SelectedTypeName);
        Assert.Equal("2", app.ViewModel.SelectedQuantityText);
        Assert.Equal("2028-01-15", app.ViewModel.SelectedExpiryText);
    }

    [AvaloniaFact]
    public async Task ZoomBars_ExposeAccessibleControlsAndShowTheModelPercentage()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        string[] expectedButtons =
        [
            "Zoom tree out",
            "Zoom tree in",
            "Reset tree zoom",
            "Zoom detail out",
            "Zoom detail in",
            "Reset detail zoom",
        ];

        foreach (string name in expectedButtons)
        {
            Assert.True(harness.FindButton(name).IsEffectivelyEnabled);
        }

        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, "{0:P0}", app.ViewModel.TreeZoom),
            harness.FindZoomPercentage("Zoom tree out").Text);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, "{0:P0}", app.ViewModel.DetailZoom),
            harness.FindZoomPercentage("Zoom detail out").Text);
    }

    [AvaloniaFact]
    public async Task ZoomBarButtons_ChangeOnlyTheirOwnPane()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        TextBlock treePercentage = harness.FindZoomPercentage("Zoom tree out");
        TextBlock detailPercentage = harness.FindZoomPercentage("Zoom detail out");

        void AssertZoom(double treeZoom, double detailZoom)
        {
            Assert.Equal(treeZoom, app.ViewModel.TreeZoom, precision: 10);
            Assert.Equal(detailZoom, app.ViewModel.DetailZoom, precision: 10);
            Assert.Equal(
                string.Format(CultureInfo.CurrentCulture, "{0:P0}", treeZoom),
                treePercentage.Text);
            Assert.Equal(
                string.Format(CultureInfo.CurrentCulture, "{0:P0}", detailZoom),
                detailPercentage.Text);
        }

        harness.Click(harness.FindButton("Zoom tree in"));
        await harness.PumpAsync();
        AssertZoom(1.1, 1.0);

        harness.Click(harness.FindButton("Zoom detail out"));
        await harness.PumpAsync();
        AssertZoom(1.1, 0.9);

        harness.Click(harness.FindButton("Zoom detail in"));
        await harness.PumpAsync();
        AssertZoom(1.1, 1.0);

        harness.Click(harness.FindButton("Zoom tree out"));
        await harness.PumpAsync();
        AssertZoom(1.0, 1.0);

        harness.Click(harness.FindButton("Zoom tree in"));
        harness.Click(harness.FindButton("Zoom detail in"));
        await harness.PumpAsync();
        AssertZoom(1.1, 1.1);

        harness.Click(harness.FindButton("Reset detail zoom"));
        await harness.PumpAsync();
        AssertZoom(1.1, 1.0);

        harness.Click(harness.FindButton("Reset tree zoom"));
        await harness.PumpAsync();
        AssertZoom(1.0, 1.0);
    }

    [AvaloniaFact]
    public async Task TreeRow_ZoomTransformTracksTheViewModelAndScalesTheLayout()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid itemId = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel item = app.FindNode(itemId)!;
        await harness.PumpAsync();

        LayoutTransformControl row = harness.FindRowLayoutTransform(item);

        Assert.Equal(1.0, app.ViewModel.TreeZoom);
        AssertUniformScale(row, 1.0);
        double heightAt100Percent = row.Bounds.Height;
        Assert.True(heightAt100Percent > 0);

        // A command path must reapply the binding, not just a direct assignment.
        app.ViewModel.TreeZoomInCommand.Execute(null);
        await harness.PumpAsync();
        Assert.Equal(1.1, app.ViewModel.TreeZoom, precision: 10);
        AssertUniformScale(row, 1.1);

        app.ViewModel.TreeZoomOutCommand.Execute(null);
        await harness.PumpAsync();
        AssertUniformScale(row, 1.0);

        app.ViewModel.TreeZoom = 0.5;
        await harness.PumpAsync();
        AssertUniformScale(row, 0.5);
        double heightAt50Percent = row.Bounds.Height;

        app.ViewModel.TreeZoom = 2.0;
        await harness.PumpAsync();
        AssertUniformScale(row, 2.0);
        double heightAt200Percent = row.Bounds.Height;

        // LayoutTransform is not just a data value: the realised row really
        // shrinks and grows, so an identity or unbound transform cannot pass.
        Assert.True(heightAt50Percent < heightAt100Percent);
        Assert.True(heightAt200Percent > heightAt100Percent);
        Assert.InRange(
            heightAt50Percent,
            (heightAt100Percent * 0.5) - 2,
            (heightAt100Percent * 0.5) + 2);
        Assert.InRange(
            heightAt200Percent,
            (heightAt100Percent * 2) - 2,
            (heightAt100Percent * 2) + 2);
    }

    [AvaloniaTheory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public async Task DetailPane_ZoomTransformTracksTheViewModel(double zoom)
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        LayoutTransformControl detail = harness.FindDetailLayoutTransform();

        AssertUniformScale(detail, 1.0);

        app.ViewModel.DetailZoom = zoom;
        await harness.PumpAsync();

        Assert.Equal(zoom, app.ViewModel.DetailZoom, precision: 10);
        Assert.Equal(1.0, app.ViewModel.TreeZoom);
        AssertUniformScale(detail, zoom);
    }

    private static void AssertUniformScale(LayoutTransformControl control, double expected)
    {
        ScaleTransform scale = Assert.IsType<ScaleTransform>(control.LayoutTransform);

        Assert.Equal(expected, scale.ScaleX, precision: 10);
        Assert.Equal(expected, scale.ScaleY, precision: 10);
    }

    [AvaloniaTheory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public async Task Drop_OnAValidContainer_StillMovesWhileZoomed(double zoom)
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid targetId = await app.Database.AddContainerAsync("Drop target", ReservedContainers.MainId);
        Guid itemId = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel target = app.FindNode(targetId)!;
        InventoryNodeViewModel item = app.FindNode(itemId)!;

        app.ViewModel.TreeZoom = zoom;
        await harness.PumpAsync();

        harness.BeginDrag(item);
        harness.RaiseDrag(target, RawDragEventType.DragOver);
        await harness.PumpAsync();

        Assert.True(target.IsDropTarget);
        Assert.Contains("drop-target", harness.FindNodeBorder(target).Classes);

        harness.RaiseDrag(target, RawDragEventType.Drop);
        await harness.PumpAsync();
        await TestApp.WaitForPropertyAsync(
            app.ViewModel,
            nameof(app.ViewModel.StatusMessage),
            () => app.ViewModel.StatusMessage.StartsWith("Moved", StringComparison.Ordinal));
        await harness.PumpAsync();

        Assert.Equal(targetId, await app.Database.GetContainerOfItemAsync(itemId));
        Assert.False(target.IsDropTarget);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaTheory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public async Task DragOverAnItem_IsStillRejectedWhileZoomed(double zoom)
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid itemId = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        Guid otherItemId = await app.Database.AddItemAsync("Rice", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        InventoryNodeViewModel item = app.FindNode(itemId)!;
        InventoryNodeViewModel otherItem = app.FindNode(otherItemId)!;

        app.ViewModel.TreeZoom = zoom;
        await harness.PumpAsync();

        harness.BeginDrag(item);
        harness.RaiseDrag(otherItem, RawDragEventType.DragOver);
        await harness.PumpAsync();

        Assert.False(otherItem.IsDropTarget);
        Assert.DoesNotContain("drop-target", harness.FindNodeBorder(otherItem).Classes);

        harness.RaiseDrag(otherItem, RawDragEventType.Drop);
        await harness.PumpAsync();

        Assert.Equal(ReservedContainers.MainId, await app.Database.GetContainerOfItemAsync(itemId));
        Assert.Equal("That move is not allowed.", app.ViewModel.StatusMessage);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DraggingNearTheBottomEdge_AutoScrollsAndMovesTheHighlightToTheNodeUnderThePointer()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await AddScrollableTreeAsync(app);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        InventoryNodeViewModel source = app.FindNode(sourceId)!;
        ScrollViewer treeScroll = harness.TreeScrollViewer;

        // The rows have to be realised and the viewport measured before the
        // stationary pointer can be aimed at a row in the bottom edge zone.
        Assert.True(treeScroll.Viewport.Height > 0);
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);

        (Point bottomEdge, double rowHeight, InventoryNodeViewModel initiallyUnderPointer) =
            harness.FindEdgePointInsideARow(treeScroll, atTop: false, exclude: source);
        Assert.False(initiallyUnderPointer.IsPlaceholder);
        Assert.NotSame(source, initiallyUnderPointer);
        Assert.Same(initiallyUnderPointer, harness.FindNodeUnder(bottomEdge));

        harness.BeginDrag(source);
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);

        // More than two row heights means the pointer is over a different row.
        await harness.WaitForScrollOffsetAsync(
            treeScroll,
            rowHeight * 2.5,
            TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        // The pointer never moved; the tree scrolled under it. The highlight must
        // follow the node that is now under the pointer, not stay on the first.
        InventoryNodeViewModel? nowUnderPointer = harness.FindNodeUnder(bottomEdge);
        Assert.NotNull(nowUnderPointer);
        Assert.NotSame(initiallyUnderPointer, nowUnderPointer);
        Assert.True(nowUnderPointer!.IsDropTarget);
        Assert.False(initiallyUnderPointer.IsDropTarget);

        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragLeave);
        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task AutoScrolledDrop_UsesTheNodeUnderThePointerAtDropTime()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await AddScrollableTreeAsync(app);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);
        double maxOffset = treeScroll.Extent.Height - treeScroll.Viewport.Height;
        Assert.True(maxOffset > 200);

        // Start the drag while the source is on screen, then leave only enough
        // scroll room for the timer to clamp. Once clamped the view is stable,
        // so the node under the pointer cannot change between assert and drop.
        harness.BeginDrag(app.FindNode(sourceId)!);
        treeScroll.Offset = new Vector(0, maxOffset - 120);
        await harness.PumpAsync();

        (Point bottomEdge, _, InventoryNodeViewModel beforeScrolling) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));
        Assert.Same(beforeScrolling, harness.FindNodeUnder(bottomEdge));

        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);

        // The timer stops within 0.5 px of the end rather than always landing on
        // the exact extent, so wait for that threshold and then for the view to
        // go quiet before capturing the node to drop on.
        await harness.WaitForScrollOffsetAsync(
            treeScroll,
            maxOffset - 0.5,
            TimeSpan.FromSeconds(10));
        await harness.PumpAsync();
        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));

        InventoryNodeViewModel? atDrop = harness.FindNodeUnder(bottomEdge);
        Assert.NotNull(atDrop);
        Assert.NotSame(beforeScrolling, atDrop);
        Assert.True(atDrop!.IsDropTarget);

        // No drag-over follows the scroll: the drop must re-hit-test the
        // stationary pointer instead of trusting a remembered target.
        harness.RaiseDropAt(bottomEdge);
        await harness.PumpAsync();
        await TestApp.WaitForPropertyAsync(
            app.ViewModel,
            nameof(app.ViewModel.StatusMessage),
            () => app.ViewModel.StatusMessage.StartsWith("Moved", StringComparison.Ordinal));
        await harness.PumpAsync();

        Assert.Equal(atDrop.Id, await app.Database.GetParentOfContainerAsync(sourceId));
        Assert.Equal($"Moved 'A source shelf' to '{atDrop.Name}'.", app.ViewModel.StatusMessage);
        Assert.False(atDrop.IsDropTarget);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DropOverEmptySpace_AfterHighlightingAContainer_CancelsWithoutReusingTheHighlight()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await app.Database.AddContainerAsync("A source shelf", ReservedContainers.MainId);
        Guid targetId = await app.Database.AddContainerAsync("Drop target", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Viewport.Height > 0);

        // Three rows leave the lower half of the viewport empty.
        Point emptyPoint = harness.TreePoint(60, treeScroll.Viewport.Height / 2);
        Assert.Null(harness.FindNodeUnder(emptyPoint));

        InventoryNodeViewModel target = app.FindNode(targetId)!;
        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDrag(target, RawDragEventType.DragOver);
        await harness.PumpAsync();
        Assert.True(target.IsDropTarget);

        harness.RaiseDropAt(emptyPoint);
        await harness.PumpAsync();

        // A stale target would start a move synchronously: RunAsync sets the
        // busy flag and the status before its first await.
        Assert.False(app.ViewModel.IsBusy);
        Assert.Equal("Ready", app.ViewModel.StatusMessage);
        Assert.Equal(ReservedContainers.MainId, await app.Database.GetParentOfContainerAsync(sourceId));
        Assert.False(target.IsDropTarget);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DropOverTheScrollbar_AfterHighlightingAContainer_CancelsWithoutReusingTheHighlight()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await app.Database.AddContainerAsync("A source shelf", ReservedContainers.MainId);
        Guid targetId = await app.Database.AddContainerAsync("Drop target", ReservedContainers.MainId);
        await AddFillerContainersAsync(app);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);

        // The vertical scrollbar overlays the right edge of the viewport, so a
        // point inside its track is inside the tree but over no row.
        Point scrollbarPoint = harness.TreePoint(
            treeScroll.Bounds.Width - 8,
            treeScroll.Viewport.Height / 2);
        Assert.Null(harness.FindNodeUnder(scrollbarPoint));

        InventoryNodeViewModel target = app.FindNode(targetId)!;
        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDrag(target, RawDragEventType.DragOver);
        await harness.PumpAsync();
        Assert.True(target.IsDropTarget);

        harness.RaiseDropAt(scrollbarPoint);
        await harness.PumpAsync();

        Assert.False(app.ViewModel.IsBusy);
        Assert.Equal("Ready", app.ViewModel.StatusMessage);
        Assert.Equal(ReservedContainers.MainId, await app.Database.GetParentOfContainerAsync(sourceId));
        Assert.False(target.IsDropTarget);

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DraggingFromTheEdgeTowardsTheMiddle_StopsAutoScroll()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await AddScrollableTreeAsync(app);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);

        (Point bottomEdge, double rowHeight, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));

        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);
        await harness.WaitForScrollOffsetAsync(
            treeScroll,
            rowHeight * 2.5,
            TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        // Moving into the middle of the viewport leaves the edge zone but not
        // the tree; scrolling must stop as soon as the edge is left.
        harness.RaiseDragAt(
            harness.TreePoint(60, treeScroll.Viewport.Height / 2),
            RawDragEventType.DragOver);
        await harness.PumpAsync();

        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));

        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragLeave);
        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task AutoScrollAtTheBottom_ClampsToTheScrollableExtent()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await AddScrollableTreeAsync(app);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);
        double maxOffset = treeScroll.Extent.Height - treeScroll.Viewport.Height;

        harness.BeginDrag(app.FindNode(sourceId)!);
        treeScroll.Offset = new Vector(0, Math.Max(0, maxOffset - 80));
        await harness.PumpAsync();

        (Point bottomEdge, _, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);

        // The timer stops when the next change would be under 0.5 px, so the
        // final offset can sit up to 0.5 px short of the exact extent.
        await harness.WaitForScrollOffsetAsync(
            treeScroll,
            maxOffset - 0.5,
            TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        Assert.True(
            treeScroll.Offset.Y <= maxOffset + 0.001,
            $"Offset {treeScroll.Offset.Y} exceeded the scrollable extent {maxOffset}.");
        Assert.True(
            treeScroll.Offset.Y >= maxOffset - 0.5,
            $"Offset {treeScroll.Offset.Y} stopped more than 0.5 px short of {maxOffset}.");

        // At the clamp the timer must stop rather than overscroll or jitter.
        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));

        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragLeave);
        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task AutoScrollAtTheTop_ClampsToZero()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await AddScrollableTreeAsync(app);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);

        harness.BeginDrag(app.FindNode(sourceId)!);
        treeScroll.Offset = new Vector(0, 80);
        await harness.PumpAsync();

        (Point topEdge, _, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: true,
                exclude: app.FindNode(sourceId));
        harness.RaiseDragAt(topEdge, RawDragEventType.DragOver);

        // The timer stops when the next change would be under 0.5 px, so the
        // final offset can sit up to 0.5 px above zero.
        await harness.WaitForScrollOffsetBelowAsync(
            treeScroll,
            0.5,
            TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        Assert.True(treeScroll.Offset.Y >= 0);
        Assert.True(
            treeScroll.Offset.Y <= 0.5,
            $"Offset {treeScroll.Offset.Y} stopped more than 0.5 px above zero.");

        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));

        harness.RaiseDragAt(topEdge, RawDragEventType.DragLeave);
        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaTheory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public async Task AutoScrollWhileZoomed_TracksTheNodeUnderThePointer(double zoom)
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid sourceId = await AddScrollableTreeAsync(app);
        await app.InitializeAsync();
        app.ViewModel.TreeZoom = zoom;

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);
        await harness.PumpAsync();

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Viewport.Height > 0);
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);

        (Point bottomEdge, double rowHeight, InventoryNodeViewModel initiallyUnderPointer) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));
        Assert.False(initiallyUnderPointer.IsPlaceholder);
        Assert.NotSame(app.FindNode(sourceId), initiallyUnderPointer);
        Assert.Same(initiallyUnderPointer, harness.FindNodeUnder(bottomEdge));

        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);
        await harness.WaitForScrollOffsetAsync(
            treeScroll,
            rowHeight * 2.5,
            TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        InventoryNodeViewModel? nowUnderPointer = harness.FindNodeUnder(bottomEdge);
        Assert.NotNull(nowUnderPointer);
        Assert.NotSame(initiallyUnderPointer, nowUnderPointer);
        Assert.True(nowUnderPointer!.IsDropTarget);
        Assert.False(initiallyUnderPointer.IsDropTarget);

        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragLeave);
        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DraggingNearTheTopEdge_AutoScrollsBackUp()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await AddFillerContainersAsync(app);
        Guid sourceId = await app.Database.AddContainerAsync("A source shelf", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Viewport.Height > 0);
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);

        // Start the drag while the source row is still on screen, then scroll it
        // away and hold the pointer in the top edge zone.
        harness.BeginDrag(app.FindNode(sourceId)!);
        treeScroll.Offset = new Vector(0, 300);
        await harness.PumpAsync();

        (Point topEdge, _, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: true,
                exclude: app.FindNode(sourceId));
        harness.RaiseDragAt(topEdge, RawDragEventType.DragOver);
        await harness.WaitForScrollOffsetBelowAsync(treeScroll, 220, TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        Assert.True(treeScroll.Offset.Y <= 220);

        harness.RaiseDragAt(topEdge, RawDragEventType.DragLeave);
        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task DragLeave_StopsAutoScroll()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await AddFillerContainersAsync(app);
        Guid sourceId = await app.Database.AddContainerAsync("A source shelf", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Viewport.Height > 0);
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);
        (Point bottomEdge, _, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));

        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);
        await harness.WaitForScrollOffsetAsync(treeScroll, 80, TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragLeave);
        await harness.PumpAsync();

        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task Drop_StopsAutoScroll()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await AddFillerContainersAsync(app);
        Guid sourceId = await app.Database.AddContainerAsync("A source shelf", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Viewport.Height > 0);
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);
        (Point bottomEdge, _, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));

        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);
        await harness.WaitForScrollOffsetAsync(treeScroll, 80, TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        harness.RaiseDragAt(bottomEdge, RawDragEventType.Drop);
        await harness.PumpAsync();
        await TestApp.WaitForPropertyAsync(
            app.ViewModel,
            nameof(app.ViewModel.StatusMessage),
            () => app.ViewModel.StatusMessage.StartsWith("Moved", StringComparison.Ordinal));
        await harness.PumpAsync();

        Assert.NotEqual(ReservedContainers.MainId, await app.Database.GetParentOfContainerAsync(sourceId));

        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));

        harness.EndDrag();
        await harness.PumpAsync();
    }

    [AvaloniaFact]
    public async Task ClosingTheWindow_StopsAutoScroll()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await AddFillerContainersAsync(app);
        Guid sourceId = await app.Database.AddContainerAsync("A source shelf", ReservedContainers.MainId);
        await app.InitializeAsync();

        HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(main);

        ScrollViewer treeScroll = harness.TreeScrollViewer;
        Assert.True(treeScroll.Viewport.Height > 0);
        Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);
        (Point bottomEdge, _, _) =
            harness.FindEdgePointInsideARow(
                treeScroll,
                atTop: false,
                exclude: app.FindNode(sourceId));

        harness.BeginDrag(app.FindNode(sourceId)!);
        harness.RaiseDragAt(bottomEdge, RawDragEventType.DragOver);
        await harness.WaitForScrollOffsetAsync(treeScroll, 80, TimeSpan.FromSeconds(10));
        await harness.PumpAsync();

        harness.Window.Close();

        await harness.ExpectNoScrollAsync(treeScroll, TimeSpan.FromMilliseconds(300));
        await harness.DisposeAsync();
    }

    [AvaloniaFact]
    public async Task CtrlWheel_ZoomsOnlyThePaneUnderThePointer()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        Point treePoint = harness.TreePoint(150, 150);
        harness.Window.MouseWheel(treePoint, new Vector(0, 1), RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.1, app.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(1.0, app.ViewModel.DetailZoom);

        ScrollViewer detailPane = harness.Window.FindControl<ScrollViewer>("DetailPane")
            ?? throw new InvalidOperationException("The detail pane is missing.");
        Point detailPoint = detailPane.TranslatePoint(new Point(40, 40), harness.Window)
            ?? throw new InvalidOperationException("The detail pane is not in the window.");

        harness.Window.MouseWheel(detailPoint, new Vector(0, -1), RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.1, app.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(0.9, app.ViewModel.DetailZoom, precision: 10);

        // Without Ctrl the wheel scrolls the list instead of zooming.
        harness.Window.MouseWheel(treePoint, new Vector(0, -1), RawInputModifiers.None);
        await harness.PumpAsync();

        Assert.Equal(1.1, app.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(0.9, app.ViewModel.DetailZoom, precision: 10);
    }

    [AvaloniaFact]
    public async Task CtrlWheel_OverTheDetailZoomBar_ZoomsTheDetailPane()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        Button detailZoomOut = harness.FindButton("Zoom detail out");
        Point zoomBarPoint = detailZoomOut.TranslatePoint(
            new Point(detailZoomOut.Bounds.Width / 2, detailZoomOut.Bounds.Height / 2),
            harness.Window)
            ?? throw new InvalidOperationException("The detail zoom bar is not in the window.");

        // The zoom bar sits in the details pane host, outside the details
        // scroll viewer's own bounds.
        harness.Window.MouseWheel(zoomBarPoint, new Vector(0, 1), RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.1, app.ViewModel.DetailZoom, precision: 10);
        Assert.Equal(1.0, app.ViewModel.TreeZoom);
    }

    [AvaloniaFact]
    public async Task CtrlPlusMinusAndZero_ZoomTheFocusedPaneWithTheTreeAsFallback()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        // Focus outside the details pane: the tree is the fallback target.
        Assert.True(harness.FindButton("Add item").Focus());
        await harness.PumpAsync();

        harness.Window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.1, app.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(1.0, app.ViewModel.DetailZoom);

        harness.Window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control);
        harness.Window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(0.9, app.ViewModel.TreeZoom, precision: 10);

        harness.Window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.0, app.ViewModel.TreeZoom);

        // Focus inside the details pane: the shortcut applies there instead.
        Button detailZoomIn = harness.FindButton("Zoom detail in");
        Assert.True(detailZoomIn.Focus());
        await harness.PumpAsync();

        harness.Window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.1, app.ViewModel.DetailZoom, precision: 10);
        Assert.Equal(1.0, app.ViewModel.TreeZoom);

        harness.Window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.Control);
        await harness.PumpAsync();

        Assert.Equal(1.0, app.ViewModel.DetailZoom);
    }

    [AvaloniaFact]
    public async Task ConsumeButton_IsVisibleOnlyForOrdinaryItemsWithQuantity()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid foodId = await app.Database.AddItemAsync(
            "Beans",
            ReservedContainers.UnallocatedId,
            quantity: 3);
        Guid equipmentId = await app.Database.AddItemAsync(
            "Lamp",
            ReservedContainers.UnallocatedId,
            TestInventory.LightingTypeId,
            quantity: 1);
        Guid emptyFoodId = await app.Database.AddItemAsync(
            "Empty jar",
            ReservedContainers.UnallocatedId,
            quantity: 0);
        Guid noteId = await app.Database.AddItemAsync(
            "Note",
            ReservedContainers.UnallocatedId,
            BuiltInTypes.NoteItemTypeId);
        Guid containerId = await app.Database.AddContainerAsync(
            "Pantry",
            ReservedContainers.UnallocatedId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel unallocated = app.FindNode(ReservedContainers.UnallocatedId)!;
        await harness.ExpandAsync(unallocated);

        await harness.SelectAsync(app, app.FindNode(foodId)!, "Beans");
        Button consume = harness.FindButton("Consume part of the selected item");
        Assert.True(consume.IsVisible);
        Assert.True(consume.IsEffectivelyEnabled);

        // An equipment item is an ordinary item too, so the action is offered.
        await harness.SelectAsync(app, app.FindNode(equipmentId)!, "Lamp");
        Assert.True(consume.IsVisible);
        Assert.True(consume.IsEffectivelyEnabled);

        // An ordinary item with nothing left stays visible but disabled: the
        // action is still discoverable, and the enablement gate is the quantity.
        await harness.SelectAsync(app, app.FindNode(emptyFoodId)!, "Empty jar");
        Assert.True(consume.IsVisible);
        Assert.False(consume.IsEffectivelyEnabled);

        // A Note item and a container have no quantity to consume, so the button
        // disappears even though the details pane stays open.
        await harness.SelectAsync(app, app.FindNode(noteId)!, "Note");
        Assert.False(consume.IsVisible);

        await harness.SelectAsync(app, app.FindNode(containerId)!, "Pantry");
        Assert.False(consume.IsVisible);
    }

    [AvaloniaFact]
    public async Task ReportsMenu_OffersTheConsumptionLog()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.InitializeAsync();
        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        Menu menu = harness.Window.GetVisualDescendants().OfType<Menu>().Single();
        MenuItem reports = menu.Items.OfType<MenuItem>().Single(
            item => ((string?)item.Header)?.Contains("Reports", StringComparison.Ordinal) == true);
        MenuItem consumption = reports.Items.OfType<MenuItem>().Single(
            item => ((string?)item.Header)?.Contains("Consumption", StringComparison.Ordinal) == true);

        Assert.Same(app.ViewModel.OpenConsumptionReportCommand, consumption.Command);
    }

    [AvaloniaFact]
    public async Task OpenRecentMenu_GeneratesDirectMenuItemsWithoutNesting_AndSwitchesDatabasesInRealizedWindow()
    {
        await using TestDatabase second = TestDatabase.Create();
        string secondPath = Path.Combine(second.Directory, "beta-workshop.db");
        await second.Workspace.CreateAsync(secondPath, "electronics-workshop");
        Guid betaBoxId = await second.AddContainerAsync("Beta Box", ReservedContainers.MainId);
        await second.Workspace.CloseAsync();

        await using TestApp app = await TestApp.CreateAsync();
        await app.Database.AddContainerAsync("Alpha Box", ReservedContainers.MainId);
        await app.InitializeAsync();

        // Open DB B and switch back to DB A so both databases are recorded in
        // RecentDatabases while DB A is active.
        app.Files.OpenDatabasePath = secondPath;
        await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);
        Assert.Equal(secondPath, app.ViewModel.CurrentDatabasePath);

        app.Files.OpenDatabasePath = app.Database.DatabasePath;
        await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);
        Assert.Equal(app.Database.DatabasePath, app.ViewModel.CurrentDatabasePath);
        Assert.Equal("Emergency Preparation", app.ViewModel.CurrentProfileName);
        Assert.True(app.ViewModel.HasRecentDatabases);

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        Menu menu = harness.Window.GetVisualDescendants().OfType<Menu>().Single();
        MenuItem fileMenu = menu.Items.OfType<MenuItem>().Single(
            item => ((string?)item.Header)?.Contains("File", StringComparison.Ordinal) == true);
        MenuItem openRecent = harness.Window.FindControl<MenuItem>("OpenRecentMenuItem")
            ?? throw new InvalidOperationException("OpenRecentMenuItem is missing.");
        Assert.True(openRecent.IsEnabled);

        fileMenu.IsSubMenuOpen = true;
        await harness.PumpAsync();

        openRecent.IsSubMenuOpen = true;
        await harness.PumpAsync();

        List<MenuItem> realizedItems = openRecent.GetRealizedContainers()
            .Select(container => Assert.IsType<MenuItem>(container))
            .ToList();
        Assert.Equal(app.ViewModel.RecentDatabases.Count, realizedItems.Count);
        Assert.True(realizedItems.Count >= 2);

        foreach (MenuItem childItem in realizedItems)
        {
            RecentDatabaseViewModel entry = Assert.IsType<RecentDatabaseViewModel>(childItem.DataContext);

            // ItemContainerTheme must style the generated MenuItem directly rather
            // than nesting a second MenuItem inside Header.
            Assert.IsNotType<MenuItem>(childItem.Header);
            Assert.Equal(entry.DisplayName, Assert.IsType<string>(childItem.Header));
            Assert.Same(entry.OpenCommand, childItem.Command);
        }

        MenuItem secondDbItem = realizedItems.Single(
            item => string.Equals(
                ((RecentDatabaseViewModel)item.DataContext!).Path,
                secondPath,
                StringComparison.Ordinal));

        RoutedEventArgs click = new(MenuItem.ClickEvent);
        secondDbItem.RaiseEvent(click);
        Assert.True(click.Handled);

        await TestApp.WaitForPropertyAsync(
            app.ViewModel,
            nameof(MainWindowViewModel.IsBusy),
            () => !app.ViewModel.IsBusy &&
                  string.Equals(app.ViewModel.CurrentDatabasePath, secondPath, StringComparison.Ordinal));
        await harness.PumpAsync();

        openRecent.IsSubMenuOpen = false;
        fileMenu.IsSubMenuOpen = false;
        await harness.PumpAsync();

        Assert.False(app.ViewModel.HasError);
        Assert.Equal(secondPath, app.ViewModel.CurrentDatabasePath);
        Assert.Equal($"Inventory Manager — {Path.GetFileName(secondPath)}", app.ViewModel.WindowTitle);
        Assert.Equal(app.ViewModel.WindowTitle, harness.Window.Title);
        Assert.Equal("Electronics Workshop Storeroom", app.ViewModel.CurrentProfileName);

        TextBlock profileBadge = harness.Window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Single(control => AutomationProperties.GetName(control) == "Active database profile");
        Assert.Equal("Electronics Workshop Storeroom", profileBadge.Text);

        InventoryNodeViewModel root = Assert.IsType<InventoryNodeViewModel>(app.ViewModel.RootNode);
        Assert.True(root.IsExpanded);
        Assert.True(harness.FindItem(root).IsExpanded);

        InventoryNodeViewModel home = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(home);

        Assert.Contains(home.Children, child => child.Id == betaBoxId && child.Name == "Beta Box");
        Assert.DoesNotContain(home.Children, child => child.Name == "Alpha Box");
        Assert.NotNull(harness.FindItem(app.FindNode(betaBoxId)!));
    }

    [AvaloniaFact]
    public async Task OpenDatabaseCommand_WhileDatabaseIsLoaded_RebuildsRealizedTreeWithNewDatabaseContents()
    {
        await using TestDatabase second = TestDatabase.Create();
        string secondPath = Path.Combine(second.Directory, "second-inventory.db");
        await second.Workspace.CreateAsync(secondPath);
        Guid secondContainerId = await second.AddContainerAsync("Second DB Box", ReservedContainers.MainId);
        await second.Workspace.CloseAsync();

        await using TestApp app = await TestApp.CreateAsync();
        Guid firstContainerId = await app.Database.AddContainerAsync("First DB Box", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel firstHome = app.FindNode(ReservedContainers.MainId)!;
        await harness.ExpandAsync(firstHome);

        InventoryNodeViewModel firstContainer = app.FindNode(firstContainerId)!;
        await harness.SelectAsync(app, firstContainer, "First DB Box");
        Assert.True(app.ViewModel.HasSelection);
        Assert.Same(firstContainer, app.ViewModel.SelectedNode);

        app.Files.OpenDatabasePath = secondPath;
        await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);
        await harness.PumpAsync();

        Assert.False(app.ViewModel.HasError);
        Assert.Equal(secondPath, app.ViewModel.CurrentDatabasePath);
        Assert.Equal($"Inventory Manager — {Path.GetFileName(secondPath)}", harness.Window.Title);
        Assert.False(app.ViewModel.HasSelection);
        Assert.Null(app.ViewModel.SelectedNode);
        Assert.Null(harness.Tree.SelectedItem);

        InventoryNodeViewModel root = Assert.IsType<InventoryNodeViewModel>(app.ViewModel.RootNode);
        Assert.Equal(ReservedContainers.RootId, root.Id);
        Assert.True(root.IsExpanded);
        Assert.True(root.HasLoadedChildren);
        Assert.False(root.HasPlaceholder);
        Assert.DoesNotContain(root.Children, child => child.IsPlaceholder);
        Assert.Equal(2, root.Children.Count);

        TreeViewItem realizedRoot = harness.FindItem(root);
        Assert.True(realizedRoot.IsExpanded);

        InventoryNodeViewModel secondHome = app.FindNode(ReservedContainers.MainId)!;
        InventoryNodeViewModel secondUnallocated = app.FindNode(ReservedContainers.UnallocatedId)!;
        Assert.NotSame(firstHome, secondHome);
        Assert.NotNull(harness.FindItem(secondHome));
        Assert.NotNull(harness.FindItem(secondUnallocated));

        await harness.ExpandAsync(secondHome);

        Assert.Contains(
            secondHome.Children,
            child => child.Id == secondContainerId && child.Name == "Second DB Box");
        Assert.DoesNotContain(secondHome.Children, child => child.Name == "First DB Box");
        Assert.NotNull(harness.FindItem(app.FindNode(secondContainerId)!));
    }

    [AvaloniaFact]
    public void ExportOptionsWindow_DefaultsAttachmentsOff_AndReturnsChosenOptionOrNullOnCancel()
    {
        ExportOptionsViewModel optInVm = new(@"C:\exports\workshop.jsonl");
        ExportOptionsWindow optInWindow = new() { DataContext = optInVm };
        bool closed = false;
        optInVm.CloseRequested += () =>
        {
            closed = true;
            optInWindow.Close();
        };

        optInWindow.Show();
        try
        {
            CheckBox checkBox = optInWindow.FindControl<CheckBox>("IncludeAttachmentsCheckBox")
                ?? throw new InvalidOperationException("IncludeAttachmentsCheckBox is missing.");
            Assert.False(checkBox.IsChecked);

            checkBox.IsChecked = true;
            Assert.True(optInVm.IncludeAttachments);

            optInVm.ExportCommand.Execute(null);
            Assert.True(closed);
            Assert.Equal(true, optInVm.Result);
        }
        finally
        {
            if (optInWindow.IsVisible)
            {
                optInWindow.Close();
            }
        }

        ExportOptionsViewModel cancelVm = new(@"C:\exports\workshop.jsonl");
        ExportOptionsWindow cancelWindow = new() { DataContext = cancelVm };
        cancelVm.CloseRequested += () => cancelWindow.Close();

        cancelWindow.Show();
        try
        {
            cancelVm.IncludeAttachments = true;
            cancelVm.CancelCommand.Execute(null);
            Assert.Null(cancelVm.Result);
        }
        finally
        {
            if (cancelWindow.IsVisible)
            {
                cancelWindow.Close();
            }
        }
    }

    [AvaloniaFact]
    public void ExportOptionsWindow_ClosingDirectlyAfterCheckingIncludeAttachments_LeavesResultNull()
    {
        ExportOptionsViewModel viewModel = new(@"C:\exports\workshop.jsonl");
        ExportOptionsWindow window = new() { DataContext = viewModel };

        window.Show();
        try
        {
            CheckBox checkBox = window.FindControl<CheckBox>("IncludeAttachmentsCheckBox")
                ?? throw new InvalidOperationException("IncludeAttachmentsCheckBox is missing.");
            Assert.False(checkBox.IsChecked);

            checkBox.IsChecked = true;
            Assert.True(viewModel.IncludeAttachments);

            window.Close();
            Assert.Null(viewModel.Result);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    private static async Task AddFillerContainersAsync(TestApp app)
    {
        // Enough rows that the tree's viewport can scroll well past an edge zone.
        for (int index = 0; index < 40; index++)
        {
            await app.Database.AddContainerAsync($"Shelf {index:00}", ReservedContainers.MainId);
        }
    }

    /// <summary>
    /// A scrollable tree plus a draggable container that sorts to the top, so it
    /// is on screen when the drag starts.
    /// </summary>
    private static async Task<Guid> AddScrollableTreeAsync(TestApp app)
    {
        Guid sourceId = await app.Database.AddContainerAsync(
            "A source shelf",
            ReservedContainers.MainId);
        await AddFillerContainersAsync(app);
        return sourceId;
    }
}
