using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Core.Reports;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// View-level checks for the Reports window: the real compiled bindings render
/// the snapshot, the empty state appears, and the close contract hides it.
/// </summary>
[Collection("Headless UI tests")]
public sealed class ReportsWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task ReportsWindow_RendersTheTitleScopeHeadersAndRows()
    {
        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                    ReportData.ItemRow("Lamp", "Lighting", "1", "Home / Shed"),
                ],
                scope: "Home / Pantry"));

        await WaitForLoadAsync(viewModel);
        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            List<TextBlock> texts = VisibleTexts(window);
            Assert.Contains(texts, text => text.Text == "Items by container");
            Assert.Contains(texts, text => text.Text == "Home / Pantry");
            Assert.Contains(texts, text => text.Text == "Item");
            Assert.Contains(texts, text => text.Text == "Container");
            Assert.Contains(texts, text => text.Text == "Beans");
            Assert.Contains(texts, text => text.Text == "Lamp");
            Assert.Contains(texts, text => text.Text == "2");
            Assert.Contains(texts, text => text.Text == "Home / Shed");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ReportsWindow_ShowsTheEmptyStateForAReportWithNoRows()
    {
        ReportsViewModel viewModel = CreateViewModel(ReportData.Create());
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Assert.True(viewModel.IsEmpty);
            Assert.Contains(
                VisibleTexts(window),
                text => text.Text == viewModel.EmptyMessage);
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task CloseCommand_HidesTheWindow()
    {
        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(rows: [ReportData.ItemRow("Beans", "Canned Food", "1", "Home")]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        // The same contract DialogService installs.
        viewModel.CloseRequested += () =>
        {
            if (window.IsVisible)
            {
                window.Close(null);
            }
        };

        try
        {
            Show(window);

            Assert.True(window.IsVisible);

            viewModel.CloseCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.IsVisible);
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ClickingTheItemHeader_SortsTheRenderedRowsAndASecondClickReversesThem()
    {
        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(rows: SortRows()));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Assert.Equal(["Cherry", "apple", "Banana"], RenderedItemOrder(window));

            Button itemHeader = HeaderButton(window, "Sort by Item");
            Click(window, itemHeader);
            Pump(window);

            Assert.Equal(["apple", "Banana", "Cherry"], RenderedItemOrder(window));
            Assert.Contains(HeaderTexts(itemHeader), text => text == "Item");
            Assert.Contains(HeaderTexts(itemHeader), text => text == "▲");

            Click(window, itemHeader);
            Pump(window);

            Assert.Equal(["Cherry", "Banana", "apple"], RenderedItemOrder(window));
            Assert.Contains(HeaderTexts(itemHeader), text => text == "Item");
            Assert.Contains(HeaderTexts(itemHeader), text => text == "▼");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ClickingTheItemHeader_KeepsThatHeaderButtonFocusedForKeyboardSorting()
    {
        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(rows: SortRows()));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Button itemHeader = HeaderButton(window, "Sort by Item");
            Click(window, itemHeader);
            Pump(window);

            // The click must leave the header focused so a keyboard user can
            // reverse the sort without moving focus back to the header, and the
            // header instances must be updated in place rather than rebuilt.
            Assert.True(itemHeader.IsFocused);
            Assert.Same(itemHeader, HeaderButton(window, "Sort by Item, currently ascending"));

            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(window);

            Assert.Equal(["Cherry", "Banana", "apple"], RenderedItemOrder(window));
            Assert.Same(itemHeader, HeaderButton(window, "Sort by Item, currently descending"));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task MaintenanceReport_StatusHeader_IsEnabledAndSortsByRelativeDayOffset()
    {
        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow("Due10", "Lighting", "Home / Shed", "2026-11-08", "Due in 10 days"),
                    ReportData.MaintenanceRow("Overdue2", "Canned Food", "Home / Pantry", "2026-10-27", "Overdue by 2 days"),
                    ReportData.MaintenanceRow("Due1", "Dry Goods", "Home / Pantry", "2026-10-30", "Due in 1 day"),
                    ReportData.MaintenanceRow("Overdue10", "Lighting", "Home / Shed", "2026-10-19", "Overdue by 10 days"),
                    ReportData.MaintenanceRow("Today", "Lighting", "Home / Shed", "2026-10-29", "Due today"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Button statusHeader = HeaderButton(window, "Sort by Status");
            Assert.True(statusHeader.IsEnabled);

            Click(window, statusHeader);
            Pump(window);

            Assert.Equal(["Overdue10", "Overdue2", "Today", "Due1", "Due10"], RenderedItemOrder(window));

            Click(window, statusHeader);
            Pump(window);

            Assert.Equal(["Due10", "Due1", "Today", "Overdue2", "Overdue10"], RenderedItemOrder(window));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ReportColumnWithCanSortFalse_HeaderIsDisabledAndLeavesTheRowsAlone()
    {
        IReadOnlyList<ReportColumn> columns =
        [
            new ReportColumn("Item", 2.0),
            new ReportColumn("Derived", 1.4, CanSort: false),
        ];

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.ItemsByContainer,
                [
                    new ReportRow(["Beans", "Second"]),
                    new ReportRow(["Rice", "First"]),
                ],
                columns: columns));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Button derivedHeader = HeaderButton(window, "Derived, cannot be sorted");
            Assert.False(derivedHeader.IsEnabled);
            Assert.True(HeaderButton(window, "Sort by Item").IsEnabled);

            List<string> before = RenderedItemOrder(window);
            Click(window, derivedHeader);
            Pump(window);

            Assert.Equal(before, RenderedItemOrder(window));
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task NarrowDatedReportHeader_KeepsTheSortArrowInsideTheButtonNextToTheCaption()
    {
        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow(
                        "Beans",
                        "Canned Food",
                        "Home / Pantry",
                        "2026-10-27",
                        "Overdue by 2 days"),
                ]));
        await WaitForLoadAsync(viewModel);

        // At the window's minimum width. The table is a fixed 760 px, so this
        // column is far narrower than its caption and the caption must trim.
        ReportsWindow window = new() { DataContext = viewModel, Width = 820 };

        try
        {
            Show(window);

            Assert.Equal(820, window.Bounds.Width, precision: 0);

            Button dateHeader = HeaderButton(window, "Sort by Maintenance date");
            TextBlock caption = Assert.Single(
                HeaderTextBlocks(dateHeader),
                text => text.Text == "Maintenance date");
            Rect captionBeforeSorting = BoundsInWindow(caption, window);

            Click(window, dateHeader);
            Pump(window);

            TextBlock arrow = Assert.Single(
                HeaderTextBlocks(dateHeader),
                text => text.Text is "▲" or "▼");

            Rect headerBounds = BoundsInWindow(dateHeader, window);
            Rect arrowBounds = BoundsInWindow(arrow, window);
            Rect captionBounds = BoundsInWindow(caption, window);

            // The arrow is an overlay rather than part of the caption, so a
            // trimmed caption must not take the direction cue with it.
            Assert.True(
                caption.DesiredSize.Width > captionBounds.Width,
                $"The caption has to be trimmed for this check to mean anything. " +
                $"desired width={caption.DesiredSize.Width}, arranged width={captionBounds.Width}.");
            Assert.Equal("▲", arrow.Text);
            Assert.True(
                arrow.Bounds.Width > 0,
                $"The sort arrow collapsed. header={headerBounds} arrow={arrowBounds}.");
            Assert.True(
                arrowBounds.Left >= headerBounds.Left && arrowBounds.Right <= headerBounds.Right,
                $"The sort arrow escapes the header button. " +
                $"header={headerBounds} arrow={arrowBounds}.");
            Assert.True(
                captionBounds.Width > 0,
                $"The caption was dropped instead of trimmed. " +
                $"header={headerBounds} caption={captionBounds}.");

            // The 12 px slot is reserved even while unsorted, so showing the
            // arrow must not reflow the caption.
            Assert.True(
                Math.Abs(captionBounds.Width - captionBeforeSorting.Width) <= 0.5
                    && Math.Abs(captionBounds.Left - captionBeforeSorting.Left) <= 0.5,
                $"The caption reflowed when the arrow appeared. " +
                $"before={captionBeforeSorting}, after={captionBounds}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task QuantityHeader_LeftAlignsItsCaptionWhileItsCellsStayRightAligned()
    {
        const double tolerance = 1.0;

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                    ReportData.ItemRow("Rice", "Dry Goods", "12.5", "Home / Pantry"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int quantityIndex = ColumnIndex(viewModel, "Quantity");
            int itemIndex = ColumnIndex(viewModel, "Item");

            List<Button> headers = HeaderButtons(window);
            Button quantityHeader = headers[quantityIndex];
            Button itemHeader = headers[itemIndex];

            TextBlock quantityCaption = HeaderCaption(quantityHeader, "Quantity");
            TextBlock itemCaption = HeaderCaption(itemHeader, "Item");

            Rect quantityHeaderBounds = BoundsInWindow(quantityHeader, window);
            Rect itemHeaderBounds = BoundsInWindow(itemHeader, window);
            Rect quantityCaptionBounds = BoundsInWindow(quantityCaption, window);
            Rect itemCaptionBounds = BoundsInWindow(itemCaption, window);

            // Every header now shares one layout: a numeric column's caption
            // starts on the left exactly like a text column's, instead of being
            // right-aligned with its values.
            double quantityInset = quantityCaptionBounds.Left - quantityHeaderBounds.Left;
            double itemInset = itemCaptionBounds.Left - itemHeaderBounds.Left;

            Assert.Equal(TextAlignment.Left, quantityCaption.TextAlignment);
            Assert.True(
                Math.Abs(quantityInset - itemInset) <= tolerance,
                $"The Quantity caption does not start where the Item caption does. " +
                $"quantity inset={quantityInset}, item inset={itemInset}.");

            Click(window, quantityHeader);
            Pump(window);

            // The arrow sits in the reserved slot on the right, clear of the
            // resize strip, whatever the column's alignment.
            TextBlock arrow = SortArrow(quantityHeader);
            Thumb separator = ResizeSeparator(window, "Resize Quantity column");

            quantityHeaderBounds = BoundsInWindow(quantityHeader, window);
            Rect arrowBounds = BoundsInWindow(arrow, window);
            Rect separatorBounds = BoundsInWindow(separator, window);

            Assert.Equal("▲", arrow.Text);
            Assert.True(
                arrowBounds.Left >= quantityHeaderBounds.Left
                    && arrowBounds.Right <= quantityHeaderBounds.Right,
                $"The Quantity sort arrow escapes the header button. " +
                $"header={quantityHeaderBounds} arrow={arrowBounds}.");
            Assert.True(
                arrowBounds.Left >= quantityHeaderBounds.Left + (quantityHeaderBounds.Width / 2),
                $"The Quantity sort arrow is not on the header's right side. " +
                $"header={quantityHeaderBounds} arrow={arrowBounds}.");
            Assert.True(
                arrowBounds.Right <= separatorBounds.Left + tolerance,
                $"The Quantity sort arrow reaches under the resize separator. " +
                $"arrow={arrowBounds} separator={separatorBounds}.");
            Assert.False(
                arrowBounds.Intersects(separatorBounds),
                $"The Quantity sort arrow intersects the resize separator. " +
                $"arrow={arrowBounds} separator={separatorBounds}.");

            // Only the header is uniform: the numbers keep their right alignment
            // and still end on the column's right edge.
            TextBlock quantityCell = RowCells(window)[quantityIndex];

            Assert.Equal(TextAlignment.Right, quantityCell.TextAlignment);
            Assert.True(
                Math.Abs(
                    BoundsInWindow(quantityCell, window).Right
                    - quantityHeaderBounds.Right) <= tolerance,
                $"The Quantity cells do not end on the column's right edge. " +
                $"cell={BoundsInWindow(quantityCell, window)} header={quantityHeaderBounds}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task EveryItemsReportHeader_LeftAlignsItsCaptionAndKeepsTheArrowOnTheRight()
    {
        const double tolerance = 0.5;
        const double reflowTolerance = 1.0;

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                    ReportData.ItemRow("Rice", "Dry Goods", "12.5", "Home / Pantry"),
                    ReportData.ItemRow("Lamp", "Lighting", string.Empty, "Home / Shed"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            List<Button> headers = HeaderButtons(window);

            // A caption check first, so a mis-ordered header list cannot
            // silently measure the wrong column.
            Assert.Equal(viewModel.Columns.Count, headers.Count);

            // Read the shared inset from the first header and hold every header,
            // Quantity included, to it.
            TextBlock firstCaption = HeaderCaption(headers[0], viewModel.Columns[0].Text);
            double expectedInset = BoundsInWindow(firstCaption, window).Left
                - BoundsInWindow(headers[0], window).Left;

            for (int index = 0; index < viewModel.Columns.Count; index++)
            {
                ReportColumnViewModel column = viewModel.Columns[index];
                Button header = headers[index];

                Assert.True(
                    column.CanSort,
                    $"The items report column '{column.Text}' has to be sortable for this check.");

                TextBlock caption = HeaderCaption(header, column.Text);
                Rect headerBounds = BoundsInWindow(header, window);
                Rect captionBeforeSorting = BoundsInWindow(caption, window);
                double inset = captionBeforeSorting.Left - headerBounds.Left;

                Assert.Equal(TextAlignment.Left, caption.TextAlignment);
                Assert.True(
                    Math.Abs(inset - expectedInset) <= tolerance,
                    $"Column '{column.Text}' does not share the header caption inset. " +
                    $"inset={inset}, expected={expectedInset}, header={headerBounds}, " +
                    $"caption={captionBeforeSorting}.");

                Click(window, header);
                Pump(window);

                // Sorting updates the header instance in place, so the caption
                // and the direction arrow stay on the same header.
                Assert.Same(header, HeaderButton(window, column.SortAutomationName));
                Assert.Contains(HeaderTextBlocks(header), text => text.Text == column.Text);

                Rect captionAfterSorting = BoundsInWindow(HeaderCaption(header, column.Text), window);

                // Headless text layout can shift a caption by a sub-pixel when
                // the sort arrow appears. One pixel still catches a real reflow
                // while tolerating that measurement noise.
                Assert.True(
                    Math.Abs(captionAfterSorting.Left - captionBeforeSorting.Left) <= reflowTolerance
                        && Math.Abs(captionAfterSorting.Width - captionBeforeSorting.Width) <= reflowTolerance,
                    $"Column '{column.Text}' reflowed its caption when the arrow appeared. " +
                    $"before={captionBeforeSorting}, after={captionAfterSorting}.");

                TextBlock arrow = SortArrow(header);
                Rect sortedHeaderBounds = BoundsInWindow(header, window);
                Rect arrowBounds = BoundsInWindow(arrow, window);
                Rect separatorBounds = BoundsInWindow(
                    ResizeSeparator(window, column.ResizeAutomationName),
                    window);

                Assert.Equal("▲", arrow.Text);
                Assert.True(
                    arrowBounds.Width > 0 && arrowBounds.Height > 0,
                    $"The sort arrow collapsed for column '{column.Text}'. " +
                    $"header={sortedHeaderBounds} arrow={arrowBounds}.");
                Assert.True(
                    arrowBounds.Left >= sortedHeaderBounds.Left
                        && arrowBounds.Right <= sortedHeaderBounds.Right,
                    $"The sort arrow escapes the header button for column '{column.Text}'. " +
                    $"header={sortedHeaderBounds} arrow={arrowBounds}.");
                Assert.True(
                    arrowBounds.Left >= sortedHeaderBounds.Left + (sortedHeaderBounds.Width / 2),
                    $"The sort arrow is not on the header's right side for column '{column.Text}'. " +
                    $"header={sortedHeaderBounds} arrow={arrowBounds}.");
                Assert.True(
                    arrowBounds.Right <= separatorBounds.Left + tolerance,
                    $"The sort arrow reaches under the resize separator for column '{column.Text}'. " +
                    $"arrow={arrowBounds} separator={separatorBounds}.");
                Assert.False(
                    arrowBounds.Intersects(separatorBounds),
                    $"The sort arrow intersects the resize separator for column '{column.Text}'. " +
                    $"arrow={arrowBounds} separator={separatorBounds}.");
            }
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task NarrowExpiryReport_QuantityHeader_KeepsTheArrowVisibleAndClearOfTheCaption()
    {
        const double tolerance = 0.5;

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.ExpiringSoon,
                [
                    ReportData.ExpiryRow(
                        "Beans",
                        "Canned Food",
                        "2",
                        "Home / Pantry",
                        "2026-11-10",
                        "Expires in 6 days"),
                ]));
        await WaitForLoadAsync(viewModel);

        // The narrowest window. The table stays 760 px, so the Quantity column
        // is only as wide as its weight leaves it and the caption and the arrow
        // share a tight header.
        ReportsWindow window = new() { DataContext = viewModel, Width = 820 };

        try
        {
            Show(window);

            Assert.Equal(820, window.Bounds.Width, precision: 0);

            Button quantityHeader = HeaderButton(window, "Sort by Quantity");
            Thumb separator = ResizeSeparator(window, "Resize Quantity column");
            TextBlock caption = HeaderCaption(quantityHeader, "Quantity");

            Click(window, quantityHeader);
            Pump(window);

            TextBlock arrow = SortArrow(quantityHeader);
            Rect headerBounds = BoundsInWindow(quantityHeader, window);
            Rect captionBounds = BoundsInWindow(caption, window);
            Rect arrowBounds = BoundsInWindow(arrow, window);
            Rect separatorBounds = BoundsInWindow(separator, window);

            Assert.Equal("▲", arrow.Text);
            Assert.True(
                arrowBounds.Width > 0 && arrowBounds.Height > 0,
                $"The Quantity sort arrow collapsed at the minimum width. " +
                $"header={headerBounds} arrow={arrowBounds}.");
            Assert.True(
                arrowBounds.Left >= headerBounds.Left && arrowBounds.Right <= headerBounds.Right,
                $"The Quantity sort arrow escapes the header button. " +
                $"header={headerBounds} arrow={arrowBounds}.");
            Assert.True(
                arrowBounds.Left >= headerBounds.Left + (headerBounds.Width / 2),
                $"The Quantity sort arrow is not on the header's right side. " +
                $"header={headerBounds} arrow={arrowBounds}.");
            Assert.True(
                arrowBounds.Right <= separatorBounds.Left + tolerance,
                $"The Quantity sort arrow reaches under the resize separator. " +
                $"arrow={arrowBounds} separator={separatorBounds}.");
            Assert.False(
                arrowBounds.Intersects(separatorBounds),
                $"The Quantity sort arrow intersects the resize separator. " +
                $"arrow={arrowBounds} separator={separatorBounds}.");
            Assert.True(
                captionBounds.Width > 0 && captionBounds.Height > 0,
                $"The Quantity caption was dropped instead of trimmed. " +
                $"header={headerBounds} caption={captionBounds}.");
            Assert.True(
                captionBounds.Right <= arrowBounds.Left + tolerance,
                $"The Quantity arrow overlaps the caption at the minimum width. " +
                $"header={headerBounds} caption={captionBounds} arrow={arrowBounds}.");
            Assert.False(
                captionBounds.Intersects(arrowBounds),
                $"The Quantity arrow intersects the caption at the minimum width. " +
                $"caption={captionBounds} arrow={arrowBounds}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task EveryHeaderButton_IsAsWideAsItsRowCell()
    {
        const double tolerance = 0.5;

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                    ReportData.ItemRow("Rice", "Dry Goods", "12.5", "Home / Pantry"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            List<Button> headers = HeaderButtons(window);
            List<TextBlock> cells = RowCells(window);

            Assert.Equal(viewModel.Columns.Count, headers.Count);
            Assert.Equal(viewModel.Columns.Count, cells.Count);

            for (int index = 0; index < viewModel.Columns.Count; index++)
            {
                ReportColumnViewModel column = viewModel.Columns[index];

                // A caption check first, so a mis-ordered header list cannot
                // silently compare the wrong pair of controls.
                Assert.Contains(
                    HeaderTextBlocks(headers[index]),
                    text => text.Text == column.Text);

                double headerWidth = headers[index].Bounds.Width;
                double cellWidth = cells[index].Bounds.Width;

                Assert.True(
                    Math.Abs(headerWidth - cellWidth) <= tolerance,
                    $"Column '{column.Text}' header and cell widths differ. " +
                    $"header={headerWidth}, cell={cellWidth}.");
            }
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DraggingTheColumnSeparator_WidensTheHeaderAndItsRealisedRows()
    {
        const double distance = 40;
        const double tolerance = 2;

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                    ReportData.ItemRow("Rice", "Dry Goods", "12.5", "Home / Pantry"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int item = ColumnIndex(viewModel, "Item");
            Thumb separator = ResizeSeparator(window, "Resize Item column");
            Assert.Equal(6, separator.Bounds.Width, precision: 1);

            double headerBefore = HeaderButtons(window)[item].Bounds.Width;
            double cellBefore = RowCells(window)[item].Bounds.Width;
            Assert.True(
                Math.Abs(headerBefore - cellBefore) <= 0.5,
                $"The header and cell must start aligned. header={headerBefore}, cell={cellBefore}.");

            DragRight(window, separator, distance);
            Pump(window);

            double headerAfter = HeaderButtons(window)[item].Bounds.Width;
            double cellAfter = RowCells(window)[item].Bounds.Width;

            Assert.True(
                Math.Abs(headerAfter - (headerBefore + distance)) <= tolerance,
                $"The header did not grow by the drag. before={headerBefore}, after={headerAfter}.");
            Assert.True(
                Math.Abs(cellAfter - (cellBefore + distance)) <= tolerance,
                $"The realised row cell did not follow the drag. before={cellBefore}, after={cellAfter}.");
            Assert.True(
                Math.Abs(headerAfter - cellAfter) <= tolerance,
                $"The header and cell widths diverged after the drag. header={headerAfter}, cell={cellAfter}.");
            Assert.True(
                Math.Abs(viewModel.Columns[item].Width - headerAfter) <= tolerance,
                $"The view-model width and the rendered header disagree. " +
                $"view model={viewModel.Columns[item].Width}, header={headerAfter}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task NarrowDatedReport_SortArrowDoesNotReachUnderTheResizeSeparator()
    {
        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow(
                        "Beans",
                        "Canned Food",
                        "Home / Pantry",
                        "2026-10-27",
                        "Overdue by 2 days"),
                ]));
        await WaitForLoadAsync(viewModel);

        // Same minimum width as the existing narrow-header test, so the date
        // column is far narrower than its caption.
        ReportsWindow window = new() { DataContext = viewModel, Width = 820 };

        try
        {
            Show(window);

            Button dateHeader = HeaderButton(window, "Sort by Maintenance date");
            Thumb separator = ResizeSeparator(window, "Resize Maintenance date column");
            Click(window, dateHeader);
            Pump(window);

            TextBlock arrow = Assert.Single(
                HeaderTextBlocks(dateHeader),
                text => text.Text is "▲" or "▼");

            Rect arrowBounds = BoundsInWindow(arrow, window);
            Rect separatorBounds = BoundsInWindow(separator, window);
            Rect headerBounds = BoundsInWindow(dateHeader, window);

            Assert.Equal("▲", arrow.Text);
            Assert.Equal(6, separator.Bounds.Width, precision: 1);
            Assert.True(
                Math.Abs(separatorBounds.Right - headerBounds.Right) <= 0.5,
                $"The separator must sit on the header's right edge. " +
                $"header={headerBounds}, separator={separatorBounds}.");
            Assert.True(
                arrowBounds.Right <= separatorBounds.Left,
                $"The sort arrow reaches under the resize separator and would be " +
                $"unclickable. header={headerBounds} arrow={arrowBounds} separator={separatorBounds}.");
            Assert.False(
                arrowBounds.Intersects(separatorBounds),
                $"The sort arrow intersects the resize separator. " +
                $"arrow={arrowBounds} separator={separatorBounds}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ClickingTheMiddleOfAResizedHeader_StillSorts()
    {
        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(rows: SortRows()));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            DragRight(window, ResizeSeparator(window, "Resize Item column"), 40);
            Pump(window);

            Assert.Equal(["Cherry", "apple", "Banana"], RenderedItemOrder(window));

            Button itemHeader = HeaderButton(window, "Sort by Item");
            Click(window, itemHeader);
            Pump(window);

            // The resize strip covers only the right edge, so the middle of the
            // header still toggles the sort.
            Assert.Equal(["apple", "Banana", "Cherry"], RenderedItemOrder(window));
            Assert.Contains(HeaderTexts(itemHeader), text => text == "▲");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ResizingAColumn_SurvivesASort()
    {
        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(rows: SortRows()));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int item = ColumnIndex(viewModel, "Item");
            DragRight(window, ResizeSeparator(window, "Resize Item column"), 40);
            Pump(window);

            double widthAfterDrag = viewModel.Columns[item].Width;
            double renderedAfterDrag = HeaderButtons(window)[item].Bounds.Width;

            viewModel.SortByColumnCommand.Execute(viewModel.Columns[item]);
            Pump(window);

            Assert.Equal(["apple", "Banana", "Cherry"], RenderedItemOrder(window));
            Assert.Equal(widthAfterDrag, viewModel.Columns[item].Width);
            Assert.Equal(renderedAfterDrag, HeaderButtons(window)[item].Bounds.Width);
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ResizingAColumn_SurvivesARefresh()
    {
        const double tolerance = 2;

        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(rows: SortRows()));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int item = ColumnIndex(viewModel, "Item");
            DragRight(window, ResizeSeparator(window, "Resize Item column"), 40);
            Pump(window);
            double widthAfterDrag = viewModel.Columns[item].Width;

            await viewModel.RefreshCommand.ExecuteAsync(null);
            Pump(window);

            // Refresh rebuilds the header cells, which reuse the stored width.
            Assert.Equal(widthAfterDrag, viewModel.Columns[item].Width);
            Assert.True(
                Math.Abs(HeaderButtons(window)[item].Bounds.Width - widthAfterDrag) <= tolerance,
                $"The refreshed header lost the dragged width. " +
                $"expected={widthAfterDrag}, header={HeaderButtons(window)[item].Bounds.Width}.");
            Assert.True(
                Math.Abs(RowCells(window)[item].Bounds.Width - widthAfterDrag) <= tolerance,
                $"The refreshed row cell lost the dragged width. " +
                $"expected={widthAfterDrag}, cell={RowCells(window)[item].Bounds.Width}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task ConsumptionLog_ConsumedAtCell_ShowsTheOffsetWithoutTrimming()
    {
        // The local-time value is 23 characters. At the default column weight
        // the cell ellipsized the offset, so the weight must leave room for the
        // whole string.
        const string timestamp = "2026-11-20 14:30 +01:00";

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.ConsumptionLog,
                [
                    new ReportRow(
                    [
                        timestamp,
                        "Beans",
                        ReportData.IdText(1),
                        "Canned Food",
                        "2.5",
                        "Pantry",
                        ReportData.IdText(2),
                    ]),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            TextBlock cell = Assert.Single(
                RowCells(window),
                text => text.Text == timestamp);

            Assert.False(
                cell.TextLayout.TextLines[0].HasCollapsed,
                $"The timestamp was trimmed. width={cell.Bounds.Width}, " +
                $"text={cell.TextLayout.Width}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingDivider_ExpandsClippedColumnToFitHeaderAndCellTextWithoutSorting()
    {
        const string longItemName = "Extra-long emergency water purification kit with dual filters";

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow(
                        longItemName,
                        "Water",
                        "Home / Pantry",
                        "2026-10-27",
                        "Overdue by 2 days"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel, Width = 820 };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            int dateIndex = ColumnIndex(viewModel, "Maintenance date");

            TextBlock itemCell = RowCells(window)[itemIndex];
            TextBlock dateCaption = HeaderCaption(HeaderButton(window, "Sort by Maintenance date"), "Maintenance date");

            Assert.True(
                itemCell.TextLayout.TextLines[0].HasCollapsed,
                $"Expected cell text to start clipped. width={itemCell.Bounds.Width}.");
            Assert.True(
                dateCaption.TextLayout.TextLines[0].HasCollapsed,
                $"Expected header caption to start clipped. width={dateCaption.Bounds.Width}.");

            DoubleClick(window, ResizeSeparator(window, "Resize Maintenance date column"));
            Pump(window);

            Assert.False(
                HeaderCaption(HeaderButton(window, "Sort by Maintenance date"), "Maintenance date").TextLayout.TextLines[0].HasCollapsed,
                $"Maintenance date header caption stayed clipped after double-click auto-fit. width={HeaderButtons(window)[dateIndex].Bounds.Width}.");

            DoubleClick(window, ResizeSeparator(window, "Resize Item column"));
            Pump(window);

            Assert.False(
                RowCells(window)[itemIndex].TextLayout.TextLines[0].HasCollapsed,
                $"Cell text stayed clipped after double-click auto-fit. width={RowCells(window)[itemIndex].Bounds.Width}.");
            Assert.False(
                HeaderCaption(HeaderButton(window, "Sort by Item"), "Item").TextLayout.TextLines[0].HasCollapsed,
                "Item header caption clipped after double-click auto-fit.");

            // Double-clicking the divider must never trigger header sorting.
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingDivider_MeasuresOffScreenVirtualizedRows()
    {
        const string longOffscreenName = "Offscreen ultra-long emergency generator replacement cable assembly with waterproof connectors";

        List<ReportRow> rows = [];
        for (int i = 0; i < 80; i++)
        {
            rows.Add(ReportData.ItemRow($"Item {i:D2}", "Canned Food", "1", "Home / Pantry"));
        }

        rows.Add(ReportData.ItemRow(longOffscreenName, "Equipment", "1", "Home / Shed"));

        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(rows: rows));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            // Confirm the final row is virtualised off-screen before auto-fit.
            Assert.DoesNotContain(longOffscreenName, RenderedItemOrder(window));

            int itemIndex = ColumnIndex(viewModel, "Item");
            double widthBefore = viewModel.Columns[itemIndex].Width;

            DoubleClick(window, ResizeSeparator(window, "Resize Item column"));
            Pump(window);

            Assert.True(
                viewModel.Columns[itemIndex].Width > widthBefore,
                $"Expected auto-fit to widen Item column for off-screen row. before={widthBefore}, after={viewModel.Columns[itemIndex].Width}.");
            Assert.False(viewModel.Columns[itemIndex].IsSorted);

            // Scroll the off-screen row into view and confirm it renders without clipping.
            ListBox listBox = window.GetVisualDescendants().OfType<ListBox>().Single();
            listBox.ScrollIntoView(viewModel.Rows[^1]);
            Pump(window);

            TextBlock offscreenCell = window.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(text => text.Classes.Contains("report-cell") && text.Text == longOffscreenName);

            Assert.False(
                offscreenCell.TextLayout.TextLines[0].HasCollapsed,
                $"Off-screen row stayed clipped after double-click auto-fit. width={offscreenCell.Bounds.Width}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaTheory]
    [InlineData(MouseButton.Right)]
    [InlineData(MouseButton.Middle)]
    public async Task DoubleClickingDivider_WithNonLeftButton_DoesNotAutoFitOrSort(MouseButton button)
    {
        const string longItemName = "Extra-long emergency water purification kit with dual filters";

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(rows: [ReportData.ItemRow(longItemName, "Water", "1", "Home / Pantry")]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            double widthBefore = viewModel.Columns[itemIndex].Width;

            DoubleClick(window, ResizeSeparator(window, "Resize Item column"), button);
            Pump(window);

            Assert.Equal(widthBefore, viewModel.Columns[itemIndex].Width);
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingDivider_SurvivesSortAndRefresh_AndResetsWhenSwitchingReports()
    {
        const double tolerance = 2;
        const string longItemName = "Extra-long emergency water purification kit with dual filters";

        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => kind switch
            {
                ReportKind.ItemsByContainer => ReportData.Create(
                    kind,
                    [
                        ReportData.ItemRow("Banana", "Canned Food", "1", "Home / Pantry"),
                        ReportData.ItemRow(longItemName, "Water", "2", "Home / Shed"),
                    ]),
                _ => ReportData.Create(kind),
            },
        };

        ReportsViewModel viewModel = new(
            service,
            new FakeReportPdfExporter(),
            new FakeFilePickerService(),
            new FakeConfirmationService(),
            activeDatabasePath: null,
            knownDatabasePaths: [],
            scopeContainerId: null,
            initialKind: ReportKind.ItemsByContainer);
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            double initialWidth = viewModel.Columns[itemIndex].Width;

            DoubleClick(window, ResizeSeparator(window, "Resize Item column"));
            Pump(window);

            double autoFitWidth = viewModel.Columns[itemIndex].Width;
            Assert.True(autoFitWidth > initialWidth);
            Assert.False(viewModel.Columns[itemIndex].IsSorted);

            Click(window, HeaderButton(window, "Sort by Item"));
            Pump(window);

            Assert.Equal(autoFitWidth, viewModel.Columns[itemIndex].Width);
            Assert.True(
                Math.Abs(HeaderButtons(window)[itemIndex].Bounds.Width - autoFitWidth) <= tolerance,
                $"Sorted header lost auto-fit width. expected={autoFitWidth}, actual={HeaderButtons(window)[itemIndex].Bounds.Width}.");

            await viewModel.RefreshCommand.ExecuteAsync(null);
            await WaitForLoadAsync(viewModel);
            Pump(window);

            Assert.Equal(autoFitWidth, viewModel.Columns[itemIndex].Width);
            Assert.True(
                Math.Abs(HeaderButtons(window)[itemIndex].Bounds.Width - autoFitWidth) <= tolerance,
                $"Refreshed header lost auto-fit width. expected={autoFitWidth}, actual={HeaderButtons(window)[itemIndex].Bounds.Width}.");

            viewModel.SelectedReport = viewModel.ReportChoices.Single(
                choice => choice.Kind == ReportKind.ExpiringSoon);
            await WaitForLoadAsync(viewModel);
            Pump(window);

            viewModel.SelectedReport = viewModel.ReportChoices.Single(
                choice => choice.Kind == ReportKind.ItemsByContainer);
            await WaitForLoadAsync(viewModel);
            Pump(window);

            Assert.Equal(initialWidth, viewModel.Columns[itemIndex].Width);
            Assert.True(
                Math.Abs(HeaderButtons(window)[itemIndex].Bounds.Width - initialWidth) <= tolerance,
                $"Switched-back header did not reset to initial width. expected={initialWidth}, actual={HeaderButtons(window)[itemIndex].Bounds.Width}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingDivider_OnEmptyReport_AutoFitsToHeaderCaptionWithoutClipping()
    {
        ReportsViewModel viewModel = CreateViewModel(ReportData.Create(ReportKind.MaintenanceDue));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel, Width = 820 };

        try
        {
            Show(window);

            Assert.True(viewModel.IsEmpty);
            int dateIndex = ColumnIndex(viewModel, "Maintenance date");
            double widthBefore = viewModel.Columns[dateIndex].Width;

            TextBlock captionBefore = HeaderCaption(HeaderButton(window, "Sort by Maintenance date"), "Maintenance date");
            Assert.True(
                captionBefore.TextLayout.TextLines[0].HasCollapsed,
                $"Expected empty report Maintenance date caption to start clipped. width={captionBefore.Bounds.Width}.");

            DoubleClick(window, ResizeSeparator(window, "Resize Maintenance date column"));
            Pump(window);

            Assert.True(viewModel.Columns[dateIndex].Width > widthBefore);
            Assert.False(
                HeaderCaption(HeaderButton(window, "Sort by Maintenance date"), "Maintenance date").TextLayout.TextLines[0].HasCollapsed,
                "Empty report header caption stayed clipped after double-click auto-fit.");
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DraggingDividerAfterWideAutoFit_ShrinksSmoothlyWithoutSnapping()
    {
        const double tolerance = 2;
        string veryLongName = new('W', 120);

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(rows: [ReportData.ItemRow(veryLongName, "Equipment", "1", "Home / Shed")]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            DoubleClick(window, ResizeSeparator(window, "Resize Item column"));
            Pump(window);

            double autoFitWidth = viewModel.Columns[itemIndex].Width;
            Assert.True(autoFitWidth > 800, $"Expected wide auto-fit > 800 px, got {autoFitWidth}.");

            Thumb separator = ResizeSeparator(window, "Resize Item column");
            separator.BringIntoView();
            Pump(window);

            DragRight(window, separator, -60);
            Pump(window);

            double widthAfterDrag = viewModel.Columns[itemIndex].Width;
            Assert.True(
                Math.Abs(widthAfterDrag - (autoFitWidth - 60)) <= tolerance,
                $"Expected smooth shrink from {autoFitWidth} by -60 without snapping to 800, got {widthAfterDrag}.");
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingWideDivider_ShrinksToFitWithoutSortingAdjacentHeader()
    {
        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                    ReportData.ItemRow("Rice", "Dry Goods", "3", "Home / Shed"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            DragRight(window, ResizeSeparator(window, "Resize Item column"), 220);
            Pump(window);

            double widenedWidth = viewModel.Columns[itemIndex].Width;

            DoubleClick(window, ResizeSeparator(window, "Resize Item column"));
            Pump(window);

            double shrunkenWidth = viewModel.Columns[itemIndex].Width;
            Assert.True(
                shrunkenWidth < widenedWidth,
                $"Expected double-click on wide column to shrink it. before={widenedWidth}, after={shrunkenWidth}.");
            Assert.False(
                RowCells(window)[itemIndex].TextLayout.TextLines[0].HasCollapsed,
                "Shrunk column clipped cell text.");
            Assert.False(
                HeaderCaption(HeaderButton(window, "Sort by Item"), "Item").TextLayout.TextLines[0].HasCollapsed,
                "Shrunk column clipped header caption.");
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingHeaderButton_SortsInsteadOfAutoFitting()
    {
        const string longItemName = "Extra-long emergency water purification kit with dual filters";

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow(longItemName, "Water", "1", "Home / Pantry"),
                    ReportData.ItemRow("Apple", "Food", "2", "Home / Shed"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            double initialWidth = viewModel.Columns[itemIndex].Width;

            DoubleClick(window, HeaderButton(window, "Sort by Item"));
            Pump(window);

            // Two rapid clicks on the sort button toggle ascending then descending
            // and never trigger divider auto-fit.
            Assert.Equal(initialWidth, viewModel.Columns[itemIndex].Width);
            Assert.True(viewModel.Columns[itemIndex].IsSorted);
            Assert.True(viewModel.Columns[itemIndex].SortDescending);
            Assert.Equal([longItemName, "Apple"], RenderedItemOrder(window));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingDivider_WithOversizedAndMultilineCells_ClampsWithinCapWithoutHanging()
    {
        string oversizedName = new('W', 1500);
        const string multilineName = "First line of description\nSecond line\r\nThird line with more detail";

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow(multilineName, "Equipment", "1", "Home / Shed"),
                    ReportData.ItemRow(oversizedName, "Equipment", "2", "Home / Garage"),
                ]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            double widthBefore = viewModel.Columns[itemIndex].Width;

            DoubleClick(window, ResizeSeparator(window, "Resize Item column"));
            Pump(window);

            double widthAfter = viewModel.Columns[itemIndex].Width;
            Assert.True(widthAfter > widthBefore);
            Assert.True(widthAfter <= 4000, $"Expected auto-fit width <= 4000, got {widthAfter}.");
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickingDivider_WhenRightButtonPressedWhileLeftHeld_DoesNotAutoFit()
    {
        const string longItemName = "Extra-long emergency water purification kit with dual filters";

        ReportsViewModel viewModel = CreateViewModel(
            ReportData.Create(rows: [ReportData.ItemRow(longItemName, "Water", "1", "Home / Pantry")]));
        await WaitForLoadAsync(viewModel);

        ReportsWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            int itemIndex = ColumnIndex(viewModel, "Item");
            double widthBefore = viewModel.Columns[itemIndex].Width;

            Thumb separator = ResizeSeparator(window, "Resize Item column");
            separator.BringIntoView();
            Pump(window);

            Point center = separator.TranslatePoint(
                               new Point(separator.Bounds.Width / 2, separator.Bounds.Height / 2),
                               window)
                           ?? throw new InvalidOperationException("The separator is not in the window.");

            // First left click, then chord a right press while left modifier is active:
            // PointerUpdateKind is RightButtonPressed, not LeftButtonPressed.
            window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
            window.MouseDown(center, MouseButton.Right, RawInputModifiers.LeftMouseButton);
            window.MouseUp(center, MouseButton.Right, RawInputModifiers.None);
            Pump(window);

            Assert.Equal(widthBefore, viewModel.Columns[itemIndex].Width);
            Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        }
        finally
        {
            Close(window);
        }
    }

    private static IReadOnlyList<ReportRow> SortRows() =>
    [
        ReportData.ItemRow("Cherry", "Snacks", "10", "Home / Shed"),
        ReportData.ItemRow("apple", "Dry Goods", "2", "Home / Pantry"),
        ReportData.ItemRow("Banana", "Canned Food", string.Empty, "Home / Pantry"),
    ];

    private static Button HeaderButton(Window window, string automationName) =>
        window.GetVisualDescendants()
            .OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == automationName);

    private static Thumb ResizeSeparator(Window window, string automationName) =>
        window.GetVisualDescendants()
            .OfType<Thumb>()
            .Single(thumb => AutomationProperties.GetName(thumb) == automationName);

    /// <summary>
    /// Presses the middle of the handle, moves in several steps with a layout
    /// pass between them like a real drag, and releases. The thumb reports its
    /// delta in window coordinates, so the steps accumulate to
    /// <paramref name="distance"/> instead of double-counting the column's own
    /// movement.
    /// </summary>
    private static void DragRight(Window window, Control handle, double distance)
    {
        const int steps = 4;

        Point start = handle.TranslatePoint(
                           new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2),
                           window)
                       ?? throw new InvalidOperationException("The handle is not in the window.");

        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);

        for (int step = 1; step <= steps; step++)
        {
            Point point = start + new Vector(distance * step / steps, 0);
            window.MouseMove(point, RawInputModifiers.None);
            Pump(window);
        }

        window.MouseUp(start + new Vector(distance, 0), MouseButton.Left, RawInputModifiers.None);
    }

    private static List<Button> HeaderButtons(Window window) =>
        window.GetVisualDescendants()
            .OfType<Button>()
            .Where(button => button.Classes.Contains("report-sort"))
            .ToList();

    private static List<TextBlock> HeaderTextBlocks(Button header) =>
        header.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(text => text.IsVisible)
            .ToList();

    private static List<string> HeaderTexts(Button header) =>
        HeaderTextBlocks(header)
            .Select(text => text.Text ?? string.Empty)
            .ToList();

    /// <summary>The caption TextBlock of a header, located by its text.</summary>
    private static TextBlock HeaderCaption(Button header, string caption) =>
        Assert.Single(HeaderTextBlocks(header), text => text.Text == caption);

    /// <summary>The direction arrow a sorted header shows.</summary>
    private static TextBlock SortArrow(Button header) =>
        Assert.Single(HeaderTextBlocks(header), text => text.Text is "▲" or "▼");

    /// <summary>The cells of the first rendered row, in column order.</summary>
    private static List<TextBlock> RowCells(Window window)
    {
        Border row = window.GetVisualDescendants()
            .OfType<Border>()
            .First(border => border.Classes.Contains("report-row"));

        return row.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(text => text.Classes.Contains("report-cell"))
            .ToList();
    }

    private static int ColumnIndex(ReportsViewModel viewModel, string header) =>
        viewModel.Columns
            .Select((column, index) => (column, index))
            .Single(entry => entry.column.Text == header)
            .index;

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

    private static List<string> RenderedItemOrder(Window window) =>
        window.GetVisualDescendants()
            .OfType<Border>()
            .Where(border => border.Classes.Contains("report-row"))
            .Select(border => border.GetVisualDescendants()
                .OfType<TextBlock>()
                .First(text => text.Classes.Contains("report-cell"))
                .Text ?? string.Empty)
            .ToList();

    private static void Click(Window window, Button button)
    {
        Point center = button.TranslatePoint(
                           new Point(button.Bounds.Width / 2, button.Bounds.Height / 2),
                           window)
                       ?? throw new InvalidOperationException("The button is not in the window.");

        window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
    }

    private static void DoubleClick(
        Window window,
        Control target,
        MouseButton button = MouseButton.Left)
    {
        target.BringIntoView();
        Pump(window);

        Point center = target.TranslatePoint(
                           new Point(target.Bounds.Width / 2, target.Bounds.Height / 2),
                           window)
                       ?? throw new InvalidOperationException("The control is not in the window.");

        window.MouseDown(center, button, RawInputModifiers.None);
        window.MouseUp(center, button, RawInputModifiers.None);
        window.MouseDown(center, button, RawInputModifiers.None);
        window.MouseUp(center, button, RawInputModifiers.None);
    }

    private static ReportsViewModel CreateViewModel(InventoryReport report)
    {
        FakeInventoryReportService service = new() { BuildReport = (_, _) => report };

        return new ReportsViewModel(
            service,
            new FakeReportPdfExporter(),
            new FakeFilePickerService(),
            new FakeConfirmationService(),
            activeDatabasePath: null,
            knownDatabasePaths: [],
            scopeContainerId: null,
            initialKind: report.Kind);
    }

    private static Task WaitForLoadAsync(ReportsViewModel viewModel) =>
        TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(viewModel.IsLoading),
            () => !viewModel.IsLoading);

    private static void Show(Window window)
    {
        window.Show();
        Pump(window);
    }

    private static void Close(Window window)
    {
        if (window.IsVisible)
        {
            window.Close(null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static List<TextBlock> VisibleTexts(Window window) =>
        window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(text => text.IsVisible)
            .ToList();
}
