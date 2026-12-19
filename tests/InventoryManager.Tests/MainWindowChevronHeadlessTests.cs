using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using InventoryManager.Core.Domain;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;
using ShapesPath = Avalonia.Controls.Shapes.Path;

namespace InventoryManager.Tests;

/// <summary>
/// The real tree's container context menu and the widened chevron hit box. The
/// menu acts on the row right-clicked, and the 24 px chevron must stay fully
/// clickable without shifting the header or growing the row.
/// </summary>
[Collection("Headless UI tests")]
public sealed class MainWindowChevronHeadlessTests
{
    [AvaloniaFact]
    public async Task ContextMenu_ExpansionItemsFollowTheSelectedContainer()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid box = await app.Database.AddContainerAsync("Box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Box child", box);
        Guid crate = await app.Database.AddContainerAsync("Crate", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Crate child", crate);
        Guid empty = await app.Database.AddContainerAsync("Empty", ReservedContainers.MainId);
        Guid item = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);

        InventoryNodeViewModel boxNode = app.FindNode(box)!;
        InventoryNodeViewModel crateNode = app.FindNode(crate)!;
        InventoryNodeViewModel emptyNode = app.FindNode(empty)!;
        InventoryNodeViewModel itemNode = app.FindNode(item)!;

        // A collapsed container with children offers only Expand.
        ContextMenu menu = await OpenContextMenuAsync(harness, boxNode);
        MenuItem expand = FindMenuItem(menu, "Expand");
        MenuItem collapse = FindMenuItem(menu, "Collapse");
        MenuItem expandAll = FindMenuItem(menu, "Expand all");
        MenuItem collapseAll = FindMenuItem(menu, "Collapse all");

        Assert.Same(app.ViewModel.ExpandSelectedCommand, expand.Command);
        Assert.Same(app.ViewModel.CollapseSelectedCommand, collapse.Command);
        Assert.Same(app.ViewModel.ExpandAllCommand, expandAll.Command);
        Assert.Same(app.ViewModel.CollapseAllCommand, collapseAll.Command);

        Assert.Same(boxNode, app.ViewModel.SelectedNode);
        Assert.Same(boxNode, harness.Tree.SelectedItem);
        Assert.True(expand.IsVisible);
        Assert.False(collapse.IsVisible);
        Assert.True(expandAll.IsVisible);
        Assert.True(collapseAll.IsVisible);

        // An expanded container swaps the visible item without changing the rest.
        await harness.ExpandAsync(crateNode);
        menu = await OpenContextMenuAsync(harness, crateNode);

        Assert.Same(crateNode, app.ViewModel.SelectedNode);
        Assert.Same(crateNode, harness.Tree.SelectedItem);
        Assert.False(FindMenuItem(menu, "Expand").IsVisible);
        Assert.True(FindMenuItem(menu, "Collapse").IsVisible);
        Assert.True(FindMenuItem(menu, "Expand all").IsVisible);

        // A leaf offers neither single-node item, and no bulk command either.
        menu = await OpenContextMenuAsync(harness, itemNode);

        Assert.Same(itemNode, app.ViewModel.SelectedNode);
        Assert.Same(itemNode, harness.Tree.SelectedItem);
        Assert.False(FindMenuItem(menu, "Expand").IsVisible);
        Assert.False(FindMenuItem(menu, "Collapse").IsVisible);
        Assert.False(FindMenuItem(menu, "Expand all").IsVisible);
        Assert.False(FindMenuItem(menu, "Collapse all").IsVisible);

        // An empty container is still a container for the bulk commands, but has
        // no chevron state to offer.
        menu = await OpenContextMenuAsync(harness, emptyNode);

        Assert.Same(emptyNode, app.ViewModel.SelectedNode);
        Assert.False(FindMenuItem(menu, "Expand").IsVisible);
        Assert.False(FindMenuItem(menu, "Collapse").IsVisible);
        Assert.True(FindMenuItem(menu, "Expand all").IsVisible);
        Assert.True(FindMenuItem(menu, "Collapse all").IsVisible);
    }

    [AvaloniaFact]
    public async Task MenuExpansionCommands_ActOnlyOnTheTargetAndUpdateTheNextMenu()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid top = await app.Database.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid middle = await app.Database.AddContainerAsync("Middle", top);
        await app.Database.AddItemAsync("Beans", middle);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);

        InventoryNodeViewModel topNode = app.FindNode(top)!;
        await harness.ExpandAsync(topNode);
        InventoryNodeViewModel middleNode = app.FindNode(middle)!;
        await harness.ExpandAsync(middleNode);
        await harness.PumpAsync();

        ContextMenu menu = await OpenContextMenuAsync(harness, topNode);
        MenuItem collapse = FindMenuItem(menu, "Collapse");
        Assert.True(collapse.IsVisible);
        Assert.True(collapse.Command!.CanExecute(collapse.CommandParameter));

        collapse.Command.Execute(collapse.CommandParameter);
        await harness.PumpAsync();

        Assert.False(topNode.IsExpanded);
        Assert.True(middleNode.IsExpanded);
        Assert.False(FindMenuItem(menu, "Collapse").IsVisible);
        Assert.True(FindMenuItem(menu, "Expand").IsVisible);

        // Reopening the menu on the same row shows the other command.
        menu = await OpenContextMenuAsync(harness, topNode);
        MenuItem expand = FindMenuItem(menu, "Expand");
        Assert.True(expand.IsVisible);
        Assert.False(FindMenuItem(menu, "Collapse").IsVisible);

        expand.Command!.Execute(expand.CommandParameter);
        await harness.PumpAsync();

        Assert.True(topNode.IsExpanded);
        Assert.True(middleNode.IsExpanded);
        Assert.False(FindMenuItem(menu, "Expand").IsVisible);
        Assert.True(FindMenuItem(menu, "Collapse").IsVisible);
    }

    [AvaloniaFact]
    public async Task SwitchingDatabases_ClearsTheFlagsAndHidesBothExpansionMenuItems()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid box = await app.Database.AddContainerAsync("Box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Child", box);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);

        ContextMenu menu = await OpenContextMenuAsync(harness, app.FindNode(box)!);
        Assert.True(app.ViewModel.CanExpandSelectedNode);
        Assert.True(FindMenuItem(menu, "Expand").IsVisible);
        Assert.False(FindMenuItem(menu, "Collapse").IsVisible);

        app.Files.SaveDatabasePath = Path.Combine(app.Database.Directory, "switched.db");
        await app.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);
        await harness.PumpAsync();

        Assert.True(app.ViewModel.HasDatabase);
        Assert.Null(app.ViewModel.SelectedNode);
        Assert.False(app.ViewModel.CanExpandSelectedNode);
        Assert.False(app.ViewModel.CanCollapseSelectedNode);
        Assert.False(app.ViewModel.ExpandSelectedCommand.CanExecute(null));
        Assert.False(app.ViewModel.CollapseSelectedCommand.CanExecute(null));
        Assert.False(FindMenuItem(menu, "Expand").IsVisible);
        Assert.False(FindMenuItem(menu, "Collapse").IsVisible);

        // The new database's tree still drives the menu once a node is chosen.
        InventoryNodeViewModel root = app.FindNode(ReservedContainers.RootId)!;
        menu = await OpenContextMenuAsync(harness, root);

        Assert.Same(root, app.ViewModel.SelectedNode);
        Assert.True(FindMenuItem(menu, "Collapse").IsVisible);
        Assert.False(FindMenuItem(menu, "Expand").IsVisible);
    }

    [AvaloniaFact]
    public async Task ContainerChevron_HasA24PxHitBoxAndACentredNaturalGlyphWithoutMovingTheHeader()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid box = await app.Database.AddContainerAsync("Box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Box child", box);
        Guid empty = await app.Database.AddContainerAsync("Empty", ReservedContainers.MainId);
        Guid item = await app.Database.AddItemAsync("Beans", ReservedContainers.MainId);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);
        await harness.PumpAsync();

        InventoryNodeViewModel boxNode = app.FindNode(box)!;
        TreeViewItem boxItem = harness.FindItem(boxNode);
        ToggleButton chevron = HeadlessMainWindow.FindExpandChevron(boxItem);

        Assert.True(chevron.IsVisible);
        Assert.Equal(24.0, chevron.Bounds.Width);
        Assert.Equal(24.0, chevron.Bounds.Height);

        // Collapsed: the natural glyph is tall and narrow (about 6×12), centred
        // in the 24×24 hit box by MaxWidth/MaxHeight and centre alignment.
        Size collapsedGlyph = AssertGlyphFitsAndIsCentred(FindGlyph(chevron), chevron);
        Assert.True(collapsedGlyph.Height > collapsedGlyph.Width);
        Assert.InRange(Math.Min(collapsedGlyph.Width, collapsedGlyph.Height), 5.0, 7.0);

        Panel chevronContainer = Assert.IsType<Panel>(chevron.Parent);
        Assert.Equal("PART_ExpandCollapseChevronContainer", chevronContainer.Name);
        Assert.Equal(24.0, chevronContainer.Bounds.Width);

        double containerHeaderOffset = HeaderOffset(boxItem);
        double rowHeightBefore = LayoutRootHeight(boxItem);
        Assert.True(chevron.Bounds.Height <= rowHeightBefore);

        await harness.ExpandAsync(boxNode);
        await harness.PumpAsync();

        // Expanded: the same glyph rotates to wide and short (about 12×6), still
        // centred and still bounded by the same 12 px maximum.
        Size expandedGlyph = AssertGlyphFitsAndIsCentred(FindGlyph(chevron), chevron);
        Assert.True(expandedGlyph.Width > expandedGlyph.Height);
        Assert.InRange(Math.Min(expandedGlyph.Width, expandedGlyph.Height), 5.0, 7.0);
        Assert.Equal(collapsedGlyph.Width, expandedGlyph.Height, 1);
        Assert.Equal(collapsedGlyph.Height, expandedGlyph.Width, 1);

        // Expanding adds child rows below; the header row itself must not grow.
        Assert.Equal(rowHeightBefore, LayoutRootHeight(boxItem), 1);

        // Empty rows keep the Fluent chevron slot and the same header offset as
        // a container row, so the wider widget never shifts content. Comparing
        // the rows avoids pinning the theme's exact indents.
        TreeViewItem itemItem = harness.FindItem(app.FindNode(item)!);
        ToggleButton itemChevron = HeadlessMainWindow.FindExpandChevron(itemItem);
        Assert.False(itemChevron.IsVisible);
        double leafSlot = Assert.IsType<Panel>(itemChevron.Parent).Bounds.Width;
        double leafHeaderOffset = HeaderOffset(itemItem);

        TreeViewItem emptyItem = harness.FindItem(app.FindNode(empty)!);
        ToggleButton emptyChevron = HeadlessMainWindow.FindExpandChevron(emptyItem);
        Assert.False(emptyChevron.IsVisible);
        double emptySlot = Assert.IsType<Panel>(emptyChevron.Parent).Bounds.Width;
        double emptyHeaderOffset = HeaderOffset(emptyItem);

        Assert.True(leafSlot > 0);
        Assert.Equal(leafSlot, emptySlot, 1);
        Assert.True(leafSlot < chevronContainer.Bounds.Width);
        Assert.Equal(containerHeaderOffset, leafHeaderOffset, 1);
        Assert.Equal(containerHeaderOffset, emptyHeaderOffset, 1);
        Assert.True(containerHeaderOffset > chevronContainer.Bounds.Width);
    }

    [AvaloniaFact]
    public async Task Chevron_ClickAcrossTheFull24PxHitBox_TogglesExpansion()
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid box = await app.Database.AddContainerAsync("Box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Box child", box);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);
        await harness.PumpAsync();

        InventoryNodeViewModel boxNode = app.FindNode(box)!;
        ToggleButton chevron = HeadlessMainWindow.FindExpandChevron(harness.FindItem(boxNode));
        Assert.False(boxNode.IsExpanded);

        // Horizontal edges at mid height plus every corner of the 24×24 box, so
        // a clipped or mis-sized hit area shows up on either axis.
        (double X, double Y)[] points =
        [
            (1.0, 12.0),
            (23.0, 12.0),
            (1.0, 1.0),
            (23.0, 1.0),
            (1.0, 23.0),
            (23.0, 23.0),
        ];

        foreach ((double x, double y) in points)
        {
            bool wasExpanded = boxNode.IsExpanded;

            await ClickChevronAsync(harness, chevron, x, y);

            Assert.Equal(!wasExpanded, boxNode.IsExpanded);

            if (boxNode.IsExpanded)
            {
                await TestApp.WaitForPropertyAsync(
                    boxNode,
                    nameof(InventoryNodeViewModel.HasLoadedChildren),
                    () => boxNode.HasLoadedChildren);
                await harness.PumpAsync();
            }
        }

        Assert.False(boxNode.IsExpanded);
    }

    [AvaloniaTheory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public async Task Chevron_KeepsIts24PxHitBoxAndTogglesWhileZoomed(double zoom)
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid box = await app.Database.AddContainerAsync("Box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("Box child", box);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);

        InventoryNodeViewModel boxNode = app.FindNode(box)!;
        app.ViewModel.TreeZoom = zoom;
        await harness.PumpAsync();

        ToggleButton chevron = HeadlessMainWindow.FindExpandChevron(harness.FindItem(boxNode));
        Assert.Equal(24.0, chevron.Bounds.Width);
        Assert.Equal(24.0, chevron.Bounds.Height);

        // The row's zoom transform wraps the content, not the chevron, so the
        // hit box stays 24 logical pixels.
        LayoutTransformControl row = harness.FindRowLayoutTransform(boxNode);
        Assert.False(row.IsVisualAncestorOf(chevron));
        Assert.False(boxNode.IsExpanded);

        await ClickChevronAsync(harness, chevron, 23.0, 12.0);
        Assert.True(boxNode.IsExpanded);

        await TestApp.WaitForPropertyAsync(
            boxNode,
            nameof(InventoryNodeViewModel.HasLoadedChildren),
            () => boxNode.HasLoadedChildren);
    }

    private static async Task<ContextMenu> OpenContextMenuAsync(
        HeadlessMainWindow harness,
        InventoryNodeViewModel node)
    {
        ContextMenu menu = harness.Tree.ContextMenu
            ?? throw new InvalidOperationException("The tree has no context menu.");

        if (menu.IsOpen)
        {
            menu.Close();
            await harness.PumpAsync();
        }

        Point point = harness.FindRowHeaderPoint(node);

        harness.Window.MouseMove(point, RawInputModifiers.None);
        harness.Window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        harness.Window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        await harness.PumpAsync();

        Assert.True(menu.IsOpen, "A right click on a tree row should open its context menu.");
        return menu;
    }

    private static MenuItem FindMenuItem(ContextMenu menu, string header) =>
        menu.Items.OfType<MenuItem>().Single(item => (item.Header as string) == header);

    private static async Task ClickChevronAsync(
        HeadlessMainWindow harness,
        ToggleButton chevron,
        double x,
        double y)
    {
        Point point = chevron.TranslatePoint(new Point(x, y), harness.Window)
            ?? throw new InvalidOperationException("The chevron is not in the window.");

        harness.Window.MouseMove(point, RawInputModifiers.None);
        harness.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        harness.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        await harness.PumpAsync();
    }

    private static ShapesPath FindGlyph(ToggleButton chevron) =>
        Assert.Single(
            chevron.GetVisualDescendants().OfType<ShapesPath>(),
            path => path.Name == "ChevronPath");

    private static double LayoutRootHeight(TreeViewItem item) =>
        FindTemplatePart<Border>(item, "PART_LayoutRoot").Bounds.Height;

    private static double HeaderOffset(TreeViewItem item)
    {
        Grid header = FindTemplatePart<Grid>(item, "PART_Header");
        ContentPresenter presenter = FindTemplatePart<ContentPresenter>(item, "PART_HeaderPresenter");

        Point? offset = presenter.TranslatePoint(new Point(0, 0), header);

        return offset?.X
            ?? throw new InvalidOperationException("The header presenter is not in the row.");
    }

    private static Size AssertGlyphFitsAndIsCentred(ShapesPath glyph, ToggleButton chevron)
    {
        Size size = glyph.Bounds.Size;

        Assert.True(size.Width > 0);
        Assert.True(size.Height > 0);
        Assert.Equal(12.0, Math.Max(size.Width, size.Height), 1);

        Point? origin = glyph.TranslatePoint(new Point(0, 0), chevron);
        Assert.NotNull(origin);

        Assert.InRange(
            origin.Value.X + (size.Width / 2),
            (chevron.Bounds.Width / 2) - 0.5,
            (chevron.Bounds.Width / 2) + 0.5);
        Assert.InRange(
            origin.Value.Y + (size.Height / 2),
            (chevron.Bounds.Height / 2) - 0.5,
            (chevron.Bounds.Height / 2) + 0.5);

        return size;
    }

    private static T FindTemplatePart<T>(TreeViewItem item, string name)
        where T : Control =>
        item.GetVisualDescendants()
            .OfType<T>()
            .Single(part =>
                part.Name == name &&
                ReferenceEquals(part.TemplatedParent, item));
}
