using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Xunit;
using Xunit.Abstractions;

namespace InventoryManager.Tests;

/// <summary>
/// Window-level regression for the item editor: a user close while a save is in
/// flight is cancelled, and the save then closes the dialog itself.
/// </summary>
[Collection("Headless UI tests")]
public sealed class ItemEditorHeadlessTests
{
    private readonly ITestOutputHelper _output;

    public ItemEditorHeadlessTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public async Task ClosingDuringASave_IsCancelledUntilTheSaveCompletes()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        GatedItemInventoryService inventory = new(database.Inventory);
        ItemEditorViewModel editor = new(
            inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await database.Types.GetItemTypesAsync(),
            ParentOptionFactory.Build(await database.Tree.GetContainerChoicesAsync()),
            existing: null,
            ReservedContainers.UnallocatedId);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Note);
        editor.Name = "Close guard notes";
        editor.Notes = "Text";

        ItemEditorWindow window = new() { DataContext = editor };
        editor.CloseRequested += saved =>
        {
            if (window.IsVisible)
            {
                window.Close(saved);
            }
        };

        window.Show();
        window.UpdateLayout();

        Task save = editor.SaveCommand.ExecuteAsync(null);
        await inventory.Started;

        Assert.True(editor.IsSaving);

        // A user-initiated close while the save is running must be cancelled.
        window.Close();
        Assert.True(window.IsVisible);

        inventory.Release();
        await save;
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(editor.Result);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public Task ClearExpiryDateButton_IsDisabledUntilADateIsSet_ThenResetsThePicker() =>
        AssertClearButtonResetsTheDateAsync(
            "Clear expiry date",
            "Expiry date",
            editor => editor.ExpiryDate,
            (editor, date) => editor.ExpiryDate = date,
            editor => editor.HasExpiryDate);

    [AvaloniaFact]
    public Task ClearMaintenanceDateButton_IsDisabledUntilADateIsSet_ThenResetsThePicker() =>
        AssertClearButtonResetsTheDateAsync(
            "Clear maintenance date",
            "Maintenance date",
            editor => editor.MaintenanceDate,
            (editor, date) => editor.MaintenanceDate = date,
            editor => editor.HasMaintenanceDate);

    [AvaloniaFact]
    public async Task MinimumQuantityField_BindsBothWaysToTheViewModel()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        ItemEditorViewModel editor = await CreateNewItemEditorAsync(database);
        editor.MinimumQuantity = 7.5m;

        ItemEditorWindow window = new() { DataContext = editor };

        try
        {
            window.Show();
            await PumpAsync(window);

            NumericUpDown minimumField = FindByName<NumericUpDown>(window, "Minimum quantity");
            Assert.Equal(7.5m, minimumField.Value);

            minimumField.Value = 9m;
            await PumpAsync(window);

            Assert.Equal(9m, editor.MinimumQuantity);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    /// <summary>
    /// At the window's minimum width each date row must keep its DatePicker at
    /// its natural width and left-aligned with the other form fields, so the
    /// Clear button follows it to the right instead of the picker stretching
    /// across the dialog (which spread its day/month/year fields and read as
    /// centred). The two date rows must also stack, not share a line, because a
    /// half-width expiry column previously overlapped the Clear button.
    /// </summary>
    [AvaloniaFact]
    public async Task DateRows_AtMinimumWindowWidth_LeaveTheClearButtonsOutsideThePickers()
    {
        const double tolerance = 0.5;
        const double alignmentTolerance = 1.0;
        const double maximumPickerWidth = 320.0;

        await using TestDatabase database = await TestDatabase.CreateAsync();
        ItemEditorViewModel editor = await CreateNewItemEditorAsync(database);
        editor.ExpiryDate = new DateTimeOffset(2027, 5, 1, 0, 0, 0, TimeSpan.Zero);
        editor.MaintenanceDate = new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero);

        ItemEditorWindow window = new()
        {
            DataContext = editor,
            Width = 560,
            Height = 780,
        };

        try
        {
            window.Show();
            await PumpAsync(window);
            await PumpAsync(window);

            Assert.Equal(560, window.Bounds.Width, precision: 0);

            DatePicker expiryPicker = FindByName<DatePicker>(window, "Expiry date");
            Button clearExpiry = FindByName<Button>(window, "Clear expiry date");
            DatePicker maintenancePicker = FindByName<DatePicker>(window, "Maintenance date");
            Button clearMaintenance = FindByName<Button>(window, "Clear maintenance date");
            NumericUpDown quantityField = FindByName<NumericUpDown>(window, "Quantity");

            Rect expiryPickerBounds = BoundsInWindow(expiryPicker, window);
            Rect clearExpiryBounds = BoundsInWindow(clearExpiry, window);
            Rect maintenancePickerBounds = BoundsInWindow(maintenancePicker, window);
            Rect clearMaintenanceBounds = BoundsInWindow(clearMaintenance, window);
            Rect quantityFieldBounds = BoundsInWindow(quantityField, window);

            _output.WriteLine(
                $"Expiry picker={expiryPickerBounds} clear={clearExpiryBounds}; " +
                $"Maintenance picker={maintenancePickerBounds} clear={clearMaintenanceBounds}.");
            _output.WriteLine(
                $"Quantity field={quantityFieldBounds}; " +
                $"picker widths: expiry={expiryPicker.Bounds.Width}, " +
                $"maintenance={maintenancePicker.Bounds.Width}.");

            // A stretched picker spreads its day, month, and year fields across
            // the dialog. Its natural width is 296 px, so stay near that.
            Assert.True(
                expiryPicker.Bounds.Width <= maximumPickerWidth,
                $"The expiry picker is stretched; its natural width is 296 px. " +
                $"picker width={expiryPicker.Bounds.Width}, bounds={expiryPickerBounds}.");
            Assert.True(
                maintenancePicker.Bounds.Width <= maximumPickerWidth,
                $"The maintenance picker is stretched; its natural width is 296 px. " +
                $"picker width={maintenancePicker.Bounds.Width}, bounds={maintenancePickerBounds}.");

            // Left-aligned with the other form fields, not centred in the row.
            Assert.True(
                Math.Abs(expiryPickerBounds.Left - quantityFieldBounds.Left) <= alignmentTolerance,
                $"The expiry picker does not line up with the other form fields. " +
                $"picker left={expiryPickerBounds.Left}, quantity left={quantityFieldBounds.Left}.");
            Assert.True(
                Math.Abs(maintenancePickerBounds.Left - quantityFieldBounds.Left) <= alignmentTolerance,
                $"The maintenance picker does not line up with the other form fields. " +
                $"picker left={maintenancePickerBounds.Left}, quantity left={quantityFieldBounds.Left}.");

            // The picker belongs to the left half of the dialog.
            Assert.True(
                expiryPickerBounds.Left < window.Bounds.Width / 2,
                $"The expiry picker starts past the window mid-point. " +
                $"picker left={expiryPickerBounds.Left}, mid-point={window.Bounds.Width / 2}.");
            Assert.True(
                maintenancePickerBounds.Left < window.Bounds.Width / 2,
                $"The maintenance picker starts past the window mid-point. " +
                $"picker left={maintenancePickerBounds.Left}, mid-point={window.Bounds.Width / 2}.");

            Assert.True(
                expiryPickerBounds.Right <= clearExpiryBounds.Left + tolerance,
                $"Expiry picker intersects the Clear button at the minimum width. " +
                $"picker={expiryPickerBounds}, clear={clearExpiryBounds}.");
            Assert.True(
                maintenancePickerBounds.Right <= clearMaintenanceBounds.Left + tolerance,
                $"Maintenance picker intersects the Clear button at the minimum width. " +
                $"picker={maintenancePickerBounds}, clear={clearMaintenanceBounds}.");

            double expiryRowBottom = Math.Max(expiryPickerBounds.Bottom, clearExpiryBounds.Bottom);
            double maintenanceRowTop =
                Math.Min(maintenancePickerBounds.Top, clearMaintenanceBounds.Top);
            Assert.True(
                expiryRowBottom <= maintenanceRowTop + tolerance,
                $"The expiry and maintenance rows overlap vertically. " +
                $"expiry bottom={expiryRowBottom}, maintenance top={maintenanceRowTop}.");

            // Dates are set, so each Clear button must survive layout as enabled.
            Assert.True(clearExpiry.IsEnabled);
            Assert.True(clearMaintenance.IsEnabled);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    /// <summary>
    /// Drives the real window for a new item: the Clear button follows the
    /// computed enabled state, and pushing null through the two-way binding must
    /// visually reset the date picker, not just the view-model property.
    /// </summary>
    [AvaloniaFact]
    public async Task ExistingItem_ShowsItsIdInTheEditor_AndANewItemHidesIt()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        Guid itemId = await database.AddItemAsync("Id beans", ReservedContainers.UnallocatedId);
        NodeDetails details = await database.GetNodeAsync(itemId);
        ItemEditorViewModel existing = new(
            database.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await database.Types.GetItemTypesAsync(),
            ParentOptionFactory.Build(await database.Tree.GetContainerChoicesAsync()),
            details,
            ReservedContainers.UnallocatedId);

        ItemEditorWindow window = new() { DataContext = existing };
        window.Show();
        window.UpdateLayout();

        try
        {
            SelectableTextBlock idText = FindByName<SelectableTextBlock>(window, "Item ID");
            Assert.Equal(itemId.ToString("D"), idText.Text);
            Assert.True(idText.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }

        ItemEditorViewModel added = await CreateNewItemEditorAsync(database);
        ItemEditorWindow addedWindow = new() { DataContext = added };
        addedWindow.Show();
        addedWindow.UpdateLayout();

        try
        {
            SelectableTextBlock idText = FindByName<SelectableTextBlock>(addedWindow, "Item ID");
            Assert.Null(idText.Text);
            Assert.False(idText.IsEffectivelyVisible);
        }
        finally
        {
            addedWindow.Close();
        }
    }

    private static async Task AssertClearButtonResetsTheDateAsync(
        string clearButtonName,
        string datePickerName,
        Func<ItemEditorViewModel, DateTimeOffset?> getDate,
        Action<ItemEditorViewModel, DateTimeOffset?> setDate,
        Func<ItemEditorViewModel, bool> hasDate)
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        ItemEditorViewModel editor = await CreateNewItemEditorAsync(database);
        ItemEditorWindow window = new() { DataContext = editor };

        try
        {
            window.Show();
            await PumpAsync(window);

            Button clearButton = window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == clearButtonName);
            DatePicker picker = window.GetVisualDescendants()
                .OfType<DatePicker>()
                .Single(control => AutomationProperties.GetName(control) == datePickerName);

            Assert.Null(getDate(editor));
            Assert.False(hasDate(editor));
            Assert.False(clearButton.IsEnabled);
            Assert.Null(picker.SelectedDate);

            DateTimeOffset date = new(2027, 5, 1, 0, 0, 0, TimeSpan.Zero);
            setDate(editor, date);
            await PumpAsync(window);

            Assert.True(hasDate(editor));
            Assert.True(clearButton.IsEnabled);
            Assert.Equal(
                DateOnly.FromDateTime(date.DateTime),
                DateOnly.FromDateTime(picker.SelectedDate!.Value.DateTime));

            Click(window, clearButton);
            await PumpAsync(window);

            Assert.Null(getDate(editor));
            Assert.False(hasDate(editor));
            Assert.False(clearButton.IsEnabled);
            Assert.Null(picker.SelectedDate);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    private static async Task<ItemEditorViewModel> CreateNewItemEditorAsync(TestDatabase database) =>
        new(
            database.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await database.Types.GetItemTypesAsync(),
            ParentOptionFactory.Build(await database.Tree.GetContainerChoicesAsync()),
            existing: null,
            ReservedContainers.UnallocatedId);

    private static T FindByName<T>(Window window, string name)
        where T : Control =>
        window.GetVisualDescendants()
            .OfType<T>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static Rect BoundsInWindow(Visual visual, Window window)
    {
        Point topLeft = visual.TranslatePoint(new Point(0, 0), window)
            ?? throw new InvalidOperationException("The control is not in the window.");
        Point bottomRight = visual.TranslatePoint(
                               new Point(visual.Bounds.Width, visual.Bounds.Height),
                               window)
                           ?? throw new InvalidOperationException("The control is not in the window.");

        return new Rect(topLeft, bottomRight);
    }

    private static Task PumpAsync(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return Task.CompletedTask;
    }

    private static void Click(Window window, Button button)
    {
        Point center = button.TranslatePoint(
                           new Point(button.Bounds.Width / 2, button.Bounds.Height / 2),
                           window)
                       ?? throw new InvalidOperationException("The button is not in the window.");

        window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
    }

    /// <summary>
    /// Delegates every call to the real service but holds
    /// <see cref="CreateItemAsync"/> at a gate so the test can observe the editor
    /// while a save is genuinely in flight.
    /// </summary>
    private sealed class GatedItemInventoryService : IInventoryService
    {
        private readonly IInventoryService _inner;
        private readonly TaskCompletionSource<bool> _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public GatedItemInventoryService(IInventoryService inner) => _inner = inner;

        public Task Started => _started.Task;

        public void Release() => _gate.TrySetResult(true);

        public async Task<Guid> CreateItemAsync(
            CreateItemRequest request,
            CancellationToken cancellationToken = default)
        {
            _started.TrySetResult(true);
            await _gate.Task.WaitAsync(cancellationToken);
            return await _inner.CreateItemAsync(request, cancellationToken);
        }

        public Task<Guid> CreateContainerAsync(
            CreateContainerRequest request,
            CancellationToken cancellationToken = default) =>
            _inner.CreateContainerAsync(request, cancellationToken);

        public Task UpdateItemAsync(
            UpdateItemRequest request,
            CancellationToken cancellationToken = default) =>
            _inner.UpdateItemAsync(request, cancellationToken);

        public Task UpdateContainerAsync(
            UpdateContainerRequest request,
            CancellationToken cancellationToken = default) =>
            _inner.UpdateContainerAsync(request, cancellationToken);

        public Task MoveContainerAsync(
            Guid containerId,
            Guid newParentContainerId,
            CancellationToken cancellationToken = default) =>
            _inner.MoveContainerAsync(containerId, newParentContainerId, cancellationToken);

        public Task MoveItemAsync(
            Guid itemId,
            Guid newContainerId,
            CancellationToken cancellationToken = default) =>
            _inner.MoveItemAsync(itemId, newContainerId, cancellationToken);

        public Task<MoveVirtualGroupResult> MoveVirtualGroupAsync(
            Guid sourceContainerId,
            string groupKey,
            Guid newContainerId,
            CancellationToken cancellationToken = default) =>
            _inner.MoveVirtualGroupAsync(sourceContainerId, groupKey, newContainerId, cancellationToken);

        public Task<DeleteContainerResult> DeleteContainerAsync(
            Guid containerId,
            ContainerDeleteMode mode,
            CancellationToken cancellationToken = default) =>
            _inner.DeleteContainerAsync(containerId, mode, cancellationToken);

        public Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default) =>
            _inner.DeleteItemAsync(itemId, cancellationToken);

        public Task<ConsumeItemResult> ConsumeItemAsync(
            Guid itemId,
            double quantityConsumed,
            CancellationToken cancellationToken = default) =>
            _inner.ConsumeItemAsync(itemId, quantityConsumed, cancellationToken);

        public Task<Guid> DuplicateContainerAsync(
            Guid containerId,
            string? newName = null,
            CancellationToken cancellationToken = default) =>
            _inner.DuplicateContainerAsync(containerId, newName, cancellationToken);

        public Task<Guid> DuplicateItemAsync(
            Guid itemId,
            string? newName = null,
            CancellationToken cancellationToken = default) =>
            _inner.DuplicateItemAsync(itemId, newName, cancellationToken);
    }
}
