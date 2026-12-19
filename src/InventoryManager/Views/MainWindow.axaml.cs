using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Converters;
using InventoryManager.Services;
using InventoryManager.ViewModels;

namespace InventoryManager.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _autoScrollTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(50),
    };

    private InventoryNodeViewModel? _dragSource;
    private Point _dragStartPoint;
    private bool _dragInProgress;
    private InventoryNodeViewModel? _dropTarget;
    private InventoryNodeViewModel? _effectiveDropTarget;
    private Point _lastDragPosition;
    private bool _dragOverTree;
    private bool _dragPayloadMatches;
    private bool _autoScrollHitTestQueued;
    private double _autoScrollSpeed;

    public MainWindow()
    {
        InitializeComponent();

        // A ContextMenu is not part of the visual tree, so it does not inherit
        // the window's DataContext on all platforms. Hand it the same view model
        // explicitly; the menu's commands stay the view model's commands.
        DataContextChanged += (_, _) => SyncContextMenuDataContext();

        DragDrop.SetAllowDrop(InventoryTree, true);
        InventoryTree.AddHandler(
            InputElement.PointerPressedEvent,
            OnPointerPressed,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        InventoryTree.AddHandler(
            InputElement.PointerMovedEvent,
            OnPointerMoved,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        InventoryTree.AddHandler(
            InputElement.PointerReleasedEvent,
            OnPointerReleased,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        DragDrop.AddDragOverHandler(InventoryTree, OnDragOver);
        DragDrop.AddDragLeaveHandler(InventoryTree, OnDragLeave);
        DragDrop.AddDropHandler(InventoryTree, OnDrop);

        // Ctrl+wheel zoom belongs to the pane under the pointer. Tunneling
        // handlers run before the pane's own scroll viewer can consume the
        // wheel event, so the shortcut wins.
        TreePane.AddHandler(
            InputElement.PointerWheelChangedEvent,
            OnTreePointerWheelChanged,
            RoutingStrategies.Tunnel);
        DetailPaneHost.AddHandler(
            InputElement.PointerWheelChangedEvent,
            OnDetailPointerWheelChanged,
            RoutingStrategies.Tunnel);

        // Ctrl+Plus/Minus/0 targets the focused pane, falling back to the tree.
        AddHandler(
            InputElement.KeyDownEvent,
            OnWindowKeyDown,
            RoutingStrategies.Tunnel);

        _autoScrollTimer.Tick += OnAutoScrollTick;
    }

    public void AttachIconGeometryCache(ProfileIconGeometryCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);

        if (Resources.TryGetValue("IconKeyConverter", out object? resource) &&
            resource is IconKeyConverter converter)
        {
            converter.GeometryCache = cache;
        }

        if (Resources.TryGetValue("PluralIconKeyConverter", out object? pluralResource) &&
            pluralResource is PluralIconKeyConverter pluralConverter)
        {
            pluralConverter.GeometryCache = cache;
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        if (DataContext is MainWindowViewModel viewModel)
        {
            // The task is observed and every failure is handled inside; this
            // avoids an async-void event handler.
            _ = InitializeObservedAsync(viewModel);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        ResetDragState();
        _autoScrollTimer.Tick -= OnAutoScrollTick;

        // Stop watching the database before the process tears down. The view
        // model's Dispose is idempotent, so the service provider can dispose it
        // again on application exit.
        ViewModel?.Dispose();

        base.OnClosed(e);
    }

    private static async Task InitializeObservedAsync(MainWindowViewModel viewModel)
    {
        try
        {
            await viewModel.InitializeAsync();
        }
        catch (Exception)
        {
            // Startup normally handles its own errors; this is the last resort
            // so an unexpected fault never escapes an unobserved task.
            viewModel.ReportStartupFailure();
        }
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    /// <summary>
    /// Validates both the in-process drag payload and the tree move rules. The
    /// payload must name the current drag source; unknown or missing payloads
    /// are rejected even if a source was tracked by the window.
    /// </summary>
    public bool IsDropPayloadValid(
        IDataTransfer? data,
        InventoryNodeViewModel source,
        InventoryNodeViewModel target) =>
        TreeDragPayload.Matches(data, source) &&
        ViewModel is not null &&
        MainWindowViewModel.CanMoveNode(source, target);

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(InventoryTree).Properties.IsLeftButtonPressed)
        {
            return;
        }

        ResetDragState();

        InventoryNodeViewModel? node = FindNode(e.Source);
        if (node is null || !node.CanDrag || IsInteractiveSource(e.Source))
        {
            return;
        }

        _dragSource = node;
        _dragStartPoint = e.GetPosition(InventoryTree);
    }

    private async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragSource is null || _dragInProgress)
        {
            return;
        }

        if (!e.GetCurrentPoint(InventoryTree).Properties.IsLeftButtonPressed)
        {
            ResetDragState();
            return;
        }

        Point point = e.GetPosition(InventoryTree);
        double dx = point.X - _dragStartPoint.X;
        double dy = point.Y - _dragStartPoint.Y;

        if ((dx * dx) + (dy * dy) < 16)
        {
            return;
        }

        InventoryNodeViewModel source = _dragSource;
        _dragInProgress = true;

        try
        {
            DataTransfer data = TreeDragPayload.Create(source);
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        catch (Exception)
        {
            // A platform without a drag source, or a view-model failure, must
            // not escape a pointer event.
        }
        finally
        {
            ResetDragState();
        }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragInProgress)
        {
            ResetDragState();
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        _lastDragPosition = e.GetPosition(InventoryTree);
        _dragOverTree = true;

        // The payload cannot change during a drag, so match it once here and
        // reuse the result on every auto-scroll tick.
        _dragPayloadMatches =
            _dragSource is not null &&
            TreeDragPayload.Matches(e.DataTransfer, _dragSource);

        _effectiveDropTarget = FindNode(e.Source);
        bool valid = UpdateDropTarget(_effectiveDropTarget);

        e.DragEffects = valid ? DragDropEffects.Move : DragDropEffects.None;
        UpdateAutoScroll();
        e.Handled = true;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        _dragOverTree = false;
        _dragPayloadMatches = false;
        _effectiveDropTarget = null;
        StopAutoScroll();
        ClearDropTarget();
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        InventoryNodeViewModel? source = _dragSource;
        Point dropPosition = e.GetPosition(InventoryTree);

        // The drag is over: keep any queued auto-scroll post from re-highlighting
        // a row while MoveNodeAsync runs.
        _dragOverTree = false;

        try
        {
            StopAutoScroll();
            ClearDropTarget();
            e.Handled = true;

            if (source is null || !TreeDragPayload.Matches(e.DataTransfer, source))
            {
                return;
            }

            // The drop target is authoritative: ask the tree what is actually
            // under the pointer at drop time. Layout may have moved since the
            // last tick, so force it to run before hit-testing. Empty space and
            // the scrollbar yield no node and cancel the move instead of
            // reviving a stale highlighted row.
            UpdateLayout();
            InventoryNodeViewModel? target = FindNode(InventoryTree.InputHitTest(dropPosition));
            _effectiveDropTarget = target;

            if (target is null)
            {
                return;
            }

            if (ViewModel is { } viewModel)
            {
                await viewModel.MoveNodeAsync(source, target);
            }
        }
        catch (Exception)
        {
            // MoveNodeAsync reports expected service failures through its own
            // RunAsync error handling. This only prevents an event-handler leak.
        }
        finally
        {
            ResetDragState();
        }
    }

    private bool UpdateDropTarget(InventoryNodeViewModel? target)
    {
        bool valid =
            _dragPayloadMatches &&
            _dragSource is not null &&
            target is not null &&
            ViewModel is not null &&
            MainWindowViewModel.CanMoveNode(_dragSource, target);

        if (valid && target is not null)
        {
            SetDropTarget(target);
            return true;
        }

        ClearDropTarget();
        return false;
    }

    private static InventoryNodeViewModel? FindNode(object? eventSource)
    {
        if (eventSource is not Visual visual)
        {
            return null;
        }

        return visual.GetSelfAndVisualAncestors()
            .OfType<TreeViewItem>()
            .Select(item => item.DataContext as InventoryNodeViewModel)
            .FirstOrDefault(node => node is { IsPlaceholder: false });
    }

    private static bool IsInteractiveSource(object? eventSource)
    {
        if (eventSource is not Visual visual)
        {
            return false;
        }

        return visual.GetSelfAndVisualAncestors()
            .Any(control => control is Button or ToggleButton or ScrollBar);
    }

    private void SetDropTarget(InventoryNodeViewModel target)
    {
        if (ReferenceEquals(_dropTarget, target))
        {
            return;
        }

        ClearDropTarget();
        _dropTarget = target;
        target.IsDropTarget = true;
    }

    private void ClearDropTarget()
    {
        if (_dropTarget is not null)
        {
            _dropTarget.IsDropTarget = false;
            _dropTarget = null;
        }
    }

    private void ResetDragState()
    {
        _dragOverTree = false;
        _dragPayloadMatches = false;
        _effectiveDropTarget = null;
        StopAutoScroll();
        ClearDropTarget();
        _dragSource = null;
        _dragInProgress = false;
    }

    private void OnTreePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.Delta.Y > 0)
        {
            viewModel.TreeZoomInCommand.Execute(null);
        }
        else if (e.Delta.Y < 0)
        {
            viewModel.TreeZoomOutCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void OnDetailPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.Delta.Y > 0)
        {
            viewModel.DetailZoomInCommand.Execute(null);
        }
        else if (e.Delta.Y < 0)
        {
            viewModel.DetailZoomOutCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || ViewModel is not { } viewModel)
        {
            return;
        }

        bool isZoomIn = e.Key is Key.OemPlus or Key.Add;
        bool isZoomOut = e.Key is Key.OemMinus or Key.Subtract;
        bool isReset = e.Key is Key.D0 or Key.NumPad0;

        if (!isZoomIn && !isZoomOut && !isReset)
        {
            return;
        }

        bool detailHasFocus =
            FocusManager?.GetFocusedElement() is Visual focused &&
            DetailPaneHost.IsVisualAncestorOf(focused);

        if (detailHasFocus)
        {
            if (isZoomIn)
            {
                viewModel.DetailZoomInCommand.Execute(null);
            }
            else if (isZoomOut)
            {
                viewModel.DetailZoomOutCommand.Execute(null);
            }
            else
            {
                viewModel.DetailZoomResetCommand.Execute(null);
            }
        }
        else
        {
            // Focus outside both panes belongs to the tree pane.
            if (isZoomIn)
            {
                viewModel.TreeZoomInCommand.Execute(null);
            }
            else if (isZoomOut)
            {
                viewModel.TreeZoomOutCommand.Execute(null);
            }
            else
            {
                viewModel.TreeZoomResetCommand.Execute(null);
            }
        }

        e.Handled = true;
    }

    private void UpdateAutoScroll()
    {
        if (!_dragOverTree || _dragSource is null)
        {
            StopAutoScroll();
            return;
        }

        ScrollViewer? scrollViewer = FindTreeScrollViewer();

        if (scrollViewer is null)
        {
            StopAutoScroll();
            return;
        }

        Point? point = InventoryTree.TranslatePoint(_lastDragPosition, scrollViewer);

        if (point is null)
        {
            StopAutoScroll();
            return;
        }

        double viewportHeight = scrollViewer.Viewport.Height;
        double viewportWidth = scrollViewer.Viewport.Width;
        double y = point.Value.Y;

        // The scrollbar lives to the right of the viewport; the pane header is
        // outside the tree entirely. Neither should start an auto-scroll.
        if (point.Value.X < 0 || point.Value.X > viewportWidth)
        {
            StopAutoScroll();
            return;
        }

        const double edgeZone = 40.0;
        const double minSpeed = 2.0;
        const double maxSpeed = 8.0;

        if (y < edgeZone)
        {
            double fraction = 1.0 - (y / edgeZone);
            _autoScrollSpeed = -(minSpeed + ((maxSpeed - minSpeed) * fraction));
            StartAutoScroll();
        }
        else if (y > viewportHeight - edgeZone)
        {
            double fraction = (y - (viewportHeight - edgeZone)) / edgeZone;
            _autoScrollSpeed = minSpeed + ((maxSpeed - minSpeed) * fraction);
            StartAutoScroll();
        }
        else
        {
            StopAutoScroll();
        }
    }

    private void OnAutoScrollTick(object? sender, EventArgs e)
    {
        try
        {
            if (!_dragOverTree || _dragSource is null)
            {
                StopAutoScroll();
                return;
            }

            ScrollViewer? scrollViewer = FindTreeScrollViewer();

            if (scrollViewer is null)
            {
                StopAutoScroll();
                return;
            }

            double currentY = scrollViewer.Offset.Y;
            double maxY = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
            double newY = Math.Clamp(currentY + _autoScrollSpeed, 0, maxY);

            if (Math.Abs(newY - currentY) < 0.5)
            {
                // Clamped at the top or bottom: stop so the tree never overscrolls
                // or jitters. The next drag-over re-evaluates the position.
                StopAutoScroll();
                return;
            }

            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, newY);

            // Setting the offset schedules an arrange pass. The hit test must run
            // after it, otherwise it would still see the pre-scroll layout and
            // the highlight would lag a tick, especially at the final clamp.
            QueueAutoScrollHitTest();
        }
        catch (Exception)
        {
            // A timer tick must never reach the UI thread as an unhandled
            // exception. Stopping is the safe recovery; the next drag-over
            // restarts auto-scroll if the pointer is still in an edge zone.
            StopAutoScroll();
        }
    }

    private void QueueAutoScrollHitTest()
    {
        if (_autoScrollHitTestQueued)
        {
            return;
        }

        _autoScrollHitTestQueued = true;

        Dispatcher.UIThread.Post(
            () =>
            {
                _autoScrollHitTestQueued = false;

                try
                {
                    if (!_dragOverTree || _dragSource is null)
                    {
                        return;
                    }

                    // Force the arrange pass the offset change scheduled, then
                    // ask the tree which row now sits under the pointer.
                    UpdateLayout();
                    RefreshDropTargetFromPointer(_lastDragPosition);
                }
                catch (Exception)
                {
                    // A failed post-layout hit test must not escape to the
                    // dispatcher. Stopping is the safe recovery.
                    StopAutoScroll();
                }
            },
            DispatcherPriority.Render);
    }

    private void RefreshDropTargetFromPointer(Point treePoint)
    {
        InventoryNodeViewModel? target = FindNode(InventoryTree.InputHitTest(treePoint));
        _effectiveDropTarget = target;
        UpdateDropTarget(target);
    }

    private ScrollViewer? FindTreeScrollViewer() =>
        InventoryTree.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();

    private void StartAutoScroll()
    {
        if (!_autoScrollTimer.IsEnabled)
        {
            _autoScrollTimer.Start();
        }
    }

    private void StopAutoScroll()
    {
        _autoScrollTimer.Stop();
        _autoScrollSpeed = 0;
    }

    private void SyncContextMenuDataContext()
    {
        if (InventoryTree.ContextMenu is { } menu)
        {
            menu.DataContext = DataContext;
        }
    }
}
