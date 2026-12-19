using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Services;
using InventoryManager.ViewModels;
using InventoryManager.Views;
using Xunit;

namespace InventoryManager.Tests.Support;

/// <summary>
/// A real <see cref="MainWindow"/> hosted by the headless platform. Tests drive
/// expansion, selection, and drag/drop target events through the controls, and
/// use dispatcher/layout pumping instead of sleeping.
/// </summary>
public sealed class HeadlessMainWindow : IAsyncDisposable
{
    private Point? _dragOrigin;
    private InventoryNodeViewModel? _dragSource;

    private HeadlessMainWindow(MainWindow window, TreeView tree)
    {
        Window = window;
        Tree = tree;
    }

    public MainWindow Window { get; }

    public TreeView Tree { get; }

    public static async Task<HeadlessMainWindow> ShowAsync(TestApp app)
    {
        MainWindow window = new() { DataContext = app.ViewModel };
        window.Show();

        TreeView tree = window.GetVisualDescendants().OfType<TreeView>().Single();
        HeadlessMainWindow harness = new(window, tree);
        await harness.PumpAsync();
        return harness;
    }

    /// <summary>
    /// Runs queued dispatcher work and forces a layout pass, which is what
    /// realizes tree containers after a model change.
    /// </summary>
    public Task PumpAsync()
    {
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        return Task.CompletedTask;
    }

    public static DataTransfer CreateDragData(InventoryNodeViewModel source) =>
        TreeDragPayload.Create(source);

    public bool IsDropPayloadValid(
        DataTransfer data,
        InventoryNodeViewModel source,
        InventoryNodeViewModel target) =>
        Window.IsDropPayloadValid(data, source, target);

    public TreeViewItem FindItem(InventoryNodeViewModel node) =>
        FindItem((ItemsControl)Tree, node)
        ?? throw new InvalidOperationException(
            $"No realized TreeViewItem for '{node.Name}' ({node.Id}).");

    /// <summary>A toolbar or pane button addressed by its accessible name.</summary>
    public Button FindButton(string accessibleName) =>
        Window.GetVisualDescendants()
            .OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == accessibleName);

    /// <summary>Clicks a realized button through real pointer input.</summary>
    public void Click(Button button)
    {
        Point center = button.TranslatePoint(
                           new Point(button.Bounds.Width / 2, button.Bounds.Height / 2),
                           Window)
                       ?? throw new InvalidOperationException("The button is not in the window.");

        Window.MouseMove(center, RawInputModifiers.None);
        Window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        Window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
    }

    /// <summary>The percentage text beside the zoom-out button of a zoom bar.</summary>
    public TextBlock FindZoomPercentage(string zoomOutButtonName)
    {
        Button zoomOut = FindButton(zoomOutButtonName);
        StackPanel bar = zoomOut.Parent as StackPanel
            ?? throw new InvalidOperationException("The zoom button is not in a zoom bar.");

        return bar.Children.OfType<TextBlock>().Single();
    }

    /// <summary>The tree's own scrolling viewport, used by drag auto-scroll.</summary>
    public ScrollViewer TreeScrollViewer =>
        Tree.GetVisualDescendants().OfType<ScrollViewer>().First();

    /// <summary>The layout transform inside a realised tree row.</summary>
    public LayoutTransformControl FindRowLayoutTransform(InventoryNodeViewModel node) =>
        FindItem(node).GetVisualDescendants()
            .OfType<LayoutTransformControl>()
            .Single();

    /// <summary>The layout transform that scales the details pane's content.</summary>
    public LayoutTransformControl FindDetailLayoutTransform()
    {
        ScrollViewer detailPane = Window.FindControl<ScrollViewer>("DetailPane")
            ?? throw new InvalidOperationException("The detail pane is missing.");

        return detailPane.GetVisualDescendants().OfType<LayoutTransformControl>().Single();
    }

    /// <summary>
    /// A window point inside the tree's top or bottom 40 px edge zone that is
    /// verified by an actual hit test to be over a realised, non-placeholder
    /// row. At 200% zoom the horizontal scrollbar overlays the bottom of the
    /// viewport, so row geometry alone is not enough: candidate points are
    /// walked outward from the inner edge of the zone until a row is hit.
    /// </summary>
    public (Point Point, double RowHeight, InventoryNodeViewModel Node) FindEdgePointInsideARow(
        ScrollViewer scrollViewer,
        bool atTop,
        InventoryNodeViewModel? exclude = null)
    {
        // A freshly shown headless window has layout but may not have been
        // rendered yet, and hit testing through the scaled row content can lag
        // a render pass. Settle both and retry before declaring the zone empty.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            SettleLayoutAndRender();

            if (TryFindEdgePointInsideARow(scrollViewer, atTop, exclude) is { } result)
            {
                return result;
            }
        }

        throw new InvalidOperationException(
            "No realised tree row in the edge zone could be hit-tested. " +
            DescribeEdgeScan(scrollViewer, atTop));
    }

    private void SettleLayoutAndRender()
    {
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
    }

    private (Point Point, double RowHeight, InventoryNodeViewModel Node)?
        TryFindEdgePointInsideARow(
            ScrollViewer scrollViewer,
            bool atTop,
            InventoryNodeViewModel? exclude)
    {
        const double edgeZone = 40.0;
        double viewportHeight = scrollViewer.Viewport.Height;

        if (viewportHeight <= edgeZone)
        {
            return null;
        }

        // Start one pixel inside the recognised zone and walk outward. A point
        // over a scrollbar, a gap, or a placeholder simply falls through to the
        // next candidate.
        for (int offset = 1; offset <= (int)edgeZone; offset++)
        {
            double y = atTop ? edgeZone - offset : viewportHeight - edgeZone + offset;

            if (y <= 0 || y >= viewportHeight)
            {
                continue;
            }

            Point? point = scrollViewer.TranslatePoint(new Point(60, y), Window);

            if (point is null)
            {
                continue;
            }

            InventoryNodeViewModel? node = FindNodeUnder(point.Value);

            if (node is null || node.IsPlaceholder || ReferenceEquals(node, exclude))
            {
                continue;
            }

            double rowHeight = FindItem(node).Bounds.Height;

            if (rowHeight <= 0)
            {
                continue;
            }

            return (point.Value, rowHeight, node);
        }

        return null;
    }

    private string DescribeEdgeScan(ScrollViewer scrollViewer, bool atTop)
    {
        System.Text.StringBuilder text = new();

        text.Append($"atTop={atTop} viewport={scrollViewer.Viewport} extent={scrollViewer.Extent} ");
        text.Append($"offset={scrollViewer.Offset} scrollBounds={scrollViewer.Bounds} ");
        text.Append($"treeBounds={Tree.Bounds} windowBounds={Window.Bounds} ");
        text.Append($"enabled={Tree.IsEffectivelyEnabled} visible={Tree.IsEffectivelyVisible}");

        double viewportHeight = scrollViewer.Viewport.Height;
        List<TreeViewItem> realized = AllRealizedItems(Tree).ToList();

        for (int step = 1; step <= 40; step += 10)
        {
            double y = atTop ? 40 - step : viewportHeight - 40 + step;
            Point? point = scrollViewer.TranslatePoint(new Point(60, y), Window);

            if (point is null)
            {
                text.Append($" | y={y:0.#}: outside");
                continue;
            }

            Point? treePoint = Window.TranslatePoint(point.Value, Tree);
            object? element = treePoint is null ? null : Tree.InputHitTest(treePoint.Value);
            InventoryNodeViewModel? node = FindNodeUnder(point.Value);
            TreeViewItem? item = node is null ? null : FindItem((ItemsControl)Tree, node);

            text.Append(
                $" | y={y:0.#}: scrollPoint={point} treePoint={treePoint} " +
                $"element={(element as Visual)?.GetType().Name ?? "null"} " +
                $"elementInTree={(element is Visual visual && Tree.IsVisualAncestorOf(visual))} " +
                $"node={(node is null ? "null" : $"{node.Name},placeholder={node.IsPlaceholder}")} " +
                $"rowHeight={item?.Bounds.Height.ToString("0.#") ?? "null"}");
        }

        // Is a row that geometry says sits in the zone hittable when addressed
        // through the tree instead of the scroll viewer?
        foreach (TreeViewItem candidate in realized)
        {
            if (candidate.DataContext is not InventoryNodeViewModel candidateNode)
            {
                continue;
            }

            Point? top = candidate.TranslatePoint(new Point(0, 0), Tree);
            Point? bottom = candidate.TranslatePoint(
                new Point(candidate.Bounds.Width, candidate.Bounds.Height),
                Tree);

            if (top is null || bottom is null)
            {
                continue;
            }

            double middle = (top.Value.Y + bottom.Value.Y) / 2;

            if (middle < 560 || middle > 620)
            {
                continue;
            }

            Point? treeWindowPoint = Tree.TranslatePoint(new Point(60, middle), Window);
            Point? treePoint = treeWindowPoint is null
                ? null
                : Window.TranslatePoint(treeWindowPoint.Value, Tree);
            object? hit = treePoint is null ? null : Tree.InputHitTest(treePoint.Value);
            InventoryNodeViewModel? hitNode = treeWindowPoint is null
                ? null
                : FindNodeUnder(treeWindowPoint.Value);

            text.Append(
                $" | midRow={candidateNode.Name} middle={middle:0.#} window={treeWindowPoint} " +
                $"hit={(hit as Visual)?.GetType().Name ?? "null"} node={hitNode?.Name ?? "null"}");
            break;
        }

        text.Append($" | realized={realized.Count}");

        TreeViewItem? firstRow = realized.FirstOrDefault(
            row => row.DataContext is InventoryNodeViewModel);
        LayoutTransformControl? rowTransform = firstRow?
            .GetVisualDescendants()
            .OfType<LayoutTransformControl>()
            .FirstOrDefault();
        ScrollContentPresenter? presenter = scrollViewer.GetVisualDescendants()
            .OfType<ScrollContentPresenter>()
            .FirstOrDefault();
        ItemsPresenter? itemsPresenter = Tree.GetVisualDescendants()
            .OfType<ItemsPresenter>()
            .FirstOrDefault();

        text.Append(
            $" | vmZoom={(Tree.DataContext as MainWindowViewModel)?.TreeZoom} " +
            $"rowScale={(rowTransform?.LayoutTransform as ScaleTransform)?.ScaleX} " +
            $"presenter={(presenter is null ? "null" : $"offset={presenter.Offset} bounds={presenter.Bounds} child={presenter.Child?.GetType().Name}:{presenter.Child?.Bounds}")} " +
            $"itemsPresenter={itemsPresenter?.Bounds}");

        foreach (TreeViewItem item in realized.Take(3).Concat(realized.TakeLast(3)))
        {
            Point? top = item.TranslatePoint(new Point(0, 0), Tree);
            Point? bottom = item.TranslatePoint(
                new Point(item.Bounds.Width, item.Bounds.Height),
                Tree);

            text.Append(
                $" | item={(item.DataContext as InventoryNodeViewModel)?.Name} " +
                $"bounds={item.Bounds} top={top} bottom={bottom}");
        }

        return text.ToString();
    }

    private static IEnumerable<TreeViewItem> AllRealizedItems(ItemsControl parent)
    {
        foreach (TreeViewItem item in parent.GetRealizedContainers().OfType<TreeViewItem>())
        {
            yield return item;

            foreach (TreeViewItem child in AllRealizedItems(item))
            {
                yield return child;
            }
        }
    }

    /// <summary>
    /// Raises only the Drop raw event at a point, with no preceding drag-over.
    /// Reproduces a drop whose target must be re-hit-tested rather than taken
    /// from the last highlighted row.
    /// </summary>
    public void RaiseDropAt(Point windowPoint)
    {
        if (_dragSource is null)
        {
            throw new InvalidOperationException("Begin a drag before raising drag events.");
        }

        Window.DragDrop(
            windowPoint,
            RawDragEventType.Drop,
            TreeDragPayload.Create(_dragSource),
            DragDropEffects.Move,
            RawInputModifiers.None);
    }

    /// <summary>Maps a point in the tree's coordinates to window coordinates.</summary>
    public Point TreePoint(double x, double y) =>
        Tree.TranslatePoint(new Point(x, y), Window)
        ?? throw new InvalidOperationException("The tree is not in the window.");

    /// <summary>
    /// Raises a drag-target event at an arbitrary window point, so a test can
    /// hold the pointer near the tree's edge instead of over a row's centre.
    /// </summary>
    public void RaiseDragAt(Point windowPoint, RawDragEventType eventType)
    {
        if (_dragSource is null)
        {
            throw new InvalidOperationException("Begin a drag before raising drag events.");
        }

        RaiseDragAt(windowPoint, eventType, TreeDragPayload.Create(_dragSource));
    }

    private void RaiseDragAt(Point windowPoint, RawDragEventType eventType, IDataTransfer data)
    {
        if (eventType != RawDragEventType.DragLeave)
        {
            Window.DragDrop(
                windowPoint,
                RawDragEventType.DragEnter,
                data,
                DragDropEffects.Move,
                RawInputModifiers.None);
        }

        Window.DragDrop(windowPoint, eventType, data, DragDropEffects.Move, RawInputModifiers.None);
    }

    /// <summary>The node whose row currently sits under a window point.</summary>
    public InventoryNodeViewModel? FindNodeUnder(Point windowPoint)
    {
        Point treePoint = Window.TranslatePoint(windowPoint, Tree)
            ?? throw new InvalidOperationException("The tree is not in the window.");

        for (Visual? visual = Tree.InputHitTest(treePoint) as Visual;
             visual is not null;
             visual = visual.GetVisualParent())
        {
            if (visual.DataContext is InventoryNodeViewModel node)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>
    /// Waits for the tree to scroll to at least <paramref name="minimumOffset"/>,
    /// driven by the window's real auto-scroll timer and the dispatcher.
    /// </summary>
    public Task WaitForScrollOffsetAsync(
        ScrollViewer scrollViewer,
        double minimumOffset,
        TimeSpan timeout) =>
        WaitForScrollAsync(scrollViewer, offset => offset >= minimumOffset, timeout);

    /// <summary>Waits for the tree to scroll back to at most <paramref name="maximumOffset"/>.</summary>
    public Task WaitForScrollOffsetBelowAsync(
        ScrollViewer scrollViewer,
        double maximumOffset,
        TimeSpan timeout) =>
        WaitForScrollAsync(scrollViewer, offset => offset <= maximumOffset, timeout);

    private async Task WaitForScrollAsync(
        ScrollViewer scrollViewer,
        Func<double, bool> isReached,
        TimeSpan timeout)
    {
        if (isReached(scrollViewer.Offset.Y))
        {
            return;
        }

        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        void Handler(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == ScrollViewer.OffsetProperty && isReached(scrollViewer.Offset.Y))
            {
                reached.TrySetResult();
            }
        }

        scrollViewer.PropertyChanged += Handler;

        try
        {
            await reached.Task.WaitAsync(timeout);
        }
        finally
        {
            scrollViewer.PropertyChanged -= Handler;
        }
    }

    /// <summary>
    /// Fails if the tree scrolls again within <paramref name="window"/>. Used to
    /// prove a stopped auto-scroll timer no longer moves the viewport.
    /// </summary>
    public async Task ExpectNoScrollAsync(ScrollViewer scrollViewer, TimeSpan window)
    {
        TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        void Handler(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == ScrollViewer.OffsetProperty)
            {
                changed.TrySetResult();
            }
        }

        scrollViewer.PropertyChanged += Handler;

        try
        {
            await Task.WhenAny(changed.Task, Task.Delay(window));
            Assert.False(changed.Task.IsCompleted, "The tree kept scrolling.");
        }
        finally
        {
            scrollViewer.PropertyChanged -= Handler;
        }
    }

    public static ToggleButton FindExpandChevron(TreeViewItem item)
    {
        item.ApplyTemplate();

        return item.GetVisualDescendants()
            .OfType<ToggleButton>()
            .SingleOrDefault(button =>
                button.Name == "PART_ExpandCollapseChevron" &&
                ReferenceEquals(button.TemplatedParent, item))
            ?? throw new InvalidOperationException(
                "The TreeViewItem has no PART_ExpandCollapseChevron. Is the Fluent theme loaded?");
    }

    /// <summary>Expands through the realized control, then waits for the lazy load.</summary>
    public async Task ExpandAsync(InventoryNodeViewModel node)
    {
        TreeViewItem item = FindItem(node);
        item.IsExpanded = true;
        await PumpAsync();

        await TestApp.WaitForPropertyAsync(
            node,
            nameof(InventoryNodeViewModel.HasLoadedChildren),
            () => node.HasLoadedChildren);

        await PumpAsync();
    }

    public Border FindNodeBorder(InventoryNodeViewModel node) =>
        FindItem(node).GetVisualDescendants()
            .OfType<Border>()
            .First(candidate => candidate.Classes.Contains("node"));

    /// <summary>
    /// Starts a drag by pressing the node's row. The headless platform cannot
    /// carry out a platform drag-source operation, so tests press the row (which
    /// is the real drag-start handler) and then raise the drag-target events.
    /// </summary>
    public void BeginDrag(InventoryNodeViewModel node)
    {
        Point center = RowCenter(FindItem(node));
        Window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        _dragOrigin = center;
        _dragSource = node;
    }

    /// <summary>
    /// Raises the raw drag-target event a platform would send while the pointer
    /// is over <paramref name="target"/>. DragEnter is sent first so the drag
    /// engine has a current target, except for DragLeave.
    /// </summary>
    public void RaiseDrag(InventoryNodeViewModel target, RawDragEventType eventType)
    {
        if (_dragSource is null)
        {
            throw new InvalidOperationException("Begin a drag before raising drag events.");
        }

        RaiseDrag(target, eventType, TreeDragPayload.Create(_dragSource));
    }

    public void RaiseDrag(
        InventoryNodeViewModel target,
        RawDragEventType eventType,
        IDataTransfer data)
    {
        Point point = RowCenter(FindItem(target));

        if (eventType != RawDragEventType.DragLeave)
        {
            Window.DragDrop(
                point,
                RawDragEventType.DragEnter,
                data,
                DragDropEffects.Move,
                RawInputModifiers.None);
        }

        Window.DragDrop(point, eventType, data, DragDropEffects.Move, RawInputModifiers.None);
    }

    public void EndDrag()
    {
        if (_dragOrigin is Point point)
        {
            Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            _dragOrigin = null;
        }

        _dragSource = null;
    }

    /// <summary>
    /// A window point inside the row's content header, to the right of the
    /// expand/collapse chevron. Safe for selection, drag starts, and context
    /// menus even on deep rows, where a fixed x offset could land on the
    /// widened 24 px chevron hit box.
    /// </summary>
    public Point FindRowHeaderPoint(InventoryNodeViewModel node) => RowCenter(FindItem(node));

    private Point RowCenter(TreeViewItem item)
    {
        // Bounds includes the expanded children; click the header row, not the
        // middle of the whole subtree. Anchor inside PART_HeaderPresenter so
        // the point stays to the right of the chevron at any nesting depth.
        item.ApplyTemplate();

        ContentPresenter? header = item.GetVisualDescendants()
            .OfType<ContentPresenter>()
            .FirstOrDefault(presenter =>
                presenter.Name == "PART_HeaderPresenter" &&
                ReferenceEquals(presenter.TemplatedParent, item));

        if (header is { Bounds.Width: > 0, Bounds.Height: > 0 })
        {
            return header.TranslatePoint(
                       new Point(
                           Math.Min(80, header.Bounds.Width / 2),
                           Math.Min(8, header.Bounds.Height / 2)),
                       Window)
                   ?? throw new InvalidOperationException("The tree row is not in the window.");
        }

        return item.TranslatePoint(
                   new Point(Math.Min(80, item.Bounds.Width / 2), Math.Min(8, item.Bounds.Height / 2)),
                   Window)
               ?? throw new InvalidOperationException("The TreeViewItem is not in the window.");
    }

    public async Task SelectAsync(TestApp app, InventoryNodeViewModel node, string expectedName)
    {
        // Click the row rather than assigning TreeView.SelectedItem, so selection
        // follows the same container-to-tree path a user takes.
        TreeViewItem item = FindItem(node);
        Point center = RowCenter(item);

        Window.MouseMove(center, RawInputModifiers.None);
        Window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        Window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);

        await PumpAsync();
        await app.WaitForSelectionAsync(expectedName);
        await PumpAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        await PumpAsync();
    }

    private static TreeViewItem? FindItem(ItemsControl parent, InventoryNodeViewModel node)
    {
        foreach (TreeViewItem item in parent.GetRealizedContainers().OfType<TreeViewItem>())
        {
            if (ReferenceEquals(item.Header, node) || ReferenceEquals(item.DataContext, node))
            {
                return item;
            }

            if (item.IsExpanded && FindItem(item, node) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
