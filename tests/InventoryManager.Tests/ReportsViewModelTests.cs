using System.Globalization;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Reports;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The Reports window state machine: one snapshot per selection, a newer
/// selection wins, export uses the visible snapshot, and every busy/error path
/// ends in a usable state. No database or view is created.
/// </summary>
public sealed class ReportsViewModelTests
{
    private static readonly string ActiveDatabasePath = Path.Combine(
        Path.GetTempPath(),
        "inventory-reports-tests",
        "active.db");

    private static readonly string RecentDatabasePath = Path.Combine(
        Path.GetTempPath(),
        "inventory-reports-tests",
        "recent.db");

    [Fact]
    public async Task Constructor_LoadsTheInitialKindAndShowsItsSnapshot()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(
                kind,
                [
                    ReportData.MaintenanceRow(
                        "Beans",
                        "Canned Food",
                        "Home / Pantry",
                        "2026-10-27",
                        "Overdue by 2 days"),
                ],
                scope: "Home / Pantry"),
        };

        ReportsViewModel viewModel = Create(service, initialKind: ReportKind.MaintenanceDue);
        await WaitForLoadAsync(viewModel);

        Assert.Equal(ReportKind.MaintenanceDue, viewModel.SelectedReport!.Kind);
        Assert.Equal("Upcoming maintenance", viewModel.Title);
        Assert.Equal("Home / Pantry", viewModel.Scope);
        Assert.Equal(
            $"Generated {ReportData.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}",
            viewModel.GeneratedAtText);
        Assert.Equal(
            ["Item", "Item ID", "Type", "Container", "Container ID", "Maintenance date", "Status"],
            viewModel.Columns.Select(column => column.Text));
        Assert.Equal(
            [
                "Beans",
                ReportData.IdText(1),
                "Canned Food",
                "Home / Pantry",
                ReportData.IdText(1),
                "2026-10-27",
                "Overdue by 2 days",
            ],
            Assert.Single(viewModel.Rows).Cells.Select(cell => cell.Text));
        Assert.True(viewModel.HasReport);
        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.IsEmpty);
        Assert.True(viewModel.CanExport);
        Assert.Equal("1 row.", viewModel.StatusMessage);
        Assert.Equal(ReportKind.MaintenanceDue, Assert.Single(service.Requests).Kind);
    }

    [Fact]
    public async Task ATruncatedReport_SaysHowManyRowsAreShown()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(
                kind,
                rows:
                [
                    ReportData.ItemRow("Beans", "Canned Food", "1", "Home"),
                    ReportData.ItemRow("Rice", "Canned Food", "2", "Home"),
                ],
                isTruncated: true),
        };

        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        Assert.True(viewModel.CanExport);
        Assert.Equal("Showing the first 2 rows.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task SelectingAnotherReport_ReloadsWithTheNewKind()
    {
        FakeInventoryReportService service = new();
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        ReportChoice choice = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ExpiringSoon);

        viewModel.SelectedReport = choice;
        await WaitForTitleAsync(viewModel, "Upcoming expiry");

        Assert.Equal(ReportKind.ExpiringSoon, service.Requests[^1].Kind);
        Assert.Equal(ReportKind.ExpiringSoon, viewModel.SelectedReport!.Kind);
        Assert.Equal("Upcoming expiry", viewModel.Title);
        Assert.True(viewModel.HasReport);
    }

    [Fact]
    public async Task ASecondSelectionWhileTheFirstIsLoading_AppliesOnlyTheLastReport()
    {
        FakeInventoryReportService service = new();
        TaskCompletionSource<bool> firstGate = service.EnqueueGate();
        ReportsViewModel viewModel = Create(service);
        await service.Started.Task;

        Assert.True(viewModel.IsLoading);
        Assert.False(viewModel.ExportPdfCommand.CanExecute(null));

        viewModel.SelectedReport = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ExpiringSoon);

        await WaitForTitleAsync(viewModel, "Upcoming expiry");

        Assert.Equal(2, service.Requests.Count);
        Assert.Equal(ReportKind.ItemsByContainer, service.Requests[0].Kind);
        Assert.Equal(ReportKind.ExpiringSoon, service.Requests[1].Kind);
        Assert.Equal(ReportKind.ExpiringSoon, viewModel.SelectedReport!.Kind);
        Assert.True(viewModel.HasReport);
        Assert.False(viewModel.IsLoading);

        // Releasing the superseded load must not change what is on screen.
        firstGate.TrySetResult(true);
        await WaitForLoadAsync(viewModel);

        Assert.Equal("Upcoming expiry", viewModel.Title);
    }

    [Fact]
    public async Task AFailedReload_ClearsTheSnapshotAndDisablesExport()
    {
        FakeInventoryReportService service = new();
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);
        Assert.True(viewModel.HasReport);

        service.Failure = new InvalidOperationException("The database was replaced.");
        await viewModel.RefreshCommand.ExecuteAsync(null);
        await WaitForErrorAsync(viewModel);

        Assert.True(viewModel.HasError);
        Assert.False(viewModel.HasReport);
        Assert.Empty(viewModel.Rows);
        Assert.Empty(viewModel.Columns);
        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Scope);
        Assert.False(viewModel.CanExport);
        Assert.False(viewModel.IsEmpty);
        Assert.Equal(ReportKind.ItemsByContainer, viewModel.SelectedReport!.Kind);
    }

    [Fact]
    public async Task ExportPdf_WritesTheVisibleSnapshotWherePicked()
    {
        InventoryReport report = ReportData.Create(
            rows: [ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry")],
            scope: "Home / Pantry");
        FakeInventoryReportService service = new() { BuildReport = (_, _) => report };
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        FakeConfirmationService confirmations = new();
        Guid scope = Guid.NewGuid();

        ReportsViewModel viewModel = Create(
            service,
            exporter,
            files,
            confirmations,
            scope);

        await WaitForLoadAsync(viewModel);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        FakeReportPdfExporter.ExportCall call = Assert.Single(exporter.Exports);
        Assert.Same(report, call.Report);
        Assert.Equal("report.pdf", call.DestinationPath);
        Assert.Equal(ActiveDatabasePath, call.ActiveDatabasePath);
        Assert.Equal([RecentDatabasePath], call.KnownDatabasePaths);
        Assert.Equal(scope, Assert.Single(service.Requests).ContainerId);

        string expectedName =
            $"inventory-items-by-container-{report.GeneratedAt.ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.pdf";
        Assert.Equal([expectedName], files.SuggestedFileNames);

        Assert.Equal("Exported to report.pdf.", viewModel.StatusMessage);
        Assert.False(viewModel.IsExporting);
        Assert.Single(confirmations.Messages);
        Assert.Equal("Report exported", confirmations.Messages[0].Title);
    }

    [Fact]
    public async Task ExportPdf_WhenTheSuccessDialogThrows_StillReportsTheExportAsSucceeded()
    {
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        FakeConfirmationService confirmations = new()
        {
            MessageFailure = new InvalidOperationException("The window is closing."),
        };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files,
            confirmations);
        await WaitForLoadAsync(viewModel);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        // The report was already written; a failing courtesy dialog must not
        // turn a successful export into an error or re-enable failure state.
        Assert.Single(exporter.Exports);
        Assert.Single(confirmations.Messages);
        Assert.Equal("Report exported", confirmations.Messages[0].Title);
        Assert.Equal("Exported to report.pdf.", viewModel.StatusMessage);
        Assert.False(viewModel.HasError);
        Assert.False(viewModel.IsExporting);
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.CanExport);
        Assert.True(viewModel.ExportPdfCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExportPdf_WhenThePickerIsCancelled_DoesNothing()
    {
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new() { SaveReportPath = null };
        ReportsViewModel viewModel = Create(new FakeInventoryReportService(), exporter, files);
        await WaitForLoadAsync(viewModel);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        Assert.Empty(exporter.Exports);
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        Assert.False(viewModel.HasError);
    }

    [Fact]
    public async Task ExportPdf_WhenThePickerRejectsALocation_ShowsTheLocalFilesMessage()
    {
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new()
        {
            SaveReportFailure = new InvalidOperationException("The location is not a local file."),
        };
        FakeConfirmationService confirmations = new();
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files,
            confirmations);
        await WaitForLoadAsync(viewModel);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        Assert.Empty(exporter.Exports);
        Assert.Equal("Only local files can be used.", viewModel.ErrorMessage);
        Assert.Equal("Export failed.", viewModel.StatusMessage);
        FakeConfirmationService.MessageRequest error = Assert.Single(confirmations.Errors);
        Assert.Equal("Export failed", error.Title);
        Assert.Equal("Only local files can be used.", error.Message);
        Assert.True(viewModel.CanExport);
    }

    [Fact]
    public async Task ExportPdf_WhenTheRuleCheckFails_ShowsTheMessageInlineAndInADialog()
    {
        await AssertExportFailureAsync(
            new InventoryRuleException("Choose a different location."),
            "Choose a different location.");
    }

    [Fact]
    public async Task ExportPdf_WhenTheFileCannotBeWritten_ShowsTheFileMessage()
    {
        await AssertExportFailureAsync(
            new InventoryFileException("The disk is full."),
            "The disk is full.");
    }

    [Fact]
    public async Task ExportPdf_WhenTheFileIsInUse_ShowsTheRetryMessage()
    {
        await AssertExportFailureAsync(
            new IOException("The file is in use."),
            "The report could not be written. Check that the file is not in use and try again.");
    }

    [Fact]
    public async Task ExportPdf_WhenAccessIsDenied_ShowsTheAccessMessage()
    {
        await AssertExportFailureAsync(
            new UnauthorizedAccessException("Denied."),
            "Access to the selected location was denied.");
    }

    [Fact]
    public async Task ExportPdf_AfterAFailure_StaysAvailableAndSucceedsOnRetry()
    {
        FakeReportPdfExporter exporter = new()
        {
            Failure = new InventoryFileException("The disk is full."),
        };
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        FakeConfirmationService confirmations = new();
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files,
            confirmations);
        await WaitForLoadAsync(viewModel);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        Assert.True(viewModel.HasError);
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.CanExport);
        Assert.True(viewModel.ExportPdfCommand.CanExecute(null));

        // A failure leaves the snapshot in place, so the export can be retried
        // with another location.
        exporter.Failure = null;
        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        Assert.Equal(2, exporter.Exports.Count);
        Assert.False(viewModel.HasError);
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.CanExport);
        Assert.Equal("Exported to report.pdf.", viewModel.StatusMessage);
        Assert.Single(confirmations.Messages);
    }

    [Fact]
    public async Task WhileLoading_ExportAndRefreshAreDisabled()
    {
        FakeInventoryReportService service = new();
        TaskCompletionSource<bool> gate = service.EnqueueGate();
        ReportsViewModel viewModel = Create(service);

        Assert.True(viewModel.IsLoading);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.ExportPdfCommand.CanExecute(null));
        Assert.False(viewModel.RefreshCommand.CanExecute(null));
        Assert.False(viewModel.SortByColumnCommand.CanExecute(null));
        Assert.False(viewModel.CanExport);

        gate.TrySetResult(true);
        await WaitForLoadAsync(viewModel);

        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.ExportPdfCommand.CanExecute(null));
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
        Assert.True(viewModel.SortByColumnCommand.CanExecute(Column(viewModel, "Item")));
    }

    [Fact]
    public async Task WhileExporting_ExportAndRefreshAreDisabled()
    {
        FakeReportPdfExporter exporter = new()
        {
            Gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files);
        await WaitForLoadAsync(viewModel);

        Task export = viewModel.ExportPdfCommand.ExecuteAsync(null);
        await exporter.Started.Task;

        Assert.True(viewModel.IsExporting);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.ExportPdfCommand.CanExecute(null));
        Assert.False(viewModel.RefreshCommand.CanExecute(null));
        Assert.False(viewModel.SortByColumnCommand.CanExecute(Column(viewModel, "Item")));
        Assert.False(viewModel.CanExport);

        exporter.Gate.TrySetResult(true);
        await export;

        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.ExportPdfCommand.CanExecute(null));
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
        Assert.True(viewModel.SortByColumnCommand.CanExecute(Column(viewModel, "Item")));
    }

    [Fact]
    public async Task AReloadFinishingDuringAnExport_DoesNotClearTheExportBusyState()
    {
        FakeReportPdfExporter exporter = new()
        {
            Gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        FakeInventoryReportService service = new();
        ReportsViewModel viewModel = Create(service, exporter, files);
        await WaitForLoadAsync(viewModel);

        Task export = viewModel.ExportPdfCommand.ExecuteAsync(null);
        await exporter.Started.Task;

        // A reload already in flight when the export started must not clear the
        // export's busy state when it finishes.
        TaskCompletionSource<bool> loadGate = service.EnqueueGate();
        Task refresh = viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, service.Requests.Count);

        loadGate.TrySetResult(true);
        await refresh;

        Assert.False(viewModel.IsLoading);
        Assert.True(viewModel.IsExporting);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.CanExport);

        exporter.Gate.TrySetResult(true);
        await export;

        Assert.False(viewModel.IsBusy);
        Assert.Equal("Exported to report.pdf.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task CancelPendingWork_CancelsAnInFlightLoad_AndIsSafeToCallTwice()
    {
        FakeInventoryReportService service = new();
        service.EnqueueGate();
        ReportsViewModel viewModel = Create(service);
        await service.Started.Task;

        Assert.True(viewModel.IsLoading);

        viewModel.CancelPendingWork();
        await WaitForLoadAsync(viewModel);
        viewModel.CancelPendingWork();

        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.HasReport);
        Assert.False(viewModel.HasError);
    }

    [Fact]
    public async Task CancelPendingWork_CancelsAnInFlightExport_AndIsSafeToCallTwice()
    {
        FakeReportPdfExporter exporter = new()
        {
            Gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files);
        await WaitForLoadAsync(viewModel);

        Task export = viewModel.ExportPdfCommand.ExecuteAsync(null);
        await exporter.Started.Task;

        viewModel.CancelPendingWork();
        await export;
        viewModel.CancelPendingWork();

        Assert.False(viewModel.IsExporting);
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        Assert.False(viewModel.HasError);
    }

    [Fact]
    public async Task CancelPendingWork_WhileThePickerIsOpen_CancelsWithoutExportingOrReportingAnError()
    {
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new()
        {
            SaveReportPath = "report.pdf",
            SaveReportGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        FakeConfirmationService confirmations = new();
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files,
            confirmations);
        await WaitForLoadAsync(viewModel);

        Task export = viewModel.ExportPdfCommand.ExecuteAsync(null);
        await files.SaveReportStarted.Task;

        // The window closes while the picker is still open. CancelPendingWork
        // must cancel the export without disposing the source that the export
        // continuation and its finally still own.
        viewModel.CancelPendingWork();
        files.SaveReportGate.TrySetResult(true);

        await export;

        Assert.Empty(exporter.Exports);
        Assert.Empty(confirmations.Errors);
        Assert.Empty(confirmations.Messages);
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        Assert.False(viewModel.IsExporting);
    }

    [Fact]
    public async Task SortByColumn_FirstClickOnItemHeader_SortsAscendingAndShowsTheDirection()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        Assert.Equal(["apple", "Banana", "Cherry"], ItemOrder(viewModel));

        ReportColumnViewModel item = Column(viewModel, "Item");
        Assert.True(item.IsSorted);
        Assert.False(item.SortDescending);
        Assert.Equal("▲", item.SortIndicator);
        Assert.Equal("Sorted by Item ascending. Click to reverse.", item.SortTooltip);
        Assert.Equal("Sort by Item, currently ascending", item.SortAutomationName);

        // The other headers stay plain: one column is sorted at a time.
        Assert.Equal("Sort by Type", Column(viewModel, "Type").SortTooltip);
        Assert.False(Column(viewModel, "Type").IsSorted);
    }

    [Fact]
    public async Task SortByColumn_SecondClickOnTheSameHeader_ReversesTheOrderAndTheDirectionCue()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        Assert.Equal(["Cherry", "Banana", "apple"], ItemOrder(viewModel));

        ReportColumnViewModel item = Column(viewModel, "Item");
        Assert.True(item.IsSorted);
        Assert.True(item.SortDescending);
        Assert.Equal("▼", item.SortIndicator);
        Assert.Equal("Sorted by Item descending. Click to reverse.", item.SortTooltip);
        Assert.Equal("Sort by Item, currently descending", item.SortAutomationName);
    }

    [Fact]
    public async Task SortByColumn_AnotherColumn_StartsAscendingAndClearsThePreviousHeader()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Type"));

        Assert.Equal(["Banana", "apple", "Cherry"], ItemOrder(viewModel));

        ReportColumnViewModel item = Column(viewModel, "Item");
        Assert.False(item.IsSorted);
        Assert.Equal(string.Empty, item.SortIndicator);
        Assert.Equal("Sort by Item", item.SortTooltip);

        ReportColumnViewModel type = Column(viewModel, "Type");
        Assert.True(type.IsSorted);
        Assert.False(type.SortDescending);
        Assert.Equal("▲", type.SortIndicator);
    }

    [Fact]
    public async Task SortByColumn_QuantityHeader_SortsNumericallyInBothDirections()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.ItemRow("Ten", "Canned Food", "10", "Home"),
            ReportData.ItemRow("Two", "Canned Food", "2", "Home"),
            ReportData.ItemRow("Thirty", "Canned Food", "30", "Home"),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Quantity"));

        Assert.Equal(["Two", "Ten", "Thirty"], ItemOrder(viewModel));

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Quantity"));

        Assert.Equal(["Thirty", "Ten", "Two"], ItemOrder(viewModel));
    }

    [Fact]
    public async Task SortByColumn_TextColumn_SortsIgnoringCase()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.ItemRow("banana", "Canned Food", "1", "Home"),
            ReportData.ItemRow("Apple", "Canned Food", "1", "Home"),
            ReportData.ItemRow("cherry", "Canned Food", "1", "Home"),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        Assert.Equal(["Apple", "banana", "cherry"], ItemOrder(viewModel));
    }

    [Theory]
    [InlineData(false, "Apple,banana,cherry,")]
    [InlineData(true, "cherry,banana,Apple,")]
    public async Task SortByColumn_TextColumnWithABlankCell_KeepsTheBlankLast(
        bool descending,
        string expected)
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.ItemRow("banana", "Canned Food", "1", "Home"),
            ReportData.ItemRow(string.Empty, "Canned Food", "1", "Home"),
            ReportData.ItemRow("Apple", "Canned Food", "1", "Home"),
            ReportData.ItemRow("cherry", "Canned Food", "1", "Home"),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        if (descending)
        {
            viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        }

        Assert.Equal(expected.Split(','), ItemOrder(viewModel));
    }

    [Theory]
    [InlineData(false, "Two,Ten,Broken,Blank")]
    [InlineData(true, "Ten,Two,Broken,Blank")]
    public async Task SortByColumn_NumericColumnWithInvalidOrBlankCells_KeepsThemLast(
        bool descending,
        string expected)
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.ItemRow("Two", "Canned Food", "2", "Home"),
            ReportData.ItemRow("Broken", "Canned Food", "n/a", "Home"),
            ReportData.ItemRow("Ten", "Canned Food", "10", "Home"),
            ReportData.ItemRow("Blank", "Canned Food", string.Empty, "Home"),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Quantity"));

        if (descending)
        {
            viewModel.SortByColumnCommand.Execute(Column(viewModel, "Quantity"));
        }

        Assert.Equal(expected.Split(','), ItemOrder(viewModel));
    }

    [Fact]
    public void ReportColumn_EffectiveSortKind_ResolvesDefaultsAndExplicitOverrides()
    {
        Assert.Equal(ReportColumnSortKind.Text, new ReportColumn("Item", 1.0).EffectiveSortKind);
        Assert.Equal(ReportColumnSortKind.Numeric, new ReportColumn("Quantity", 1.0, IsNumeric: true).EffectiveSortKind);
        Assert.Equal(
            ReportColumnSortKind.Status,
            new ReportColumn("Status", 1.0, SortKind: ReportColumnSortKind.Status).EffectiveSortKind);
        Assert.Equal(
            ReportColumnSortKind.DateTimeOffset,
            new ReportColumn("Consumed at", 1.0, IsNumeric: true, SortKind: ReportColumnSortKind.DateTimeOffset).EffectiveSortKind);
    }

    [Fact]
    public async Task SortByColumn_AColumnWithCanSortFalse_IsDisabledAndLeavesTheRowsAlone()
    {
        IReadOnlyList<ReportColumn> columns =
        [
            new ReportColumn("Item", 2.0),
            new ReportColumn("Derived", 1.4, CanSort: false),
        ];

        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.ItemsByContainer,
                [
                    new ReportRow(["Beans", "Second"]),
                    new ReportRow(["Rice", "First"]),
                ],
                columns: columns));

        ReportColumnViewModel derived = Column(viewModel, "Derived");
        Assert.False(derived.CanSort);
        Assert.Equal("This column cannot be sorted", derived.SortTooltip);
        Assert.Equal("Derived, cannot be sorted", derived.SortAutomationName);

        viewModel.SortByColumnCommand.Execute(derived);

        Assert.Equal(["Beans", "Rice"], ItemOrder(viewModel));
        Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        Assert.Equal(string.Empty, derived.SortIndicator);
    }

    [Fact]
    public async Task SortByColumn_MaintenanceStatus_SortsByRelativeDayOffsetInBothDirections()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow("BlankFirst", "Lighting", "Shed", "2026-10-29", string.Empty),
                    ReportData.MaintenanceRow("Due10", "Lighting", "Shed", "2026-11-08", "Due in 10 days"),
                    ReportData.MaintenanceRow("UnparsedZ", "Lighting", "Shed", "2026-10-29", "Zebra status"),
                    ReportData.MaintenanceRow("Due2First", "Lighting", "Shed", "2026-10-31", "Due in 2 days"),
                    ReportData.MaintenanceRow("Overdue2", "Lighting", "Shed", "2026-10-27", "Overdue by 2 days"),
                    ReportData.MaintenanceRow("Today", "Lighting", "Shed", "2026-10-29", "Due today"),
                    ReportData.MaintenanceRow("WhitespaceLast", "Lighting", "Shed", "2026-10-29", "   "),
                    ReportData.MaintenanceRow("Overdue10", "Lighting", "Shed", "2026-10-19", "Overdue by 10 days"),
                    ReportData.MaintenanceRow("Due1", "Lighting", "Shed", "2026-10-30", "Due in 1 day"),
                    ReportData.MaintenanceRow("UnparsedA", "Lighting", "Shed", "2026-10-29", "Alpha status"),
                    ReportData.MaintenanceRow("Overdue1", "Lighting", "Shed", "2026-10-28", "Overdue by 1 day"),
                    ReportData.MaintenanceRow("Due2Second", "Lighting", "Shed", "2026-10-31", "Due in 2 days"),
                ]));

        ReportColumnViewModel status = Column(viewModel, "Status");
        Assert.True(status.CanSort);

        viewModel.SortByColumnCommand.Execute(status);

        Assert.Equal(
            [
                "Overdue10",
                "Overdue2",
                "Overdue1",
                "Today",
                "Due1",
                "Due2First",
                "Due2Second",
                "Due10",
                "UnparsedA",
                "UnparsedZ",
                "BlankFirst",
                "WhitespaceLast",
            ],
            ItemOrder(viewModel));

        viewModel.SortByColumnCommand.Execute(status);

        Assert.Equal(
            [
                "Due10",
                "Due2First",
                "Due2Second",
                "Due1",
                "Today",
                "Overdue1",
                "Overdue2",
                "Overdue10",
                "UnparsedZ",
                "UnparsedA",
                "BlankFirst",
                "WhitespaceLast",
            ],
            ItemOrder(viewModel));
    }

    [Fact]
    public async Task SortByColumn_ExpiryStatus_SortsByRelativeDayOffsetInBothDirections()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.ExpiringSoon,
                [
                    ReportData.ExpiryRow("BlankFirst", "Canned Food", "1", "Pantry", "2026-10-29", string.Empty),
                    ReportData.ExpiryRow("Expires10", "Canned Food", "1", "Pantry", "2026-11-08", "Expires in 10 days"),
                    ReportData.ExpiryRow("UnparsedZ", "Canned Food", "1", "Pantry", "2026-10-29", "Unknown"),
                    ReportData.ExpiryRow("Expired2First", "Canned Food", "1", "Pantry", "2026-10-27", "Expired 2 days ago"),
                    ReportData.ExpiryRow("Expires2", "Canned Food", "1", "Pantry", "2026-10-31", "Expires in 2 days"),
                    ReportData.ExpiryRow("Today", "Canned Food", "1", "Pantry", "2026-10-29", "Expires today"),
                    ReportData.ExpiryRow("WhitespaceLast", "Canned Food", "1", "Pantry", "2026-10-29", "  "),
                    ReportData.ExpiryRow("Expired10", "Canned Food", "1", "Pantry", "2026-10-19", "Expired 10 days ago"),
                    ReportData.ExpiryRow("Expires1", "Canned Food", "1", "Pantry", "2026-10-30", "Expires in 1 day"),
                    ReportData.ExpiryRow("UnparsedA", "Canned Food", "1", "Pantry", "2026-10-29", "Hold"),
                    ReportData.ExpiryRow("Expired1", "Canned Food", "1", "Pantry", "2026-10-28", "Expired 1 day ago"),
                    ReportData.ExpiryRow("Expired2Second", "Canned Food", "1", "Pantry", "2026-10-27", "Expired 2 days ago"),
                ]));

        ReportColumnViewModel status = Column(viewModel, "Status");
        Assert.True(status.CanSort);

        viewModel.SortByColumnCommand.Execute(status);

        Assert.Equal(
            [
                "Expired10",
                "Expired2First",
                "Expired2Second",
                "Expired1",
                "Today",
                "Expires1",
                "Expires2",
                "Expires10",
                "UnparsedA",
                "UnparsedZ",
                "BlankFirst",
                "WhitespaceLast",
            ],
            ItemOrder(viewModel));

        viewModel.SortByColumnCommand.Execute(status);

        Assert.Equal(
            [
                "Expires10",
                "Expires2",
                "Expires1",
                "Today",
                "Expired1",
                "Expired2First",
                "Expired2Second",
                "Expired10",
                "UnparsedZ",
                "UnparsedA",
                "BlankFirst",
                "WhitespaceLast",
            ],
            ItemOrder(viewModel));
    }

    [Fact]
    public async Task SortByColumn_ConsumedAt_SortsByUtcInstantAcrossOffsetsWithTiesUnparsedAndBlanks()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.ConsumptionLog,
                [
                    ReportData.ConsumptionRow(string.Empty, "BlankFirst", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("2026-10-29 06:00 -05:00", "LatestUtc", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("Pending", "UnparsedZ", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("2026-10-29 12:00 +02:00", "TieOffsetPlus", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("2026-10-29 09:30 +00:00", "EarliestUtc", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("   ", "WhitespaceLast", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("Corrupt", "UnparsedA", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("2026-10-29 05:00 -05:00", "TieOffsetMinus", "Canned Food", "1", "Pantry"),
                ]));

        ReportColumnViewModel consumedAt = Column(viewModel, "Consumed at");
        Assert.True(consumedAt.CanSort);

        viewModel.SortByColumnCommand.Execute(consumedAt);

        Assert.Equal(
            [
                "EarliestUtc",
                "TieOffsetPlus",
                "TieOffsetMinus",
                "LatestUtc",
                "UnparsedA",
                "UnparsedZ",
                "BlankFirst",
                "WhitespaceLast",
            ],
            viewModel.Rows.Select(row => row.Cells[1].Text));

        viewModel.SortByColumnCommand.Execute(consumedAt);

        Assert.Equal(
            [
                "LatestUtc",
                "TieOffsetPlus",
                "TieOffsetMinus",
                "EarliestUtc",
                "UnparsedZ",
                "UnparsedA",
                "BlankFirst",
                "WhitespaceLast",
            ],
            viewModel.Rows.Select(row => row.Cells[1].Text));
    }

    [Fact]
    public async Task SortByColumn_MaintenanceStatus_BoundaryOverflowZeroNegativeAndWhitespace()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow("ZeroDays", "Lighting", "Shed", "2026-10-29", "Due in 0 days"),
                    ReportData.MaintenanceRow("TrimmedDue2", "Lighting", "Shed", "2026-10-31", "  Due in 2 days  "),
                    ReportData.MaintenanceRow("IntMaxOverdue", "Lighting", "Shed", "2026-10-01", "Overdue by 2147483647 days"),
                    ReportData.MaintenanceRow("NegativeDays", "Lighting", "Shed", "2026-10-29", "Overdue by -2 days"),
                    ReportData.MaintenanceRow("OverflowOverdue", "Lighting", "Shed", "2026-10-01", "Overdue by 2147483648 days"),
                    ReportData.MaintenanceRow("TrimmedToday", "Lighting", "Shed", "2026-10-29", "  Due today  "),
                    ReportData.MaintenanceRow("TrimmedOverdue1", "Lighting", "Shed", "2026-10-28", "  Overdue by 1 day  "),
                    ReportData.MaintenanceRow("Blank", "Lighting", "Shed", "2026-10-29", string.Empty),
                ]));

        ReportColumnViewModel status = Column(viewModel, "Status");
        viewModel.SortByColumnCommand.Execute(status);

        // OrdinalIgnoreCase ascending for unparsed rank 1:
        // "Due in 0 days" < "Overdue by -2 days" < "Overdue by 2147483648 days".
        Assert.Equal(
            [
                "IntMaxOverdue",
                "TrimmedOverdue1",
                "TrimmedToday",
                "TrimmedDue2",
                "ZeroDays",
                "NegativeDays",
                "OverflowOverdue",
                "Blank",
            ],
            ItemOrder(viewModel));

        viewModel.SortByColumnCommand.Execute(status);

        Assert.Equal(
            [
                "TrimmedDue2",
                "TrimmedToday",
                "TrimmedOverdue1",
                "IntMaxOverdue",
                "OverflowOverdue",
                "NegativeDays",
                "ZeroDays",
                "Blank",
            ],
            ItemOrder(viewModel));
    }

    [Fact]
    public async Task SortByColumn_ConsumedAt_DstFallbackSameWallClockTime_OrdersByUtcInstant()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.ConsumptionLog,
                [
                    ReportData.ConsumptionRow("2026-10-25 01:30 +00:00", "StandardTime", "Canned Food", "1", "Pantry"),
                    ReportData.ConsumptionRow("2026-10-25 01:30 +01:00", "SummerTime", "Canned Food", "1", "Pantry"),
                ]));

        ReportColumnViewModel consumedAt = Column(viewModel, "Consumed at");
        viewModel.SortByColumnCommand.Execute(consumedAt);

        Assert.Equal(
            ["SummerTime", "StandardTime"],
            viewModel.Rows.Select(row => row.Cells[1].Text));

        viewModel.SortByColumnCommand.Execute(consumedAt);

        Assert.Equal(
            ["StandardTime", "SummerTime"],
            viewModel.Rows.Select(row => row.Cells[1].Text));
    }

    [Fact]
    public async Task SortByColumn_ANullOrOutOfRangeColumn_IsIgnored()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        string[] naturalOrder = ItemOrder(viewModel);

        viewModel.SortByColumnCommand.Execute(null);

        // A column that claims an index the current report does not have.
        ReportColumnViewModel stale = new(
            99,
            "Ghost",
            10,
            ReportCellAlignment.Left,
            viewModel.SortByColumnCommand,
            canSort: true);
        viewModel.SortByColumnCommand.Execute(stale);

        Assert.Equal(naturalOrder, ItemOrder(viewModel));
        Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
    }

    [Fact]
    public async Task SortByColumn_DuringAnExport_IgnoresTheDirectCallAndLeavesTheSnapshotAlone()
    {
        FakeReportPdfExporter exporter = new()
        {
            Gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService { BuildReport = (_, _) => ReportData.Create(rows: ItemsRows()) },
            exporter,
            files);
        await WaitForLoadAsync(viewModel);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        string[] sortedByItem = ItemOrder(viewModel);
        Assert.Equal(["apple", "Banana", "Cherry"], sortedByItem);

        Task export = viewModel.ExportPdfCommand.ExecuteAsync(null);
        await exporter.Started.Task;

        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.SortByColumnCommand.CanExecute(Column(viewModel, "Type")));

        // Bypass CanExecute the way a direct caller can, and prove the method
        // itself refuses to re-sort a snapshot that an export is writing. The
        // command calls its delegate without consulting CanExecute.
        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Type"));

        Assert.Equal(sortedByItem, ItemOrder(viewModel));

        ReportColumnViewModel item = Column(viewModel, "Item");
        Assert.True(item.IsSorted);
        Assert.False(item.SortDescending);
        Assert.Equal("▲", item.SortIndicator);
        Assert.False(Column(viewModel, "Type").IsSorted);

        exporter.Gate.TrySetResult(true);
        await export;

        Assert.False(viewModel.IsBusy);

        // Once the export finishes the same direct call sorts again.
        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Type"));
        Assert.True(Column(viewModel, "Type").IsSorted);
    }

    [Fact]
    public async Task SortByColumn_AnEmptyReport_LeavesTheColumnsAndRowsCoherent()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ReportData.Create());

        string[] headers = viewModel.Columns.Select(column => column.Text).ToArray();
        Assert.Equal(["Item", "Item ID", "Type", "Quantity", "Container", "Container ID"], headers);
        Assert.Empty(viewModel.Rows);
        Assert.True(viewModel.IsEmpty);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Quantity"));

        Assert.Empty(viewModel.Rows);
        Assert.Equal(headers, viewModel.Columns.Select(column => column.Text));

        ReportColumnViewModel quantity = Column(viewModel, "Quantity");
        Assert.True(quantity.IsSorted);
        Assert.False(quantity.SortDescending);
        Assert.Equal("▲", quantity.SortIndicator);
        Assert.True(viewModel.IsEmpty);

        // Reversing an empty report is just as safe.
        viewModel.SortByColumnCommand.Execute(quantity);

        Assert.Empty(viewModel.Rows);
        Assert.True(quantity.SortDescending);
        Assert.Equal("▼", quantity.SortIndicator);
        Assert.True(viewModel.IsEmpty);
    }

    [Fact]
    public async Task SortByColumn_ItemId_SortsTheGuidTextInBothDirections()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.ItemRow("Third", "Canned Food", "1", "Home", itemId: 3),
            ReportData.ItemRow("First", "Canned Food", "1", "Home", itemId: 1),
            ReportData.ItemRow("Second", "Canned Food", "1", "Home", itemId: 2),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item ID"));

        Assert.Equal(["First", "Second", "Third"], ItemOrder(viewModel));
        Assert.Equal(
            [ReportData.IdText(1), ReportData.IdText(2), ReportData.IdText(3)],
            viewModel.Rows.Select(row => row.Cells[1].Text));

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item ID"));

        Assert.Equal(["Third", "Second", "First"], ItemOrder(viewModel));
        Assert.Equal(
            [ReportData.IdText(3), ReportData.IdText(2), ReportData.IdText(1)],
            viewModel.Rows.Select(row => row.Cells[1].Text));
    }

    [Fact]
    public async Task SortByColumn_ContainerId_SortsTheGuidTextInBothDirections()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.ItemRow("C", "Canned Food", "1", "Home / C", itemId: 1, containerId: 3),
            ReportData.ItemRow("A", "Canned Food", "1", "Home / A", itemId: 2, containerId: 1),
            ReportData.ItemRow("B", "Canned Food", "1", "Home / B", itemId: 3, containerId: 2),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Container ID"));

        Assert.Equal(["A", "B", "C"], ItemOrder(viewModel));
        Assert.Equal(
            [ReportData.IdText(1), ReportData.IdText(2), ReportData.IdText(3)],
            viewModel.Rows.Select(row => row.Cells[5].Text));

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Container ID"));

        Assert.Equal(["C", "B", "A"], ItemOrder(viewModel));
    }

    [Fact]
    public async Task SortByColumn_MaintenanceDate_SortsTheIsoDatesChronologically()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                ReportKind.MaintenanceDue,
                [
                    ReportData.MaintenanceRow("Fan", "Lighting", "Home / Shed", "2026-01-10", "Overdue by 1 day"),
                    ReportData.MaintenanceRow("Boiler", "Heating", "Home / Shed", "2026-01-02", "Overdue by 2 days"),
                    ReportData.MaintenanceRow("Pump", "Water", "Home / Garden", "2026-02-01", "Due in 3 days"),
                ]));

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Maintenance date"));

        // The column stores yyyy-MM-dd text, so an ordinal text sort is also
        // the chronological order the dated reports promise.
        Assert.Equal(
            ["2026-01-02", "2026-01-10", "2026-02-01"],
            viewModel.Rows.Select(row => row.Cells[5].Text));
    }

    [Fact]
    public async Task ExportPdf_AfterSorting_WritesTheVisibleRowOrder()
    {
        InventoryReport report = ReportData.Create(rows: ItemsRows());
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService { BuildReport = (_, _) => report },
            exporter,
            files);
        await WaitForLoadAsync(viewModel);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        FakeReportPdfExporter.ExportCall call = Assert.Single(exporter.Exports);
        Assert.NotSame(report, call.Report);
        Assert.Equal(
            ["apple", "Banana", "Cherry"],
            call.Report.Rows.Select(row => row.Cells[0]));
    }

    [Fact]
    public async Task Refresh_AfterSorting_KeepsTheSort()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(kind, ItemsRows()),
        };
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(2, service.Requests.Count);
        Assert.Equal(["Cherry", "Banana", "apple"], ItemOrder(viewModel));

        ReportColumnViewModel item = Column(viewModel, "Item");
        Assert.True(item.IsSorted);
        Assert.True(item.SortDescending);
        Assert.Equal("▼", item.SortIndicator);
    }

    [Fact]
    public async Task SelectingAnotherReport_AfterSorting_ResetsTheSort()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(kind, ItemsRows()),
        };
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));
        Assert.Equal(["apple", "Banana", "Cherry"], ItemOrder(viewModel));

        viewModel.SelectedReport = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ExpiringSoon);
        await WaitForTitleAsync(viewModel, "Upcoming expiry");

        Assert.All(viewModel.Columns, column => Assert.False(column.IsSorted));
        Assert.All(
            viewModel.Columns,
            column => Assert.Equal(string.Empty, column.SortIndicator));
        Assert.Equal(["Cherry", "apple", "Banana"], ItemOrder(viewModel));
    }

    [Fact]
    public async Task SortByColumn_SortingOverdueRows_KeepsTheirEmphasisAndRecomputesZebraRows()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
        [
            ReportData.OverdueItemRow("Beans", "Canned Food", "1", "Home"),
            ReportData.ItemRow("Apples", "Dry Goods", "2", "Home"),
            ReportData.OverdueItemRow("Corn", "Snacks", "3", "Home"),
        ]);

        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        Assert.Equal(["Apples", "Beans", "Corn"], ItemOrder(viewModel));
        Assert.False(viewModel.Rows[0].IsOverdue);
        Assert.False(viewModel.Rows[0].IsAlternate);
        Assert.True(viewModel.Rows[1].IsOverdue);
        Assert.True(viewModel.Rows[1].IsAlternate);
        Assert.True(viewModel.Rows[2].IsOverdue);
        Assert.False(viewModel.Rows[2].IsAlternate);
    }

    [Fact]
    public async Task ResizeColumn_ChangesTheHeaderWidthAndItsRowCellsReadTheSameColumn()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        ReportColumnViewModel item = Column(viewModel, "Item");
        double initialWidth = item.Width;

        viewModel.ResizeColumn(item, 40);

        Assert.Equal(initialWidth + 40, item.Width);

        // Row cells have no width of their own: they read the header instance,
        // so a resize reaches every realised cell without rebuilding the rows.
        Assert.Same(item, viewModel.Rows[0].Cells[item.Index].Column);

        viewModel.ResizeColumn(item, -15);

        Assert.Equal(initialWidth + 25, item.Width);
    }

    [Fact]
    public async Task ResizeColumn_ClampsTheWidthBetweenTheMinimumAndMaximum()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        ReportColumnViewModel item = Column(viewModel, "Item");

        viewModel.ResizeColumn(item, -10_000);

        Assert.Equal(60, item.Width);

        viewModel.ResizeColumn(item, 10_000);

        Assert.Equal(800, item.Width);
    }

    [Fact]
    public async Task ResizeColumn_ANullOrForeignColumn_IsIgnored()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        double[] widths = viewModel.Columns.Select(column => column.Width).ToArray();

        ReportColumnViewModel foreign = new(
            0,
            "Item",
            widths[0],
            ReportCellAlignment.Left,
            viewModel.SortByColumnCommand,
            canSort: true);

        viewModel.ResizeColumn(null, 40);
        viewModel.ResizeColumn(foreign, 40);

        Assert.Equal(widths, viewModel.Columns.Select(column => column.Width));
        Assert.Equal(widths[0], foreign.Width);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task ResizeColumn_ANonFiniteDelta_IsIgnored(double deltaX)
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        double[] widths = viewModel.Columns.Select(column => column.Width).ToArray();

        viewModel.ResizeColumn(Column(viewModel, "Item"), deltaX);

        Assert.Equal(widths, viewModel.Columns.Select(column => column.Width));
        Assert.All(widths, width => Assert.True(double.IsFinite(width)));
    }

    [Fact]
    public async Task ResizeColumn_ThenSorting_KeepsTheWidthAndTheHeaderInstance()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        ReportColumnViewModel item = Column(viewModel, "Item");
        double resizedWidth = item.Width + 40;
        viewModel.ResizeColumn(item, 40);

        viewModel.SortByColumnCommand.Execute(item);

        Assert.Equal(["apple", "Banana", "Cherry"], ItemOrder(viewModel));

        // Sorting updates the header instances in place, so the width survives.
        Assert.Same(item, Column(viewModel, "Item"));
        Assert.Equal(resizedWidth, Column(viewModel, "Item").Width);
    }

    [Fact]
    public async Task Refresh_AfterResizing_KeepsTheDraggedWidth()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(kind, ItemsRows()),
        };
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        double resizedWidth = Column(viewModel, "Item").Width + 40;
        viewModel.ResizeColumn(Column(viewModel, "Item"), 40);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(2, service.Requests.Count);
        Assert.Equal(resizedWidth, Column(viewModel, "Item").Width);

        // A later drag is stored too, and the other columns keep their weighted
        // starting width rather than being scaled around the dragged one.
        double quantity = Column(viewModel, "Quantity").Width;
        viewModel.ResizeColumn(Column(viewModel, "Item"), 10);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(resizedWidth + 10, Column(viewModel, "Item").Width);
        Assert.Equal(quantity, Column(viewModel, "Quantity").Width);
    }

    [Fact]
    public async Task SelectingAnotherReport_ResetsTheDraggedWidth()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(kind, ItemsRows()),
        };
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        double initialItemsWidth = Column(viewModel, "Item").Width;
        viewModel.ResizeColumn(Column(viewModel, "Item"), 40);
        Assert.NotEqual(initialItemsWidth, Column(viewModel, "Item").Width);

        viewModel.SelectedReport = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ExpiringSoon);
        await WaitForTitleAsync(viewModel, "Upcoming expiry");

        Assert.NotEqual(initialItemsWidth + 40, Column(viewModel, "Item").Width);

        viewModel.SelectedReport = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ItemsByContainer);
        await WaitForTitleAsync(viewModel, "Items by container");

        Assert.Equal(initialItemsWidth, Column(viewModel, "Item").Width);
    }

    [Fact]
    public async Task ResizeColumn_DoesNotChangeTheReportsColumnWeightsForTheExporter()
    {
        InventoryReport report = ReportData.Create(rows: ItemsRows());
        double[] weights = report.Columns.Select(column => column.Width).ToArray();
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService { BuildReport = (_, _) => report },
            exporter,
            files);
        await WaitForLoadAsync(viewModel);

        double resizedWidth = Column(viewModel, "Item").Width + 40;
        viewModel.ResizeColumn(Column(viewModel, "Item"), 40);
        Assert.Equal(resizedWidth, Column(viewModel, "Item").Width);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        // The PDF keeps the service's weighted layout; the dragged on-screen
        // width is a window-session concern only.
        FakeReportPdfExporter.ExportCall call = Assert.Single(exporter.Exports);
        Assert.Same(report, call.Report);
        Assert.Equal(weights, call.Report.Columns.Select(column => column.Width));
    }

    [Fact]
    public async Task GetColumnCellTexts_ValidColumn_ReturnsAllNaturalRowsInNaturalOrder()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(
            ReportData.Create(
                rows:
                [
                    ReportData.ItemRow("Cherry", "Snacks", "10", "Home / Shed"),
                    ReportData.ItemRow("apple", "Dry Goods", "2", "Home / Pantry"),
                    new ReportRow(["ShortRow"]),
                ]));

        // Sorting changes Rows, but GetColumnCellTexts always reads _naturalRows.
        viewModel.SortByColumnCommand.Execute(Column(viewModel, "Item"));

        Assert.Equal(
            ["Cherry", "apple", "ShortRow"],
            viewModel.GetColumnCellTexts(Column(viewModel, "Item")));
        Assert.Equal(
            ["Home / Shed", "Home / Pantry", string.Empty],
            viewModel.GetColumnCellTexts(Column(viewModel, "Container")));
    }

    [Fact]
    public async Task GetColumnCellTexts_NullForeignOrOutOfRangeColumn_ReturnsEmpty()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());

        ReportColumnViewModel foreignValidIndex = new(
            0,
            "Item",
            100,
            ReportCellAlignment.Left,
            viewModel.SortByColumnCommand,
            canSort: true);
        ReportColumnViewModel negativeIndex = new(
            -1,
            "Item",
            100,
            ReportCellAlignment.Left,
            viewModel.SortByColumnCommand,
            canSort: true);
        ReportColumnViewModel outOfRangeIndex = new(
            99,
            "Ghost",
            100,
            ReportCellAlignment.Left,
            viewModel.SortByColumnCommand,
            canSort: true);

        Assert.Empty(viewModel.GetColumnCellTexts(null));
        Assert.Empty(viewModel.GetColumnCellTexts(foreignValidIndex));
        Assert.Empty(viewModel.GetColumnCellTexts(negativeIndex));
        Assert.Empty(viewModel.GetColumnCellTexts(outOfRangeIndex));
    }

    [Fact]
    public async Task AutoFitColumn_ExpandsShrinksCeilsAndClampsWidth()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        ReportColumnViewModel item = Column(viewModel, "Item");

        viewModel.AutoFitColumn(item, 420.2);
        Assert.Equal(421, item.Width);

        viewModel.AutoFitColumn(item, 95.1);
        Assert.Equal(96, item.Width);

        viewModel.AutoFitColumn(item, 12.5);
        Assert.Equal(60, item.Width);

        viewModel.AutoFitColumn(item, -10);
        Assert.Equal(60, item.Width);

        viewModel.AutoFitColumn(item, 4500.7);
        Assert.Equal(4000, item.Width);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task AutoFitColumn_NonFiniteWidth_IsIgnored(double desiredWidth)
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        double[] widths = viewModel.Columns.Select(column => column.Width).ToArray();

        viewModel.AutoFitColumn(Column(viewModel, "Item"), desiredWidth);

        Assert.Equal(widths, viewModel.Columns.Select(column => column.Width));
    }

    [Fact]
    public async Task AutoFitColumn_NullOrForeignColumn_IsIgnored()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        double[] widths = viewModel.Columns.Select(column => column.Width).ToArray();

        ReportColumnViewModel foreign = new(
            0,
            "Item",
            widths[0],
            ReportCellAlignment.Left,
            viewModel.SortByColumnCommand,
            canSort: true);

        viewModel.AutoFitColumn(null, 500);
        viewModel.AutoFitColumn(foreign, 500);

        Assert.Equal(widths, viewModel.Columns.Select(column => column.Width));
        Assert.Equal(widths[0], foreign.Width);
    }

    [Fact]
    public async Task AutoFitColumn_SurvivesSortAndRefresh_AndResetsWhenSwitchingReports()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(kind, ItemsRows()),
        };
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        ReportColumnViewModel item = Column(viewModel, "Item");
        double initialWidth = item.Width;

        viewModel.AutoFitColumn(item, 520);
        Assert.Equal(520, item.Width);

        viewModel.SortByColumnCommand.Execute(item);
        Assert.Same(item, Column(viewModel, "Item"));
        Assert.Equal(520, Column(viewModel, "Item").Width);

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(520, Column(viewModel, "Item").Width);

        viewModel.SelectedReport = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ExpiringSoon);
        await WaitForTitleAsync(viewModel, "Upcoming expiry");

        Assert.NotEqual(520, Column(viewModel, "Item").Width);

        viewModel.SelectedReport = viewModel.ReportChoices.Single(
            candidate => candidate.Kind == ReportKind.ItemsByContainer);
        await WaitForTitleAsync(viewModel, "Items by container");

        Assert.Equal(initialWidth, Column(viewModel, "Item").Width);
    }

    [Fact]
    public async Task AutoFitColumn_DoesNotChangeTheReportsColumnWeightsForTheExporter()
    {
        InventoryReport report = ReportData.Create(rows: ItemsRows());
        double[] weights = report.Columns.Select(column => column.Width).ToArray();
        FakeReportPdfExporter exporter = new();
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService { BuildReport = (_, _) => report },
            exporter,
            files);
        await WaitForLoadAsync(viewModel);

        viewModel.AutoFitColumn(Column(viewModel, "Item"), 1200);
        Assert.Equal(1200, Column(viewModel, "Item").Width);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        FakeReportPdfExporter.ExportCall call = Assert.Single(exporter.Exports);
        Assert.Same(report, call.Report);
        Assert.Equal(weights, call.Report.Columns.Select(column => column.Width));
    }

    [Fact]
    public async Task ResizeColumn_AfterWideAutoFit_ShrinksSmoothlyWithoutSnappingToNormalMax()
    {
        ReportsViewModel viewModel = await CreateLoadedAsync(ItemsRows());
        ReportColumnViewModel item = Column(viewModel, "Item");
        ReportColumnViewModel container = Column(viewModel, "Container");

        viewModel.AutoFitColumn(item, 1500);
        Assert.Equal(1500, item.Width);

        // Dragging narrower shrinks from 1500 instead of snapping to 800.
        viewModel.ResizeColumn(item, -100);
        Assert.Equal(1400, item.Width);

        // Normal columns (width <= 800) keep the [60, 800] clamp.
        viewModel.ResizeColumn(container, 10_000);
        Assert.Equal(800, container.Width);

        viewModel.ResizeColumn(container, -10_000);
        Assert.Equal(60, container.Width);
    }

    private static IReadOnlyList<ReportRow> ItemsRows() =>
    [
        ReportData.ItemRow("Cherry", "Snacks", "10", "Home / Shed"),
        ReportData.ItemRow("apple", "Dry Goods", "2", "Home / Pantry"),
        ReportData.ItemRow("Banana", "Canned Food", string.Empty, "Home / Pantry"),
    ];

    private static ReportColumnViewModel Column(ReportsViewModel viewModel, string header) =>
        viewModel.Columns.Single(column => column.Text == header);

    private static string[] ItemOrder(ReportsViewModel viewModel) =>
        viewModel.Rows.Select(row => row.Cells[0].Text).ToArray();

    private static async Task<ReportsViewModel> CreateLoadedAsync(
        IReadOnlyList<ReportRow> rows) =>
        await CreateLoadedAsync(ReportData.Create(rows: rows));

    private static async Task<ReportsViewModel> CreateLoadedAsync(InventoryReport report)
    {
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService { BuildReport = (_, _) => report });
        await WaitForLoadAsync(viewModel);
        return viewModel;
    }

    private static async Task AssertExportFailureAsync(Exception failure, string expectedMessage)
    {
        FakeReportPdfExporter exporter = new() { Failure = failure };
        FakeFilePickerService files = new() { SaveReportPath = "report.pdf" };
        FakeConfirmationService confirmations = new();
        ReportsViewModel viewModel = Create(
            new FakeInventoryReportService(),
            exporter,
            files,
            confirmations);
        await WaitForLoadAsync(viewModel);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        Assert.Single(exporter.Exports);
        Assert.Equal(expectedMessage, viewModel.ErrorMessage);
        Assert.Equal("Export failed.", viewModel.StatusMessage);
        FakeConfirmationService.MessageRequest error = Assert.Single(confirmations.Errors);
        Assert.Equal("Export failed", error.Title);
        Assert.Equal(expectedMessage, error.Message);
        Assert.False(viewModel.IsExporting);
        Assert.True(viewModel.CanExport);
    }

    [Fact]
    public async Task ReportChoices_IncludeTheConsumptionLog()
    {
        FakeInventoryReportService service = new();
        ReportsViewModel viewModel = Create(service);
        await WaitForLoadAsync(viewModel);

        ReportChoice choice = Assert.Single(
            viewModel.ReportChoices,
            candidate => candidate.Kind == ReportKind.ConsumptionLog);
        Assert.Equal("Consumption log", choice.DisplayName);
    }

    [Fact]
    public async Task SelectingTheConsumptionLog_LoadsItsSnapshotAndKeepsItsColumns()
    {
        FakeInventoryReportService service = new()
        {
            BuildReport = (kind, _) => ReportData.Create(
                kind,
                [
                    new ReportRow(
                    [
                        "2026-10-29 13:00",
                        "Beans",
                        ReportData.IdText(1),
                        "Canned Food",
                        "2.5",
                        "Pantry",
                        ReportData.IdText(2),
                    ]),
                ],
                scope: "All consumption history"),
        };

        ReportsViewModel viewModel = Create(service, initialKind: ReportKind.ConsumptionLog);
        await WaitForLoadAsync(viewModel);

        Assert.Equal(ReportKind.ConsumptionLog, viewModel.SelectedReport!.Kind);
        Assert.Equal("Consumption log", viewModel.Title);
        Assert.Equal("All consumption history", viewModel.Scope);
        Assert.Equal(
            ["Consumed at", "Item", "Item ID", "Type", "Quantity", "Container", "Container ID"],
            viewModel.Columns.Select(column => column.Text));
        Assert.Equal("2.5", Assert.Single(viewModel.Rows).Cells[4].Text);
        Assert.True(viewModel.CanExport);
        Assert.Equal(ReportKind.ConsumptionLog, Assert.Single(service.Requests).Kind);
    }

    private static ReportsViewModel Create(
        FakeInventoryReportService reports,
        FakeReportPdfExporter? exporter = null,
        FakeFilePickerService? files = null,
        FakeConfirmationService? confirmations = null,
        Guid? scopeContainerId = null,
        ReportKind initialKind = ReportKind.ItemsByContainer) =>
        new(
            reports,
            exporter ?? new FakeReportPdfExporter(),
            files ?? new FakeFilePickerService(),
            confirmations ?? new FakeConfirmationService(),
            ActiveDatabasePath,
            [RecentDatabasePath],
            scopeContainerId,
            initialKind);

    private static Task WaitForLoadAsync(ReportsViewModel viewModel) =>
        TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(viewModel.IsLoading),
            () => !viewModel.IsLoading);

    private static Task WaitForErrorAsync(ReportsViewModel viewModel) =>
        TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(viewModel.HasError),
            () => viewModel.HasError);

    private static Task WaitForTitleAsync(ReportsViewModel viewModel, string title) =>
        TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(viewModel.Title),
            () => viewModel.Title == title);
}
