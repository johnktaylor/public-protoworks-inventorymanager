using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Reports;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// Read-only Reports window: choose one report, refresh it, and export the
/// current snapshot as a PDF. The database is read only from this window.
/// </summary>
public sealed partial class ReportsViewModel : ObservableObject
{
    /// <summary>The table and PDF use one fixed width; column weights scale into it.</summary>
    private const double TableWidth = 760;

    /// <summary>Minimum width for a column after dragging or auto-fitting.</summary>
    private const double MinimumColumnWidth = 60;

    /// <summary>
    /// Upper bound for one column when dragged by its header separator. The
    /// table scrolls horizontally, so a wide column is not rebalanced against
    /// its neighbours.
    /// </summary>
    private const double MaximumColumnWidth = 800;

    /// <summary>
    /// Upper bound for one column when auto-fitted by double-clicking its
    /// header separator.
    /// </summary>
    internal const double MaximumAutoFitColumnWidth = 4000;

    private static readonly ReportChoice[] AllReportChoices =
    [
        new(ReportKind.ItemsByContainer, "Items by container"),
        new(ReportKind.MaintenanceDue, "Upcoming maintenance"),
        new(ReportKind.ExpiringSoon, "Upcoming expiry"),
        new(ReportKind.ItemResupply, "Item resupply"),
        new(ReportKind.ConsumptionLog, "Consumption log"),
    ];

    private readonly IInventoryReportService _reports;
    private readonly IReportPdfExporter _exporter;
    private readonly IFilePickerService _files;
    private readonly IConfirmationService _confirmations;
    private readonly string? _activeDatabasePath;
    private readonly IReadOnlyList<string> _knownDatabasePaths;
    private readonly Guid? _scopeContainerId;

    private InventoryReport? _report;

    /// <summary>
    /// The service's natural row order. Every render sorts from this list rather
    /// than from the previous sorted result, so ties and repeated direction
    /// changes stay stable.
    /// </summary>
    private IReadOnlyList<ReportRow> _naturalRows = [];

    private int? _sortColumnIndex;
    private bool _sortDescending;

    /// <summary>
    /// Widths the user dragged or auto-fitted, keyed by header text: the value a
    /// built column exposes as <see cref="ReportColumnViewModel.Text"/>. They
    /// last for the window session and across a refresh of the same report, and
    /// are cleared when another report is selected.
    /// </summary>
    private readonly Dictionary<string, double> _columnWidths = new(StringComparer.Ordinal);

    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _exportCancellation;
    private int _loadVersion;
    private bool _suppressReportSelection;

    public ReportsViewModel(
        IInventoryReportService reports,
        IReportPdfExporter exporter,
        IFilePickerService files,
        IConfirmationService confirmations,
        string? activeDatabasePath,
        IReadOnlyList<string> knownDatabasePaths,
        Guid? scopeContainerId,
        ReportKind initialKind)
    {
        _reports = reports;
        _exporter = exporter;
        _files = files;
        _confirmations = confirmations;
        _activeDatabasePath = activeDatabasePath;
        _knownDatabasePaths = knownDatabasePaths;
        _scopeContainerId = scopeContainerId;

        // Suppress the selection callback so the constructor does not start a
        // second load through the generated property setter.
        _suppressReportSelection = true;
        SelectedReport = AllReportChoices.FirstOrDefault(choice => choice.Kind == initialKind)
            ?? AllReportChoices[0];
        _suppressReportSelection = false;

        _ = ReloadAsync();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public IReadOnlyList<ReportChoice> ReportChoices => AllReportChoices;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public string EmptyMessage => "No items match this report.";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsEmpty => HasReport && !IsBusy && !HasError && Rows.Count == 0;

    public bool CanExport => HasReport && !IsBusy;

    public event Action? CloseRequested;

    [ObservableProperty]
    public partial ReportChoice? SelectedReport { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Scope { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GeneratedAtText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ReportColumnViewModel> Columns { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyCanExecuteChangedFor(nameof(ExportPdfCommand))]
    public partial IReadOnlyList<ReportRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyCanExecuteChangedFor(nameof(ExportPdfCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(SortByColumnCommand))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyPropertyChangedFor(nameof(IsReportSelectorEnabled))]
    [NotifyCanExecuteChangedFor(nameof(ExportPdfCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(SortByColumnCommand))]
    public partial bool IsExporting { get; set; }

    /// <summary>
    /// Busy while either a reload or an export is running, so neither operation
    /// can clear the other's busy state.
    /// </summary>
    public bool IsBusy => IsLoading || IsExporting;

    public bool IsReportSelectorEnabled => !IsExporting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyCanExecuteChangedFor(nameof(ExportPdfCommand))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyCanExecuteChangedFor(nameof(ExportPdfCommand))]
    public partial bool HasReport { get; set; }

    partial void OnSelectedReportChanged(ReportChoice? value)
    {
        if (_suppressReportSelection)
        {
            return;
        }

        // The selector is disabled while exporting, but guard anyway: a reload
        // must not clear the snapshot an export is writing. Only a selection
        // that will actually reload changes the report and its columns; a
        // refresh of the same report keeps the sort.
        if (value is not null && !IsExporting)
        {
            _sortColumnIndex = null;
            _sortDescending = false;

            // Widths belong to one report: a different table starts from its
            // own weighted layout. A refresh of the same report keeps them.
            _columnWidths.Clear();

            _ = ReloadAsync();
        }
    }

    /// <summary>
    /// Sorts the snapshot client-side. A second click on the same column
    /// reverses the direction; a click on another column starts ascending.
    /// The header cells are updated in place so the clicked button keeps its
    /// keyboard focus and can be reversed again with Space or Enter.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReload))]
    private void SortByColumn(ReportColumnViewModel? column)
    {
        // CanExecute already blocks a click while busy; guard here as well so a
        // direct call can never re-sort a snapshot that is being replaced.
        if (IsBusy)
        {
            return;
        }

        if (column is null
            || !column.CanSort
            || _report is null
            || column.Index < 0
            || column.Index >= _report.Columns.Count)
        {
            return;
        }

        if (_sortColumnIndex == column.Index)
        {
            _sortDescending = !_sortDescending;
        }
        else
        {
            _sortColumnIndex = column.Index;
            _sortDescending = false;
        }

        foreach (ReportColumnViewModel header in Columns)
        {
            header.IsSorted = header.Index == _sortColumnIndex;
            header.SortDescending = header.IsSorted && _sortDescending;
        }

        RenderRows();
    }

    /// <summary>
    /// Resizes one on-screen column by a drag delta. Only a column from the
    /// current report can be resized, and the width is clamped so a column can
    /// never collapse or swallow the whole table. The PDF keeps its own weighted
    /// layout and never uses these widths.
    /// </summary>
    public void ResizeColumn(ReportColumnViewModel? column, double deltaX)
    {
        // A drag can report a non-finite delta, which Math.Clamp would pass
        // through and leave a NaN or infinite width behind, blanking the column
        // and the table's scroll extent.
        if (!double.IsFinite(deltaX))
        {
            return;
        }

        // The header instances are identity tokens: only the columns this view
        // model built can be resized, never an equal-looking copy.
        if (column is null || !Columns.Any(existing => ReferenceEquals(existing, column)))
        {
            return;
        }

        // Preserve a wider auto-fitted column so dragging it narrower shrinks
        // smoothly instead of snapping back to MaximumColumnWidth.
        double effectiveMax = Math.Max(MaximumColumnWidth, column.Width);
        double width = Math.Clamp(column.Width + deltaX, MinimumColumnWidth, effectiveMax);

        column.Width = width;

        // The same header text that ColumnWidth later reads, so a refresh keeps
        // the dragged width.
        _columnWidths[column.Text] = width;
    }

    /// <summary>
    /// Returns every row's text for <paramref name="column"/> across the full
    /// natural snapshot, including rows not currently realised by the view.
    /// </summary>
    public IReadOnlyList<string> GetColumnCellTexts(ReportColumnViewModel? column)
    {
        if (column is null
            || column.Index < 0
            || !Columns.Any(existing => ReferenceEquals(existing, column)))
        {
            return [];
        }

        List<string> texts = new(_naturalRows.Count);

        foreach (ReportRow row in _naturalRows)
        {
            texts.Add(CellText(row, column.Index));
        }

        return texts;
    }

    /// <summary>
    /// Applies a measured auto-fit width to <paramref name="column"/>, clamped
    /// to <see cref="MinimumColumnWidth"/> and <see cref="MaximumAutoFitColumnWidth"/>,
    /// without altering the underlying report weights used for PDF export.
    /// </summary>
    public void AutoFitColumn(ReportColumnViewModel? column, double desiredWidth)
    {
        if (!double.IsFinite(desiredWidth)
            || column is null
            || !Columns.Any(existing => ReferenceEquals(existing, column)))
        {
            return;
        }

        double width = Math.Clamp(
            Math.Ceiling(desiredWidth),
            MinimumColumnWidth,
            MaximumAutoFitColumnWidth);

        column.Width = width;
        _columnWidths[column.Text] = width;
    }

    [RelayCommand(CanExecute = nameof(CanReload))]
    private async Task RefreshAsync() => await ReloadAsync();

    [RelayCommand(CanExecute = nameof(CanExportPdf))]
    private async Task ExportPdfAsync()
    {
        // Capture one snapshot up front so the suggested file name and the
        // exported document are the same report even if the picker runs long.
        InventoryReport? report = _report;

        if (report is null)
        {
            return;
        }

        CancellationTokenSource exportCancellation = new();
        _exportCancellation = exportCancellation;

        // Read the token before awaiting the picker. The window can close while
        // the picker is open, and this continuation must never touch the source
        // again, so only the captured token crosses that await.
        CancellationToken exportToken = exportCancellation.Token;

        IsExporting = true;
        ErrorMessage = null;
        StatusMessage = "Choose where to save the report…";

        // Set only once the file is on disk, so the success confirmation below
        // runs for a written report and never for a failed one.
        string? exportedPath = null;

        try
        {
            string? path;

            try
            {
                path = await _files.PickSaveReportAsync(SuggestedFileName(report));
            }
            catch (InvalidOperationException)
            {
                // Only the picker throws this, for a location that is not a
                // local file. It must become an inline message, never an
                // unhandled command. A Skia failure must not land here.
                await ReportErrorAsync("Export failed", "Only local files can be used.");
                return;
            }

            if (path is null)
            {
                StatusMessage = string.Empty;
                return;
            }

            if (_report is null)
            {
                // A reload cleared the snapshot while the picker was open.
                StatusMessage = "The report is no longer available. Refresh and try again.";
                return;
            }

            StatusMessage = "Exporting the report…";

            await _exporter.ExportAsync(
                report,
                path,
                _activeDatabasePath,
                _knownDatabasePaths,
                exportToken);

            StatusMessage = $"Exported to {Path.GetFileName(path)}.";
            exportedPath = path;
        }
        catch (OperationCanceledException)
        {
            // The window closed while the report was rendering.
            StatusMessage = string.Empty;
        }
        catch (InventoryFileException exception)
        {
            await ReportErrorAsync("Export failed", exception.Message);
        }
        catch (InventoryRuleException exception)
        {
            await ReportErrorAsync("Export failed", exception.Message);
        }
        catch (UnauthorizedAccessException)
        {
            await ReportErrorAsync("Export failed", "Access to the selected location was denied.");
        }
        catch (IOException)
        {
            await ReportErrorAsync(
                "Export failed",
                "The report could not be written. Check that the file is not in use and try again.");
        }
        catch (Exception)
        {
            await ReportErrorAsync(
                "Export failed",
                "The report could not be written. Try another location.");
        }
        finally
        {
            if (ReferenceEquals(_exportCancellation, exportCancellation))
            {
                _exportCancellation = null;
            }

            exportCancellation.Dispose();
            IsExporting = false;
        }

        // Deliberately outside the try above: the PDF is already written, so a
        // confirmation that fails (for example because the window is closing)
        // must not be reported as an export failure.
        if (exportedPath is not null)
        {
            await ShowExportedMessageAsync(exportedPath);
        }
    }

    /// <summary>
    /// Confirms a written export. The dialog is a courtesy and its failure does
    /// not change the outcome: <see cref="StatusMessage"/> already reports the
    /// export and no error banner is raised.
    /// </summary>
    private async Task ShowExportedMessageAsync(string path)
    {
        try
        {
            await _confirmations.ShowMessageAsync(
                "Report exported",
                $"Wrote the report to:\n{path}");
        }
        catch
        {
            // Showing a dialog can fail for several reasons while the owner is
            // closing; none of them means the export did not happen.
        }
    }

    [RelayCommand]
    private void Close()
    {
        CancelPendingWork();
        CloseRequested?.Invoke();
    }

    /// <summary>
    /// Stops any in-flight load or export. Safe to call more than once, from the
    /// Close command, the window's Closing event, and dispose paths.
    /// </summary>
    public void CancelPendingWork()
    {
        CancellationTokenSource? load = _loadCancellation;
        _loadCancellation = null;
        Cancel(load);

        // Only signal the export; its own finally disposes the source. Disposing
        // it here would leave the still-running export reading a dead source.
        CancellationTokenSource? export = _exportCancellation;

        if (ReferenceEquals(_exportCancellation, export))
        {
            _exportCancellation = null;
        }

        Cancel(export);
    }

    private bool CanExportPdf() => CanExport;

    private bool CanReload() => !IsBusy;

    private async Task ReloadAsync()
    {
        // Start a new source so a superseded load can be cancelled without
        // touching the one this call owns. Each load disposes its own source.
        CancellationTokenSource current = new();
        CancellationTokenSource? previous = _loadCancellation;
        _loadCancellation = current;
        Cancel(previous);

        // A quick second selection must win over a slow first query. Only the
        // newest request may apply its result or clear the busy state.
        int version = ++_loadVersion;

        ClearReport();

        IsLoading = true;
        ErrorMessage = null;
        StatusMessage = "Generating the report…";

        try
        {
            ReportKind kind = SelectedReport?.Kind ?? ReportKind.ItemsByContainer;

            InventoryReport report = await _reports.BuildAsync(
                kind,
                _scopeContainerId,
                current.Token);

            if (version == _loadVersion)
            {
                ApplyReport(report);
            }
        }
        catch (OperationCanceledException)
        {
            // The window or database went away while the query was running.
        }
        catch (Exception)
        {
            if (version == _loadVersion)
            {
                // A switched or closed database must show an inline error
                // rather than tear down the dialog.
                ErrorMessage =
                    "The report could not be generated. The database may have been closed or changed.";
                StatusMessage = "Report failed.";
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }

            if (ReferenceEquals(_loadCancellation, current))
            {
                _loadCancellation = null;
            }

            current.Dispose();
        }
    }

    /// <summary>
    /// Drops the old snapshot as soon as a reload starts, so a failed reload
    /// cannot leave the selector showing one report above another one's rows.
    /// </summary>
    private void ClearReport()
    {
        _report = null;
        _naturalRows = [];
        Title = string.Empty;
        Scope = string.Empty;
        GeneratedAtText = string.Empty;
        Columns = [];
        Rows = [];
        HasReport = false;
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The load that owned it already finished and disposed it.
        }
    }

    private void ApplyReport(InventoryReport report)
    {
        _report = report;

        Title = report.Title;
        Scope = report.Scope;
        GeneratedAtText = $"Generated {report.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";

        _naturalRows = report.Rows;

        BuildColumns(report);
        RenderRows();
    }

    /// <summary>
    /// Builds the header cells once per applied report. Sorting updates these
    /// instances instead of replacing them, so a header button under keyboard
    /// focus survives a sort.
    /// </summary>
    private void BuildColumns(InventoryReport report)
    {
        double totalWeight = report.Columns.Sum(column => column.Width);

        Columns = report.Columns
            .Select((column, index) => new ReportColumnViewModel(
                index,
                column.Header,
                ColumnWidth(column.Header, column.Width, totalWeight),
                column.IsNumeric
                    ? ReportCellAlignment.Right
                    : ReportCellAlignment.Left,
                SortByColumnCommand,
                column.CanSort)
            {
                IsSorted = _sortColumnIndex == index && column.CanSort,
                SortDescending = _sortColumnIndex == index && column.CanSort && _sortDescending,
            })
            .ToList();
    }

    /// <summary>
    /// The width a column starts at: the one the user dragged or auto-fitted
    /// earlier in this session, or the service's weight scaled to the table
    /// width. The key is the header text, which a built column exposes as
    /// <see cref="ReportColumnViewModel.Text"/>, so a resize and this lookup
    /// agree on one key.
    /// </summary>
    private double ColumnWidth(string text, double weight, double totalWeight)
    {
        if (_columnWidths.TryGetValue(text, out double storedWidth))
        {
            return storedWidth;
        }

        return totalWeight > 0
            ? Math.Round(TableWidth * weight / totalWeight, 2)
            : 0;
    }

    /// <summary>
    /// Rebuilds the visible rows from the natural order and the active sort,
    /// taking each cell's width and alignment from its header cell. The sorted
    /// rows are written back into the snapshot so an export writes the same
    /// order the table shows.
    /// </summary>
    private void RenderRows()
    {
        InventoryReport? report = _report;

        if (report is null)
        {
            return;
        }

        IReadOnlyList<ReportRow> sortedRows = SortRows(report);

        // Only rebuild the snapshot when a sort is active. Without one the
        // service order is already what the table shows, and keeping the
        // original instance avoids needless churn (and keeps the export's
        // snapshot identical to the one the report service returned).
        if (_sortColumnIndex is not null)
        {
            _report = report with { Rows = sortedRows };
        }

        IReadOnlyList<ReportColumnViewModel> columns = Columns;

        Rows = sortedRows
            .Select((row, rowIndex) => new ReportRowViewModel(
                BuildCells(row.Cells, columns),
                row.Emphasis == ReportRowEmphasis.Overdue,
                IsAlternate: rowIndex % 2 == 1))
            .ToList();

        HasReport = true;

        int rowCount = Rows.Count;
        StatusMessage = report.IsTruncated
            ? $"Showing the first {rowCount.ToString("N0", CultureInfo.InvariantCulture)} rows."
            : rowCount == 1
                ? "1 row."
                : $"{rowCount.ToString("N0", CultureInfo.InvariantCulture)} rows.";
    }

    /// <summary>
    /// Pairs each cell text with its header column, which owns the cell's width
    /// and alignment. A malformed row with more cells than columns keeps only
    /// the cells that have a header, so a cell never borrows another column's
    /// width.
    /// </summary>
    private static List<ReportCellViewModel> BuildCells(
        IReadOnlyList<string> texts,
        IReadOnlyList<ReportColumnViewModel> columns)
    {
        int count = Math.Min(texts.Count, columns.Count);
        List<ReportCellViewModel> cells = new(count);

        for (int index = 0; index < count; index++)
        {
            cells.Add(new ReportCellViewModel(texts[index], columns[index]));
        }

        return cells;
    }

    /// <summary>
    /// Sorts the natural rows by the selected column according to its
    /// <see cref="ReportColumn.EffectiveSortKind"/>. Blank cells stay last in
    /// either direction, and all sorts are stable, so equal rows keep the
    /// service's order.
    /// </summary>
    private IReadOnlyList<ReportRow> SortRows(InventoryReport report)
    {
        if (_sortColumnIndex is not int columnIndex
            || columnIndex < 0
            || columnIndex >= report.Columns.Count
            || !report.Columns[columnIndex].CanSort)
        {
            return _naturalRows;
        }

        return report.Columns[columnIndex].EffectiveSortKind switch
        {
            ReportColumnSortKind.Numeric => SortNumericRows(columnIndex),
            ReportColumnSortKind.Status => SortByParsedKey<int>(columnIndex, TryParseStatusDayOffset),
            ReportColumnSortKind.DateTimeOffset => SortByParsedKey<long>(columnIndex, TryParseDateTimeOffsetTicks),
            _ => SortTextRows(columnIndex),
        };
    }

    private List<ReportRow> SortNumericRows(int columnIndex)
    {
        var keyed = _naturalRows
            .Select(row => (Row: row, Value: ParseNumericCell(CellText(row, columnIndex))))
            .ToList();

        // A null key means the cell is blank or not a number; those rows
        // stay at the end in either direction.
        return (_sortDescending
                ? keyed.OrderBy(entry => entry.Value is null ? 1 : 0)
                    .ThenByDescending(entry => entry.Value ?? 0)
                : keyed.OrderBy(entry => entry.Value is null ? 1 : 0)
                    .ThenBy(entry => entry.Value ?? 0))
            .Select(entry => entry.Row)
            .ToList();
    }

    private List<ReportRow> SortTextRows(int columnIndex)
    {
        var textKeyed = _naturalRows
            .Select(row => (Row: row, Text: CellText(row, columnIndex)))
            .ToList();

        return (_sortDescending
                ? textKeyed.OrderBy(entry => string.IsNullOrWhiteSpace(entry.Text) ? 1 : 0)
                    .ThenByDescending(entry => entry.Text, StringComparer.OrdinalIgnoreCase)
                : textKeyed.OrderBy(entry => string.IsNullOrWhiteSpace(entry.Text) ? 1 : 0)
                    .ThenBy(entry => entry.Text, StringComparer.OrdinalIgnoreCase))
            .Select(entry => entry.Row)
            .ToList();
    }

    private delegate bool TryParseSortKey<TKey>(string text, out TKey parsedKey);

    private List<ReportRow> SortByParsedKey<TKey>(
        int columnIndex,
        TryParseSortKey<TKey> tryParse)
        where TKey : struct, IComparable<TKey>
    {
        var keyed = _naturalRows
            .Select(row =>
            {
                string text = CellText(row, columnIndex);
                int rank;
                TKey parsedKey = default;

                if (string.IsNullOrWhiteSpace(text))
                {
                    rank = 2;
                }
                else if (tryParse(text, out TKey parsed))
                {
                    rank = 0;
                    parsedKey = parsed;
                }
                else
                {
                    rank = 1;
                }

                return (Row: row, Rank: rank, Key: parsedKey, Text: text);
            })
            .ToList();

        IOrderedEnumerable<(ReportRow Row, int Rank, TKey Key, string Text)> ordered =
            keyed.OrderBy(entry => entry.Rank);

        ordered = _sortDescending
            ? ordered
                .ThenByDescending(entry => entry.Rank == 0 ? entry.Key : default)
                .ThenByDescending(
                    entry => entry.Rank == 1 ? entry.Text : string.Empty,
                    StringComparer.OrdinalIgnoreCase)
            : ordered
                .ThenBy(entry => entry.Rank == 0 ? entry.Key : default)
                .ThenBy(
                    entry => entry.Rank == 1 ? entry.Text : string.Empty,
                    StringComparer.OrdinalIgnoreCase);

        return ordered
            .Select(entry => entry.Row)
            .ToList();
    }

    private static bool TryParseStatusDayOffset(string text, out int dayOffset)
    {
        dayOffset = 0;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        ReadOnlySpan<char> span = text.AsSpan().Trim();

        if (span.Equals("Due today", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Expires today", StringComparison.OrdinalIgnoreCase))
        {
            dayOffset = 0;
            return true;
        }

        if (TryParsePositiveDayCount(span, "Overdue by ", " day", " days", out int overdueDays))
        {
            dayOffset = -overdueDays;
            return true;
        }

        if (TryParsePositiveDayCount(span, "Due in ", " day", " days", out int dueDays))
        {
            dayOffset = dueDays;
            return true;
        }

        if (TryParsePositiveDayCount(span, "Expired ", " day ago", " days ago", out int expiredDays))
        {
            dayOffset = -expiredDays;
            return true;
        }

        if (TryParsePositiveDayCount(span, "Expires in ", " day", " days", out int expiresDays))
        {
            dayOffset = expiresDays;
            return true;
        }

        return false;
    }

    private static bool TryParsePositiveDayCount(
        ReadOnlySpan<char> span,
        string prefix,
        string singularSuffix,
        string pluralSuffix,
        out int days)
    {
        days = 0;

        if (!span.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        ReadOnlySpan<char> rest = span[prefix.Length..];
        ReadOnlySpan<char> numberSpan;

        if (rest.EndsWith(pluralSuffix, StringComparison.OrdinalIgnoreCase))
        {
            numberSpan = rest[..^pluralSuffix.Length];
        }
        else if (rest.EndsWith(singularSuffix, StringComparison.OrdinalIgnoreCase))
        {
            numberSpan = rest[..^singularSuffix.Length];
        }
        else
        {
            return false;
        }

        return !numberSpan.IsEmpty
            && int.TryParse(numberSpan, NumberStyles.None, CultureInfo.InvariantCulture, out days)
            && days > 0;
    }

    private static bool TryParseDateTimeOffsetTicks(string text, out long utcTicks)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            utcTicks = 0;
            return false;
        }

        if (DateTimeOffset.TryParseExact(
                text,
                "yyyy-MM-dd HH:mm zzz",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTimeOffset parsed)
            || DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out parsed))
        {
            utcTicks = parsed.UtcTicks;
            return true;
        }

        utcTicks = 0;
        return false;
    }

    private static string CellText(ReportRow row, int columnIndex) =>
        columnIndex < row.Cells.Count ? row.Cells[columnIndex] : string.Empty;

    private static double? ParseNumericCell(string text) =>
        double.TryParse(
            text,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out double value)
            ? value
            : null;

    private async Task ReportErrorAsync(string title, string message)
    {
        ErrorMessage = message;
        StatusMessage = "Export failed.";

        try
        {
            await _confirmations.ShowErrorAsync(title, message);
        }
        catch
        {
            // The inline banner already carries the message; a failing error
            // dialog must not take the dialog down.
        }
    }

    private static string SuggestedFileName(InventoryReport report)
    {
        string kind = report.Kind switch
        {
            ReportKind.ItemsByContainer => "items-by-container",
            ReportKind.MaintenanceDue => "maintenance-due",
            ReportKind.ExpiringSoon => "expiring-soon",
            ReportKind.ItemResupply => "item-resupply",
            ReportKind.ConsumptionLog => "consumption-log",
            _ => "report",
        };

        string date = report.GeneratedAt
            .ToLocalTime()
            .ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        return $"inventory-{kind}-{date}.pdf";
    }
}
