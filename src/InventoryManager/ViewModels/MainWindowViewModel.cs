using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Core.Reports;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Server;
using InventoryManager.Services;


namespace InventoryManager.ViewModels;

/// <summary>
/// The application shell: database lifecycle, lazy tree, selection details, and
/// every inventory command. All dialogs and file pickers go through interfaces
/// so this class can be exercised with fakes.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly IInventoryWorkspace _workspace;
    private readonly ITreeQueryService _tree;
    private readonly IInventoryService _inventory;
    private readonly IItemAttachmentService _attachments;
    private readonly IInventoryTypeService _typeService;
    private readonly IInventoryReportService _reportService;
    private readonly IReportPdfExporter _reportExporter;
    private readonly IMovementLogService _movementLog;
    private readonly IInventoryExportService _exportService;
    private readonly IInventoryImportService _importService;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _files;
    private readonly IConfirmationService _confirmations;
    private readonly TimeProvider _timeProvider;
    private readonly IThemeService _themeService;
    private readonly IApplicationDataMigrator _migrator;
    private readonly IDatabaseChangeMonitor _changes;
    private readonly ApplicationInfo _applicationInfo;
    private readonly IAppUserService? _appUsers;
    private readonly InventoryWebServer? _webServer;
    private readonly IDatabaseProfileService? _profileService;
    private readonly IInventoryProfileCatalog? _profileCatalog;
    private readonly IVirtualGroupingService? _virtualGrouping;
    private readonly IItemSortService? _itemSort;
    private readonly IDatabaseBackupService? _backupService;

    private NodeDetails? _selectedDetails;
    private InventoryNodeViewModel? _observedSelectedNode;
    private InventoryNodeViewModel? _unfilteredRoot;
    private CancellationTokenSource? _treeCancellation;
    private CancellationTokenSource? _selectionCancellation;
    private bool _initialized;
    private bool _suppressThemePersistence;
    private bool _suppressZoomPersistence;
    private bool _suppressGlobalSortPersistence;
    private CancellationTokenSource? _zoomSaveCancellation;
    private bool _externalRefreshQueued;
    private bool _externalRefreshRunning;
    private bool _disposed;

    public MainWindowViewModel(
        IInventoryWorkspace workspace,
        ITreeQueryService tree,
        IInventoryService inventory,
        IItemAttachmentService attachments,
        IInventoryTypeService typeService,
        IInventoryReportService reportService,
        IReportPdfExporter reportExporter,
        IMovementLogService movementLog,
        IInventoryExportService exportService,
        IInventoryImportService importService,
        IDialogService dialogs,
        IFilePickerService files,
        IConfirmationService confirmations,
        TimeProvider timeProvider,
        IThemeService themeService,
        IApplicationDataMigrator migrator,
        IDatabaseChangeMonitor changes,
        ApplicationInfo applicationInfo,
        IAppUserService? appUsers = null,
        InventoryWebServer? webServer = null,
        IDatabaseProfileService? profileService = null,
        IInventoryProfileCatalog? profileCatalog = null,
        IVirtualGroupingService? virtualGrouping = null,
        IItemSortService? itemSort = null,
        IDatabaseBackupService? backupService = null)
    {
        _workspace = workspace;
        _tree = tree;
        _inventory = inventory;
        _attachments = attachments;
        _typeService = typeService;
        _reportService = reportService;
        _reportExporter = reportExporter;
        _movementLog = movementLog;
        _exportService = exportService;
        _importService = importService;
        _dialogs = dialogs;
        _files = files;
        _confirmations = confirmations;
        _timeProvider = timeProvider;
        _themeService = themeService;
        _migrator = migrator;
        _changes = changes;
        _applicationInfo = applicationInfo;
        _appUsers = appUsers;
        _webServer = webServer;
        _profileService = profileService;
        _profileCatalog = profileCatalog;
        _virtualGrouping = virtualGrouping;
        _itemSort = itemSort;
        _backupService = backupService;

        _changes.Changed += OnDatabaseChanged;
    }

    public ObservableCollection<InventoryNodeViewModel> Roots { get; } = [];

    public ObservableCollection<RecentDatabaseViewModel> RecentDatabases { get; } = [];

    public bool HasRecentDatabases => RecentDatabases.Count > 0;

    public ObservableCollection<FieldValueDisplayViewModel> SelectedFieldValues { get; } = [];

    public ObservableCollection<ChecklistItemDisplayViewModel> SelectedListItems { get; } = [];

    public ObservableCollection<AttachmentDisplayViewModel> SelectedAttachments { get; } = [];

    public ObservableCollection<VirtualGroupMemberViewModel> SelectedGroupMembers { get; } = [];

    public ObservableCollection<ParentOption> VirtualGroupMoveTargets { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveSelectedVirtualGroupCommand))]
    public partial ParentOption? SelectedVirtualGroupMoveTarget { get; set; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public IReadOnlyList<GlobalItemSortFieldChoice> GlobalItemSortFieldChoices => GlobalItemSortFieldChoice.All;

    [ObservableProperty]
    public partial GlobalItemSortFieldChoice? SelectedGlobalItemSortFieldChoice { get; set; } = GlobalItemSortFieldChoice.All[0];

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public IReadOnlyList<ThemeChoice> ThemeChoices => ThemeCatalog.All;

    [ObservableProperty]
    public partial ThemeChoice? SelectedTheme { get; set; } = ThemeCatalog.System;

    /// <summary>
    /// Scale applied to the tree pane (1.0 = 100%). Kept independent of the
    /// detail pane and clamped to the documented 50%–200% range in 10% steps.
    /// </summary>
    [ObservableProperty]
    public partial double TreeZoom { get; set; } = 1.0;

    /// <summary>
    /// Scale applied to the details pane (1.0 = 100%). Independent of the tree.
    /// </summary>
    [ObservableProperty]
    public partial double DetailZoom { get; set; } = 1.0;

    public string WindowTitle => CurrentDatabasePath is null
        ? _applicationInfo.Name
        : $"{_applicationInfo.Name} — {Path.GetFileName(CurrentDatabasePath)}";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty]
    public partial InventoryNodeViewModel? RootNode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfigureContainerVirtualGrouping))]
    public partial InventoryNodeViewModel? SelectedNode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    public partial string? CurrentDatabasePath { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfigureContainerVirtualGrouping))]
    public partial bool HasDatabase { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritGlobalGroupingMenuLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedContainerGroupingSummaryText))]
    public partial bool GlobalVirtualGroupingEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerGroupingInherit))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerGroupingEnabled))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerGroupingDisabled))]
    [NotifyPropertyChangedFor(nameof(SelectedContainerGroupingSummaryText))]
    public partial VirtualGroupingMode SelectedContainerGroupingMode { get; set; }

    public bool CanConfigureContainerVirtualGrouping =>
        HasDatabase &&
        SelectedNode is { IsContainer: true, IsVirtualGroup: false } node &&
        node.Id != ReservedContainers.RootId;

    public bool IsSelectedContainerGroupingInherit =>
        SelectedContainerGroupingMode == VirtualGroupingMode.Inherit;

    public bool IsSelectedContainerGroupingEnabled =>
        SelectedContainerGroupingMode == VirtualGroupingMode.Enabled;

    public bool IsSelectedContainerGroupingDisabled =>
        SelectedContainerGroupingMode == VirtualGroupingMode.Disabled;

    public string InheritGlobalGroupingMenuLabel =>
        GlobalVirtualGroupingEnabled ? "Inherit global (On)" : "Inherit global (Off)";

    public string SelectedContainerGroupingSummaryText => SelectedContainerGroupingMode switch
    {
        VirtualGroupingMode.Enabled => "Virtual grouping: Always group",
        VirtualGroupingMode.Disabled => "Virtual grouping: Never group",
        _ => GlobalVirtualGroupingEnabled
            ? "Virtual grouping: Inherit (On)"
            : "Virtual grouping: Inherit (Off)",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGlobalSortByName))]
    [NotifyPropertyChangedFor(nameof(IsGlobalSortByExpiry))]
    [NotifyPropertyChangedFor(nameof(IsGlobalSortByMaintenance))]
    [NotifyPropertyChangedFor(nameof(InheritGlobalSortFieldMenuLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedContainerSortSummaryText))]
    public partial ItemSortField GlobalItemSortField { get; set; } = ItemSortField.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GlobalSortDirectionLabel))]
    [NotifyPropertyChangedFor(nameof(GlobalSortDirectionTooltip))]
    [NotifyPropertyChangedFor(nameof(IsGlobalSortAscending))]
    [NotifyPropertyChangedFor(nameof(IsGlobalSortDescending))]
    [NotifyPropertyChangedFor(nameof(InheritGlobalSortDirectionMenuLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedContainerSortSummaryText))]
    public partial SortDirection GlobalItemSortDirection { get; set; } = SortDirection.Ascending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortInherit))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortName))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortExpiry))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortMaintenance))]
    [NotifyPropertyChangedFor(nameof(SelectedContainerSortSummaryText))]
    public partial ContainerItemSortField SelectedContainerItemSortField { get; set; } = ContainerItemSortField.Inherit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortDirectionInherit))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortDirectionAscending))]
    [NotifyPropertyChangedFor(nameof(IsSelectedContainerSortDirectionDescending))]
    [NotifyPropertyChangedFor(nameof(SelectedContainerSortSummaryText))]
    public partial ContainerSortDirection SelectedContainerItemSortDirection { get; set; } = ContainerSortDirection.Inherit;

    public string GlobalSortDirectionLabel =>
        GlobalItemSortDirection == SortDirection.Descending ? "Desc" : "Asc";

    public string GlobalSortDirectionTooltip =>
        GlobalItemSortDirection == SortDirection.Descending
            ? "Sort descending (click to switch to ascending)"
            : "Sort ascending (click to switch to descending)";

    public bool IsGlobalSortByName => GlobalItemSortField == ItemSortField.Name;

    public bool IsGlobalSortByExpiry => GlobalItemSortField == ItemSortField.ExpiryDate;

    public bool IsGlobalSortByMaintenance => GlobalItemSortField == ItemSortField.MaintenanceDate;

    public bool IsGlobalSortAscending => GlobalItemSortDirection == SortDirection.Ascending;

    public bool IsGlobalSortDescending => GlobalItemSortDirection == SortDirection.Descending;

    public string InheritGlobalSortFieldMenuLabel =>
        $"Inherit global ({GlobalItemSortFieldChoice.FormatLabel(GlobalItemSortField)})";

    public string InheritGlobalSortDirectionMenuLabel =>
        $"Inherit global ({ContainerSortDirectionChoice.FormatGlobalLabel(GlobalItemSortDirection)})";

    public bool IsSelectedContainerSortInherit =>
        SelectedContainerItemSortField == ContainerItemSortField.Inherit;

    public bool IsSelectedContainerSortName =>
        SelectedContainerItemSortField == ContainerItemSortField.Name;

    public bool IsSelectedContainerSortExpiry =>
        SelectedContainerItemSortField == ContainerItemSortField.ExpiryDate;

    public bool IsSelectedContainerSortMaintenance =>
        SelectedContainerItemSortField == ContainerItemSortField.MaintenanceDate;

    public bool IsSelectedContainerSortDirectionInherit =>
        SelectedContainerItemSortDirection == ContainerSortDirection.Inherit;

    public bool IsSelectedContainerSortDirectionAscending =>
        SelectedContainerItemSortDirection == ContainerSortDirection.Ascending;

    public bool IsSelectedContainerSortDirectionDescending =>
        SelectedContainerItemSortDirection == ContainerSortDirection.Descending;

    public string SelectedContainerSortSummaryText
    {
        get
        {
            if (SelectedContainerItemSortField == ContainerItemSortField.Inherit &&
                SelectedContainerItemSortDirection == ContainerSortDirection.Inherit)
            {
                return $"Item sort: Inherit ({GlobalItemSortFieldChoice.FormatLabel(GlobalItemSortField)}, {ContainerSortDirectionChoice.FormatGlobalLabel(GlobalItemSortDirection)})";
            }

            string fieldText = SelectedContainerItemSortField == ContainerItemSortField.Inherit
                ? $"Inherit ({GlobalItemSortFieldChoice.FormatLabel(GlobalItemSortField)})"
                : ContainerItemSortFieldChoice.FormatLabel(SelectedContainerItemSortField);

            string directionText = SelectedContainerItemSortDirection == ContainerSortDirection.Inherit
                ? $"Inherit ({ContainerSortDirectionChoice.FormatGlobalLabel(GlobalItemSortDirection)})"
                : ContainerSortDirectionChoice.FormatLabel(SelectedContainerItemSortDirection);

            return $"Item sort: {fieldText}, {directionText}";
        }
    }

    [ObservableProperty]
    public partial string? DefaultProfileKey { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrentProfile))]
    public partial string? CurrentProfileName { get; set; }

    public bool HasCurrentProfile => !string.IsNullOrWhiteSpace(CurrentProfileName);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackupDatabaseCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Ready";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalChangeNotice))]
    public partial string? ExternalChangeNotice { get; set; }

    public bool HasExternalChangeNotice => !string.IsNullOrWhiteSpace(ExternalChangeNotice);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStandardNodeSelected))]
    public partial bool HasSelection { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStandardNodeSelected))]
    public partial bool IsVirtualGroupSelected { get; set; }

    public bool IsStandardNodeSelected => HasSelection && !IsVirtualGroupSelected;

    /// <summary>
    /// True only for an ordinary item. Note, List, and Attachment leaves have no
    /// meaningful quantity or dates, so the details pane hides that section.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowSelectedInventoryFields { get; set; }

    [ObservableProperty]
    public partial bool IsContainerSelected { get; set; }

    /// <summary>
    /// True when the selected container is collapsed and has children, so the
    /// context menu offers a single-node Expand in addition to Expand all.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExpandSelectedCommand))]
    public partial bool CanExpandSelectedNode { get; set; }

    /// <summary>
    /// True when the selected container is expanded and has children, so the
    /// context menu offers a single-node Collapse in addition to Collapse all.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CollapseSelectedCommand))]
    public partial bool CanCollapseSelectedNode { get; set; }

    [ObservableProperty]
    public partial bool IsSelectedSystemNode { get; set; }

    [ObservableProperty]
    public partial string? SelectedName { get; set; }

    [ObservableProperty]
    public partial string? SelectedTypeName { get; set; }

    [ObservableProperty]
    public partial string? SelectedPathText { get; set; }

    /// <summary>The selected node's full id, shown read-only in the details pane.</summary>
    [ObservableProperty]
    public partial string? SelectedIdText { get; set; }

    [ObservableProperty]
    public partial string? SelectedCreatedText { get; set; }

    [ObservableProperty]
    public partial string? SelectedUpdatedText { get; set; }

    [ObservableProperty]
    public partial string? SelectedChildCountText { get; set; }

    [ObservableProperty]
    public partial string? SelectedTotalItemsText { get; set; }

    [ObservableProperty]
    public partial string? SelectedTotalQuantityText { get; set; }

    [ObservableProperty]
    public partial string? SelectedGroupMemberCountText { get; set; }

    [ObservableProperty]
    public partial string? SelectedGroupTotalQuantityText { get; set; }

    [ObservableProperty]
    public partial string? SelectedQuantityText { get; set; }

    /// <summary>The desired minimum quantity for an ordinary item, read-only.</summary>
    [ObservableProperty]
    public partial string? SelectedMinimumQuantityText { get; set; }

    /// <summary>
    /// True when the selected node is an ordinary item with a quantity left to
    /// consume. Note, List, and Attachment items carry no quantity to consume, so
    /// they never offer the action.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConsumeCommand))]
    public partial bool CanConsumeSelected { get; set; }

    [ObservableProperty]
    public partial string? SelectedExpiryText { get; set; }

    [ObservableProperty]
    public partial string? SelectedMaintenanceText { get; set; }

    [ObservableProperty]
    public partial bool HasFieldValues { get; set; }

    [ObservableProperty]
    public partial string? SelectedNotes { get; set; }

    [ObservableProperty]
    public partial bool HasSelectedNotes { get; set; }

    [ObservableProperty]
    public partial bool HasSelectedListItems { get; set; }

    [ObservableProperty]
    public partial bool HasSelectedAttachments { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFiltered { get; set; }

    [ObservableProperty]
    public partial string? FilterStatusText { get; set; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        await RunAsync("Preparing the inventory database", async () =>
        {
            bool migrationFailed = false;
            bool settingsFailed = false;
            WorkspaceSettings settings = WorkspaceSettings.Empty;

            try
            {
                // Migrate legacy data before reading settings so a copied
                // settings file can have its legacy default path rewritten.
                await _migrator.MigrateAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                migrationFailed = true;
                ErrorMessage =
                    "Existing application data could not be migrated. " +
                    "Continuing with a fresh inventory database.";
                StatusMessage = "Migration skipped.";
            }

            try
            {
                settings = await _workspace.GetSettingsAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (WorkspaceSettingsException exception)
            {
                settingsFailed = true;
                ErrorMessage = exception.Message;
                StatusMessage = "Settings could not be read; defaults are in use.";
            }
            catch (Exception)
            {
                settingsFailed = true;
                ErrorMessage =
                    "The application settings could not be read. Defaults are in use for this session.";
                StatusMessage = "Settings could not be read; defaults are in use.";
            }

            ApplySavedTheme(settings.Theme);
            ApplySavedZoom(settings.TreeZoom, settings.DetailZoom);

            string defaultPath = _workspace.GetDefaultDatabasePath();
            List<string> knownDatabasePaths = [defaultPath, .. settings.RecentDatabases];

            if (settings.LastDatabasePath is not null)
            {
                knownDatabasePaths.Add(settings.LastDatabasePath);
            }

            TemporaryFiles.CleanStaleTransferFiles(knownDatabasePaths, _timeProvider);

            // Populate the recent list before opening anything: if the last
            // database is unreadable, Open recent must still be usable. Reuse the
            // settings already loaded for this startup.
            LoadRecentDatabases(settings);

            try
            {
                string? lastPath = settings.LastDatabasePath;

                if (lastPath is not null && File.Exists(lastPath))
                {
                    await _workspace.OpenAsync(lastPath, cancellationToken: cancellationToken);
                }
                else if (lastPath is not null)
                {
                    string databaseName = Path.GetFileName(lastPath);

                    if (string.IsNullOrWhiteSpace(databaseName))
                    {
                        databaseName = "The saved database";
                    }

                    bool locate = await _confirmations.ConfirmAsync(
                        "Database not found",
                        $"{databaseName} was not found. Locate it now, or choose \"Create new\" " +
                        "to create a database in the default location.",
                        "Locate database",
                        "Create new");

                    if (locate)
                    {
                        string? pickedPath = await _files.PickOpenDatabaseAsync();

                        if (pickedPath is null)
                        {
                            StatusMessage = "No database open.";
                            return;
                        }

                        await _workspace.OpenAsync(pickedPath, cancellationToken: cancellationToken);
                    }
                    else
                    {
                        await CreateOrOpenDefaultAsync(defaultPath, cancellationToken);
                    }
                }
                else
                {
                    await CreateOrOpenDefaultAsync(defaultPath, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                await ReportStartupRecoveryAsync();
                return;
            }

            await AfterDatabaseOpenedAsync(cancellationToken, settings);
            StatusMessage = DatabaseOpenStatus((migrationFailed, settingsFailed) switch
            {
                (true, true) => "Ready; data migration and settings were skipped.",
                (true, false) => "Ready; existing data migration was skipped.",
                (false, true) => "Ready; application settings could not be read.",
                _ => "Ready",
            });
        });
    }

    private async Task CreateOrOpenDefaultAsync(string defaultPath, CancellationToken cancellationToken)
    {
        if (File.Exists(defaultPath))
        {
            await _workspace.OpenAsync(defaultPath, cancellationToken: cancellationToken);
        }
        else
        {
            await _workspace.CreateAsync(defaultPath, cancellationToken);
        }
    }

    private async Task LoadRecentDatabasesAsync(CancellationToken cancellationToken)
    {
        try
        {
            WorkspaceSettings settings = await _workspace.GetSettingsAsync(cancellationToken);
            LoadRecentDatabases(settings);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (WorkspaceSettingsException exception)
        {
            // Keep the list already on screen; the database still opened.
            ErrorMessage = exception.Message;
        }
        catch (Exception)
        {
            ErrorMessage = "The application settings could not be read.";
        }
    }

    private void LoadRecentDatabases(WorkspaceSettings settings)
    {
        RecentDatabases.Clear();

        foreach (string path in settings.RecentDatabases)
        {
            RecentDatabases.Add(new RecentDatabaseViewModel(path, OpenRecentDatabaseAsync));
        }

        OnPropertyChanged(nameof(HasRecentDatabases));
    }

    /// <summary>
    /// A snapshot for the editor's destination guard. A recent database is
    /// protected even if it is not the active one.
    /// </summary>
    private List<string> RecentDatabasePaths() =>
        RecentDatabases.Select(entry => entry.Path).ToList();

    private async Task OpenRecentDatabaseAsync(string path)
    {
        await RunAsync("Opening the database", async () =>
        {
            if (!File.Exists(path))
            {
                await _confirmations.ShowErrorAsync(
                    "Database not found",
                    "That database is no longer at the saved location. Open it manually or choose another recent database.");
                StatusMessage = "Ready";
                return;
            }

            if (!await TryStopWebServerAsyncForSwitchAsync())
            {
                return;
            }

            string? previousPath = _workspace.CurrentDatabasePath;
            StopObservingDatabase();
            CancelPendingTreeAndSelectionLoads();

            try
            {
                await _workspace.OpenAsync(path, cancellationToken: CancellationToken.None);
                await AfterDatabaseOpenedAsync(CancellationToken.None);
            }
            catch
            {
                await RestorePreviousAsync(previousPath);
                throw;
            }

            StatusMessage = DatabaseOpenStatus($"Opened {Path.GetFileName(path)}.");
        });
    }

    partial void OnHasDatabaseChanged(bool value) => NotifyDatabaseCommands();

    partial void OnSelectedGlobalItemSortFieldChoiceChanged(GlobalItemSortFieldChoice? value)
    {
        if (_suppressGlobalSortPersistence || value is null || !HasDatabase || _itemSort is null)
        {
            return;
        }

        if (value.Field == GlobalItemSortField)
        {
            return;
        }

        _ = SetGlobalItemSortAsync(value.Field, GlobalItemSortDirection);
    }

    partial void OnSelectedThemeChanged(ThemeChoice? value)
    {
        if (value is null)
        {
            return;
        }

        _themeService.Apply(value.Preference);

        if (!_suppressThemePersistence)
        {
            _ = PersistThemeAsync(value.Preference);
        }
    }

    private void ApplySavedTheme(ThemePreference preference)
    {
        _suppressThemePersistence = true;
        try
        {
            SelectedTheme = ThemeCatalog.For(preference);
        }
        finally
        {
            _suppressThemePersistence = false;
        }

        // Apply explicitly even when the saved preference equals the initial
        // System selection, because the setter may not raise a change.
        _themeService.Apply(preference);
    }

    private async Task PersistThemeAsync(ThemePreference preference)
    {
        try
        {
            await _workspace.SaveThemeAsync(preference, CancellationToken.None);
        }
        catch (WorkspaceSettingsException exception)
        {
            ErrorMessage = exception.Message;
            StatusMessage = "Theme applied, but not saved.";
        }
        catch (Exception)
        {
            ErrorMessage = "The theme preference could not be saved. It will apply for this session.";
            StatusMessage = "Theme applied, but not saved.";
        }
    }

    private void ApplySavedZoom(double treeZoom, double detailZoom)
    {
        _suppressZoomPersistence = true;
        try
        {
            TreeZoom = ZoomRules.NormalizePersisted(treeZoom);
            DetailZoom = ZoomRules.NormalizePersisted(detailZoom);
        }
        finally
        {
            _suppressZoomPersistence = false;
        }
    }

    partial void OnTreeZoomChanged(double value)
    {
        // A caller can assign the generated property directly, so normalize here
        // as well as in the commands. The second assignment is already normalized
        // and therefore only persists once.
        double normalized = ZoomRules.Normalize(value);

        if (BitConverter.DoubleToInt64Bits(normalized) != BitConverter.DoubleToInt64Bits(value))
        {
            TreeZoom = normalized;
            return;
        }

        if (!_suppressZoomPersistence)
        {
            _ = PersistZoomAsync();
        }
    }

    partial void OnDetailZoomChanged(double value)
    {
        double normalized = ZoomRules.Normalize(value);

        if (BitConverter.DoubleToInt64Bits(normalized) != BitConverter.DoubleToInt64Bits(value))
        {
            DetailZoom = normalized;
            return;
        }

        if (!_suppressZoomPersistence)
        {
            _ = PersistZoomAsync();
        }
    }

    [RelayCommand]
    private void TreeZoomIn() => TreeZoom = ZoomRules.Normalize(TreeZoom + ZoomRules.Step);

    [RelayCommand]
    private void TreeZoomOut() => TreeZoom = ZoomRules.Normalize(TreeZoom - ZoomRules.Step);

    [RelayCommand]
    private void TreeZoomReset() => TreeZoom = ZoomRules.Default;

    [RelayCommand]
    private void DetailZoomIn() => DetailZoom = ZoomRules.Normalize(DetailZoom + ZoomRules.Step);

    [RelayCommand]
    private void DetailZoomOut() => DetailZoom = ZoomRules.Normalize(DetailZoom - ZoomRules.Step);

    [RelayCommand]
    private void DetailZoomReset() => DetailZoom = ZoomRules.Default;

    private async Task PersistZoomAsync()
    {
        CancellationTokenSource? previous = _zoomSaveCancellation;
        CancellationTokenSource cancellation = new();
        _zoomSaveCancellation = cancellation;

        // Cancel the previous debounce, but let its own task dispose its token
        // source in its finally block. Disposing it here would race the task.
        try
        {
            if (previous is not null)
            {
                await previous.CancelAsync();
            }
        }
        catch (ObjectDisposedException)
        {
            // The previous task already finished and disposed its source.
        }

        try
        {
            // Debounce so a wheel burst writes once, while the displayed value
            // stays immediate.
            await Task.Delay(300, cancellation.Token);
            await _workspace.SaveZoomAsync(TreeZoom, DetailZoom, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // A newer zoom change or disposal superseded this save.
        }
        catch (ObjectDisposedException)
        {
            // The same race surfaced as a disposed token; it is not a save failure.
        }
        catch (WorkspaceSettingsException exception)
        {
            ErrorMessage = exception.Message;
            StatusMessage = "Zoom applied, but not saved.";
        }
        catch (Exception)
        {
            ErrorMessage = "The zoom preference could not be saved. It will apply for this session.";
            StatusMessage = "Zoom applied, but not saved.";
        }
        finally
        {
            cancellation.Dispose();

            if (ReferenceEquals(_zoomSaveCancellation, cancellation))
            {
                _zoomSaveCancellation = null;
            }
        }
    }

    partial void OnSelectedNodeChanged(InventoryNodeViewModel? value)
    {
        // A late assignment after Dispose must not re-subscribe this view model
        // to a node that it no longer owns.
        if (_disposed)
        {
            return;
        }

        // The single-node Expand/Collapse menu items follow the selected
        // container's own state, including when the chevron changes it.
        ObserveSelectedNode(value);

        // Drop the previous node's details immediately so a command can never
        // act on a stale selection while the new details are loading.
        ClearDetails();

        // The context menu uses this before details finish loading.
        IsContainerSelected = value is { IsContainer: true };

        _selectionCancellation?.Cancel();
        _selectionCancellation?.Dispose();
        _selectionCancellation = new CancellationTokenSource();
        _ = LoadSelectionObservedAsync(value, _selectionCancellation.Token);
    }

    private void ObserveSelectedNode(InventoryNodeViewModel? node)
    {
        if (ReferenceEquals(_observedSelectedNode, node))
        {
            UpdateSelectedNodeExpansionState();
            return;
        }

        if (_observedSelectedNode is not null)
        {
            _observedSelectedNode.PropertyChanged -= OnSelectedNodePropertyChanged;
        }

        _observedSelectedNode = node;

        if (node is not null)
        {
            node.PropertyChanged += OnSelectedNodePropertyChanged;
        }

        UpdateSelectedNodeExpansionState();
    }

    private void OnSelectedNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(InventoryNodeViewModel.IsExpanded) ||
            e.PropertyName == nameof(InventoryNodeViewModel.ChildCount))
        {
            UpdateSelectedNodeExpansionState();
        }
    }

    /// <summary>
    /// The chevron toggles <see cref="InventoryNodeViewModel.IsExpanded"/> on the
    /// node itself, so the menu mirrors that node state rather than tracking a
    /// second copy that could drift. A node counts as expandable exactly when
    /// the tree shows a chevron for it: a container with at least one child.
    /// </summary>
    private void UpdateSelectedNodeExpansionState()
    {
        if (!HasDatabase ||
            SelectedNode is not { IsPlaceholder: false } node ||
            !(node.IsContainer ? node.ChildCount > 0 : node.IsVirtualGroup && node.Children.Count > 0))
        {
            CanExpandSelectedNode = false;
            CanCollapseSelectedNode = false;
            return;
        }

        CanExpandSelectedNode = !node.IsExpanded;
        CanCollapseSelectedNode = node.IsExpanded;
    }

    /// <summary>Last-resort handler used by the window if startup escapes the view model.</summary>
    public void ReportStartupFailure()
    {
        ErrorMessage = "The application could not finish starting. Open or create a database to continue.";
        StatusMessage = "Startup failed.";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _changes.Changed -= OnDatabaseChanged;
        StopObservingDatabase();

        if (_observedSelectedNode is not null)
        {
            _observedSelectedNode.PropertyChanged -= OnSelectedNodePropertyChanged;
            _observedSelectedNode = null;
        }

        CancelPendingTreeAndSelectionLoads();

        // Cancel only: the debounce task owns and disposes its own token source.
        _zoomSaveCancellation?.Cancel();
        _zoomSaveCancellation = null;
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task AddContainerAsync()
    {
        await RunAsync("Adding a container", async () =>
        {
            IReadOnlyList<ContainerTypeDetails> types = await _typeService.GetContainerTypesAsync(CancellationToken.None);

            if (types.Count == 0)
            {
                StatusMessage = "Ready";
                await _confirmations.ShowMessageAsync(
                    "No container types",
                    "Create a container type in Manage types first.");
                return;
            }

            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync(CancellationToken.None);

            ContainerEditorViewModel editor = new(
                _inventory,
                _confirmations,
                _changes,
                types,
                ParentOptionFactory.Build(choices),
                existing: null,
                DefaultParentId(),
                lockParent: false,
                _profileService?.GetProfiles(),
                DefaultProfileKey,
                GlobalVirtualGroupingEnabled,
                GlobalItemSortField,
                GlobalItemSortDirection);

            if (!await _dialogs.ShowContainerEditorAsync(editor) || editor.Result is null)
            {
                StatusMessage = "Ready";
                return;
            }

            await HandleSavedAsync(editor.Result, oldParentId: null);
            StatusMessage = "Container added.";
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task AddItemAsync()
    {
        await RunAsync("Adding an item", async () =>
        {
            IReadOnlyList<ItemTypeDetails> types = await _typeService.GetItemTypesAsync(CancellationToken.None);

            if (types.Count == 0)
            {
                StatusMessage = "Ready";
                await _confirmations.ShowMessageAsync(
                    "No item types",
                    "Create an item type in Manage types first.");
                return;
            }

            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync(CancellationToken.None);

            ItemEditorViewModel editor = new(
                _inventory,
                _confirmations,
                _changes,
                types,
                ParentOptionFactory.Build(choices),
                existing: null,
                DefaultParentId(),
                _attachments,
                _files,
                _workspace.CurrentDatabasePath,
                RecentDatabasePaths(),
                _profileService?.GetProfiles(),
                DefaultProfileKey);

            if (!await _dialogs.ShowItemEditorAsync(editor) || editor.Result is null)
            {
                StatusMessage = "Ready";
                return;
            }

            await HandleSavedAsync(editor.Result, oldParentId: null);
            StatusMessage = "Item added.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanEditSelectedNode))]
    private async Task EditAsync()
    {
        if (_selectedDetails is not NodeDetails details)
        {
            return;
        }

        Guid? oldParentId = details.ParentContainerId;

        await RunAsync("Editing the selection", async () =>
        {
            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync(CancellationToken.None);
            EditorSaveResult? result;

            if (details.Kind == NodeKind.Item)
            {
                IReadOnlyList<ItemTypeDetails> itemTypes = await _typeService.GetItemTypesAsync(CancellationToken.None);

                ItemEditorViewModel editor = new(
                    _inventory,
                    _confirmations,
                    _changes,
                    itemTypes,
                    ParentOptionFactory.Build(choices),
                    details,
                    details.ParentContainerId ?? ReservedContainers.UnallocatedId,
                    _attachments,
                    _files,
                    _workspace.CurrentDatabasePath,
                    RecentDatabasePaths(),
                    _profileService?.GetProfiles(),
                    DefaultProfileKey,
                    tree: _tree);

                if (!await _dialogs.ShowItemEditorAsync(editor))
                {
                    StatusMessage = "Ready";
                    return;
                }

                result = editor.Result;
            }
            else
            {
                IReadOnlyList<ContainerTypeDetails> containerTypes = await _typeService.GetContainerTypesAsync(CancellationToken.None);

                ContainerEditorViewModel editor = new(
                    _inventory,
                    _confirmations,
                    _changes,
                    containerTypes,
                    ParentOptionFactory.Build(choices, excludeSubtreeOf: details.Id),
                    details,
                    details.ParentContainerId ?? ReservedContainers.UnallocatedId,
                    lockParent: details.Id == ReservedContainers.MainId,
                    _profileService?.GetProfiles(),
                    DefaultProfileKey,
                    GlobalVirtualGroupingEnabled,
                    GlobalItemSortField,
                    GlobalItemSortDirection,
                    tree: _tree);

                bool saved = await _dialogs.ShowContainerEditorAsync(editor);

                if (!saved)
                {
                    StatusMessage = "Ready";
                    return;
                }

                result = editor.Result;
            }

            if (result is null)
            {
                StatusMessage = "Ready";
                return;
            }

            await HandleSavedAsync(result, oldParentId);
            StatusMessage = "Saved.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanModifySelectedNode))]
    private async Task DuplicateAsync()
    {
        if (_selectedDetails is not NodeDetails details)
        {
            return;
        }

        await RunAsync("Duplicating the selection", async () =>
        {
            Guid newId = await RunLocalWriteAsync(() => details.Kind == NodeKind.Container
                ? _inventory.DuplicateContainerAsync(details.Id, cancellationToken: CancellationToken.None)
                : _inventory.DuplicateItemAsync(details.Id, cancellationToken: CancellationToken.None));

            ExternalChangeNotice = null;
            ClearFilterBeforeMutation();
            Guid parentId = details.ParentContainerId ?? ReservedContainers.UnallocatedId;

            await RefreshNodeAsync(parentId, CancellationToken.None);
            await RevealAsync(newId, CancellationToken.None);
            await RefreshSelectionAsync(CancellationToken.None);
            StatusMessage = "Duplicated.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanConsumeSelected))]
    private async Task ConsumeAsync()
    {
        if (_selectedDetails is not NodeDetails details ||
            details.Quantity is not double available ||
            available <= 0)
        {
            return;
        }

        Guid parentId = details.ParentContainerId ?? ReservedContainers.UnallocatedId;

        await RunAsync("Consuming the item", async () =>
        {
            ConsumeItemViewModel dialog = new(details.Name, available);
            double? quantity = await _dialogs.ShowConsumeItemAsync(dialog);

            if (quantity is not double consumed)
            {
                StatusMessage = "Ready";
                return;
            }

            ConsumeItemResult result = await RunLocalWriteAsync(
                () => _inventory.ConsumeItemAsync(details.Id, consumed, CancellationToken.None));

            ExternalChangeNotice = null;
            ClearFilterBeforeMutation();

            StatusMessage = result.ItemDeleted
                ? $"Consumed {FormatQuantity(consumed)} of '{details.Name}'. The item was removed."
                : $"Consumed {FormatQuantity(consumed)} of '{details.Name}'. " +
                  $"{FormatQuantity(result.RemainingQuantity)} left.";

            // The write has committed, so a refresh failure must not be reported as
            // a failed consume: the user could otherwise consume the same amount
            // twice. Keep the success message and say the view could not be
            // refreshed instead.
            try
            {
                // The item's own row and its parent's totals change, so refresh the
                // parent branch and then either select the parent (the item is gone)
                // or reload the selection so the new quantity shows.
                await RefreshNodeAsync(parentId, CancellationToken.None);

                if (result.ItemDeleted)
                {
                    await RevealAsync(parentId, CancellationToken.None);
                }
                else
                {
                    await RevealAsync(details.Id, CancellationToken.None);
                }

                await RefreshSelectionAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                StatusMessage = "Consumed, but the view could not be refreshed.";
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanModifySelectedNode))]
    private async Task DeleteAsync()
    {
        if (_selectedDetails is not NodeDetails details)
        {
            return;
        }

        Guid parentId = details.ParentContainerId ?? ReservedContainers.UnallocatedId;

        if (details.Kind == NodeKind.Item)
        {
            await RunAsync("Removing the item", async () =>
            {
                bool confirmed = await _confirmations.ConfirmAsync(
                    "Remove item",
                    $"Remove '{details.Name}' ({details.TypeName})?",
                    "Remove");

                if (!confirmed)
                {
                    StatusMessage = "Ready";
                    return;
                }

                ClearFilterBeforeMutation();
                await RunLocalWriteAsync(() => _inventory.DeleteItemAsync(details.Id, CancellationToken.None));
                ExternalChangeNotice = null;
                await RefreshNodeAsync(parentId, CancellationToken.None);
                await RevealAsync(parentId, CancellationToken.None);
                await RefreshSelectionAsync(CancellationToken.None);
                StatusMessage = "Item removed.";
            });

            return;
        }

        await RunAsync("Removing the container", async () =>
        {
            SubtreeSummary summary = await _tree.GetSubtreeSummaryAsync(details.Id, CancellationToken.None);
            DeleteContainerViewModel dialog = new(details.Name, summary);
            ContainerDeleteMode? mode = await _dialogs.ShowDeleteContainerAsync(dialog);

            if (mode is null)
            {
                StatusMessage = "Ready";
                return;
            }

            ClearFilterBeforeMutation();
            await RunLocalWriteAsync(() => _inventory.DeleteContainerAsync(details.Id, mode.Value, CancellationToken.None));
            ExternalChangeNotice = null;
            await RefreshNodeAsync(parentId, CancellationToken.None);

            if (mode.Value == ContainerDeleteMode.ReparentChildren)
            {
                // Survivors moved to Unallocated, which may already be cached.
                await RefreshNodeAsync(ReservedContainers.UnallocatedId, CancellationToken.None);
            }

            await RevealAsync(parentId, CancellationToken.None);
            await RefreshSelectionAsync(CancellationToken.None);
            StatusMessage = "Container removed.";
        });
    }

    /// <summary>
    /// Validates a drag/drop move without touching the database. The target's
    /// loaded parent links make the self/descendant walk O(depth).
    /// </summary>
    public static bool CanMoveNode(InventoryNodeViewModel? source, InventoryNodeViewModel? target)
    {
        if (source is null || target is null ||
            source.IsPlaceholder || target.IsPlaceholder ||
            target.IsVirtualGroup ||
            !source.CanDrag || !target.CanAcceptDrop)
        {
            return false;
        }

        if (source.IsVirtualGroup)
        {
            return source.VirtualGroupKey is not null &&
                   source.ParentContainerId is Guid sourceContainerId &&
                   sourceContainerId != target.Id;
        }

        if (source.Id == target.Id || source.ParentContainerId == target.Id)
        {
            return false;
        }

        if (!source.IsContainer)
        {
            return true;
        }

        InventoryNodeViewModel? current = target;
        while (current is not null)
        {
            if (current.Id == source.Id)
            {
                return false;
            }

            current = current.ParentNode;
        }

        return true;
    }

    /// <summary>
    /// Moves a dragged node through the service layer, refreshes both affected
    /// branches, and reveals the moved node. Invalid or same-parent drops are
    /// no-ops with status feedback.
    /// </summary>
    public async Task MoveNodeAsync(
        InventoryNodeViewModel? source,
        InventoryNodeViewModel? target,
        CancellationToken cancellationToken = default)
    {
        if (source is null || target is null)
        {
            return;
        }

        if (!CanMoveNode(source, target))
        {
            StatusMessage = source.ParentContainerId == target.Id
                ? "The node is already in that container."
                : "That move is not allowed.";
            return;
        }

        CancellationToken token = cancellationToken.CanBeCanceled
            ? cancellationToken
            : _treeCancellation?.Token ?? CancellationToken.None;

        if (source.IsVirtualGroup)
        {
            await MoveVirtualGroupCoreAsync(
                source.ParentContainerId!.Value,
                source.VirtualGroupKey!,
                source.Name,
                target.Id,
                target.Name,
                token);
            return;
        }

        await RunAsync("Moving the node", async () =>
        {
            Guid? oldParentId = source.ParentContainerId;
            List<Guid> expandedDescendants = CaptureExpandedDescendants(source);

            await RunLocalWriteAsync(async () =>
            {
                if (source.Kind == NodeKind.Item)
                {
                    await _inventory.MoveItemAsync(source.Id, target.Id, token);
                }
                else
                {
                    await _inventory.MoveContainerAsync(source.Id, target.Id, token);
                }
            });

            ExternalChangeNotice = null;

            // Only discard the filter after the write succeeds. A rejected move
            // must leave the filtered tree and selection exactly as they were.
            ClearFilterBeforeMutation();

            if (oldParentId is Guid oldParent)
            {
                await RefreshNodeAsync(oldParent, token);
            }

            await RefreshNodeAsync(target.Id, token);
            await RevealAsync(source.Id, token);
            await RestoreExpandedDescendantsAsync(source.Id, expandedDescendants, token);
            await RefreshSelectionAsync(token);
            StatusMessage = $"Moved '{source.Name}' to '{target.Name}'.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanMoveSelectedVirtualGroup))]
    private async Task MoveSelectedVirtualGroupAsync()
    {
        if (SelectedNode is not { IsVirtualGroup: true, VirtualGroup: { } group } ||
            SelectedVirtualGroupMoveTarget is not { } target)
        {
            return;
        }

        CancellationToken token = _treeCancellation?.Token ?? CancellationToken.None;
        await MoveVirtualGroupCoreAsync(
            group.ContainerId,
            group.GroupKey,
            group.Name,
            target.Id,
            target.Label,
            token);
    }

    private async Task MoveVirtualGroupCoreAsync(
        Guid sourceContainerId,
        string groupKey,
        string groupName,
        Guid targetContainerId,
        string targetContainerName,
        CancellationToken cancellationToken)
    {
        await RunAsync("Moving the virtual group", async () =>
        {
            MoveVirtualGroupResult result = await RunLocalWriteAsync(() =>
                _inventory.MoveVirtualGroupAsync(sourceContainerId, groupKey, targetContainerId, cancellationToken));

            ExternalChangeNotice = null;

            // Only discard the filter after the write succeeds.
            ClearFilterBeforeMutation();

            await RefreshNodeAsync(sourceContainerId, cancellationToken);
            await RefreshNodeAsync(targetContainerId, cancellationToken);

            InventoryNodeViewModel? targetNode =
                await EnsureContainerExpandedAndLoadedAsync(targetContainerId, cancellationToken);
            InventoryNodeViewModel? destinationGroup =
                targetNode is not null && result.DestinationGroupKey is not null
                    ? FindVirtualGroupNode(targetContainerId, result.DestinationGroupKey)
                    : null;

            if (destinationGroup is not null)
            {
                SelectedNode = destinationGroup;
            }
            else if (result.FirstMovedItemId is Guid firstMovedItemId)
            {
                await RevealAsync(firstMovedItemId, cancellationToken);
            }

            await RefreshSelectionAsync(cancellationToken);
            StatusMessage = result.MovedItemCount == 0
                ? $"'{groupName}' is already in '{targetContainerName}'."
                : $"Moved {Plural(result.MovedItemCount, "item", "items")} in '{groupName}' to '{targetContainerName}'.";
        });
    }

    private async Task<InventoryNodeViewModel?> EnsureContainerExpandedAndLoadedAsync(
        Guid containerId,
        CancellationToken cancellationToken)
    {
        InventoryNodeViewModel? target = FindLoadedNode(containerId);

        if (target is null && RootNode is { } root)
        {
            IReadOnlyList<ContainerPathNode> path = await _tree.GetPathAsync(containerId, cancellationToken);
            InventoryNodeViewModel current = root;

            foreach (ContainerPathNode step in path)
            {
                if (step.Id == current.Id)
                {
                    continue;
                }

                await current.EnsureChildrenLoadedAsync(cancellationToken);
                InventoryNodeViewModel? next = current.Children.FirstOrDefault(
                    child => !child.IsVirtualGroup && child.Id == step.Id);
                if (next is null)
                {
                    return null;
                }

                next.IsExpanded = true;
                current = next;
            }

            await current.EnsureChildrenLoadedAsync(cancellationToken);
            target = containerId == current.Id
                ? current
                : current.Children.FirstOrDefault(child => !child.IsVirtualGroup && child.Id == containerId);
        }

        if (target is null || !target.IsContainer)
        {
            return null;
        }

        for (InventoryNodeViewModel? ancestor = target.ParentNode; ancestor is not null; ancestor = ancestor.ParentNode)
        {
            ancestor.IsExpanded = true;
        }

        await target.EnsureChildrenLoadedAsync(cancellationToken);
        target.IsExpanded = true;
        return target;
    }

    private static List<Guid> CaptureExpandedDescendants(InventoryNodeViewModel source)
    {
        List<(Guid Id, int Depth)> expanded = [];
        Stack<(InventoryNodeViewModel Node, int Depth)> pending = new();

        foreach (InventoryNodeViewModel child in source.Children)
        {
            if (!child.IsPlaceholder)
            {
                pending.Push((child, 1));
            }
        }

        while (pending.Count > 0)
        {
            (InventoryNodeViewModel node, int depth) = pending.Pop();

            if (node.IsExpanded)
            {
                expanded.Add((node.Id, depth));
            }

            foreach (InventoryNodeViewModel child in node.Children)
            {
                if (!child.IsPlaceholder)
                {
                    pending.Push((child, depth + 1));
                }
            }
        }

        return expanded
            .OrderBy(entry => entry.Depth)
            .Select(entry => entry.Id)
            .ToList();
    }

    private async Task RestoreExpandedDescendantsAsync(
        Guid sourceId,
        List<Guid> expandedDescendants,
        CancellationToken cancellationToken)
    {
        InventoryNodeViewModel? source = FindLoadedNode(sourceId);

        if (source is null || !source.IsContainer)
        {
            return;
        }

        await source.EnsureChildrenLoadedAsync(cancellationToken);

        foreach (Guid nodeId in expandedDescendants)
        {
            InventoryNodeViewModel? node = FindLoadedNode(nodeId);
            if (node is null || !node.IsContainer)
            {
                continue;
            }

            node.IsExpanded = true;
            await node.EnsureChildrenLoadedAsync(cancellationToken);
        }
    }

    [RelayCommand(CanExecute = nameof(CanExpandSelectedNode))]
    private void ExpandSelected()
    {
        if (SelectedNode is not { IsPlaceholder: false } node ||
            !(node.IsContainer ? node.ChildCount > 0 : node.IsVirtualGroup && node.Children.Count > 0))
        {
            return;
        }

        // Toggling the node is what the chevron does, so lazy loading and the
        // placeholder behave exactly the same; descendants keep their state.
        node.IsExpanded = true;
        StatusMessage = "Expanded.";
    }

    [RelayCommand(CanExecute = nameof(CanCollapseSelectedNode))]
    private void CollapseSelected()
    {
        if (SelectedNode is not { IsPlaceholder: false } node ||
            !(node.IsContainer ? node.ChildCount > 0 : node.IsVirtualGroup && node.Children.Count > 0))
        {
            return;
        }

        // Collapse only this container or virtual group. Unlike Collapse all,
        // descendants are left exactly as the user had them.
        node.IsExpanded = false;
        StatusMessage = "Collapsed.";
    }

    [RelayCommand(CanExecute = nameof(CanExpandAllSelectedNode))]
    private async Task ExpandAllAsync()
    {
        if (SelectedNode is not { IsContainer: true } node)
        {
            return;
        }

        CancellationToken token = _treeCancellation?.Token ?? CancellationToken.None;

        await RunAsync("Expanding the branch", async () =>
        {
            await ExpandBranchAsync(node, token);
            StatusMessage = "Expanded.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanCollapseAllSelectedNode))]
    private void CollapseAll()
    {
        if (SelectedNode is not { IsContainer: true } node)
        {
            return;
        }

        CollapseBranch(node);
        StatusMessage = "Collapsed.";
    }

    private static async Task ExpandBranchAsync(
        InventoryNodeViewModel node,
        CancellationToken cancellationToken)
    {
        // An explicit stack keeps a very deep tree from overflowing the call
        // stack. Children are pushed after their parent has loaded, so lazy
        // loading still happens one branch at a time and in the same order.
        Stack<InventoryNodeViewModel> pending = new();
        pending.Push(node);

        while (pending.Count > 0)
        {
            InventoryNodeViewModel current = pending.Pop();

            if (!current.IsContainer)
            {
                continue;
            }

            await current.EnsureChildrenLoadedAsync(cancellationToken);
            current.IsExpanded = true;

            foreach (InventoryNodeViewModel child in current.Children.ToArray())
            {
                if (!child.IsPlaceholder)
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static void CollapseBranch(InventoryNodeViewModel node)
    {
        Stack<InventoryNodeViewModel> pending = new();
        pending.Push(node);

        while (pending.Count > 0)
        {
            InventoryNodeViewModel current = pending.Pop();
            current.IsExpanded = false;

            foreach (InventoryNodeViewModel child in current.Children.ToArray())
            {
                if (!child.IsPlaceholder)
                {
                    pending.Push(child);
                }
            }
        }
    }

    private bool CanExpandAllSelectedNode() => CanExpandOrCollapseSelectedNode();

    private bool CanCollapseAllSelectedNode() => CanExpandOrCollapseSelectedNode();

    private bool CanExpandOrCollapseSelectedNode() =>
        HasDatabase && SelectedNode is { IsContainer: true, IsPlaceholder: false };

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task ManageTypesAsync()
    {
        await RunAsync("Managing types", async () =>
        {
            TypeEditorViewModel editor = new(
                _typeService,
                _confirmations,
                _changes,
                _profileService?.GetProfiles(),
                DefaultProfileKey,
                _profileCatalog);
            await editor.InitializeAsync(CancellationToken.None);
            await _dialogs.ShowTypeEditorAsync(editor);

            if (!editor.HasSavedChanges)
            {
                // Nothing was written, so no notice or refresh is stale and the
                // banner the user is reading must stay.
                StatusMessage = "Ready";
                return;
            }

            ExternalChangeNotice = null;
            ClearFilterBeforeMutation();

            // A type rename changes labels throughout the loaded branches.
            await RefreshLoadedSummariesAsync();
            await RefreshSelectionAsync(CancellationToken.None);
            StatusMessage = "Types updated.";
        });
    }

    [RelayCommand]
    private async Task OpenServerSettingsAsync()
    {
        InventoryWebServer? webServer = _webServer;
        IAppUserService? appUsers = _appUsers;

        if (webServer is null || appUsers is null)
        {
            StatusMessage = "The web server is not available in this build.";
            return;
        }

        await RunAsync("Opening the web server settings", async () =>
        {
            ServerSettingsViewModel settings = new(_workspace, webServer, appUsers, _files);
            await _dialogs.ShowServerSettingsAsync(settings);
            StatusMessage = "Ready";
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task ManageUsersAsync()
    {
        IAppUserService? appUsers = _appUsers;

        if (appUsers is null)
        {
            StatusMessage = "Web users are not available in this build.";
            return;
        }

        InventoryWebServer? webServer = _webServer;

        await RunAsync("Managing web users", async () =>
        {
            UsersViewModel users = new(appUsers, _confirmations, webServer);
            await _dialogs.ShowUsersAsync(users);
            StatusMessage = "Ready";
        });
    }

    [RelayCommand]
    private async Task OpenDatabaseAsync()
    {
        await RunAsync("Opening the database", async () =>
        {
            string? path = await _files.PickOpenDatabaseAsync();

            if (path is null)
            {
                StatusMessage = "Ready";
                return;
            }

            if (!await TryStopWebServerAsyncForSwitchAsync())
            {
                return;
            }

            string? previousPath = _workspace.CurrentDatabasePath;
            StopObservingDatabase();
            CancelPendingTreeAndSelectionLoads();

            try
            {
                await _workspace.OpenAsync(path, cancellationToken: CancellationToken.None);
                await AfterDatabaseOpenedAsync(CancellationToken.None);
            }
            catch
            {
                await RestorePreviousAsync(previousPath);
                throw;
            }

            StatusMessage = DatabaseOpenStatus($"Opened {Path.GetFileName(path)}.");
        });
    }

    [RelayCommand]
    private async Task CreateDatabaseAsync()
    {
        await RunAsync("Creating the database", async () =>
        {
            string? path = await _files.PickSaveDatabaseAsync(InventoryManagerPaths.DefaultDatabaseFileName);

            if (path is null)
            {
                StatusMessage = "Ready";
                return;
            }

            string? chosenProfileKey = null;

            if (_profileService is not null)
            {
                IReadOnlyList<InventoryProfileSummary> profiles = _profileService.GetProfiles();

                if (profiles.Count > 0)
                {
                    ProfileSelectionViewModel dialog = new(
                        profiles,
                        DefaultProfileKey ?? BuiltInTypes.DefaultProfileKey,
                        title: "Choose database profile",
                        prompt: "Choose the default inventory profile for this database. You can still pick and mix types from any profile later.",
                        confirmLabel: "Create database");

                    chosenProfileKey = await _dialogs.ShowChooseProfileAsync(dialog);

                    if (chosenProfileKey is null)
                    {
                        StatusMessage = "Ready";
                        return;
                    }
                }
            }

            if (!await TryStopWebServerAsyncForSwitchAsync())
            {
                return;
            }

            string? previousPath = _workspace.CurrentDatabasePath;
            StopObservingDatabase();
            CancelPendingTreeAndSelectionLoads();

            try
            {
                if (chosenProfileKey is not null)
                {
                    await _workspace.CreateAsync(path, chosenProfileKey, CancellationToken.None);
                }
                else
                {
                    await _workspace.CreateAsync(path, CancellationToken.None);
                }

                await AfterDatabaseOpenedAsync(CancellationToken.None);
            }
            catch
            {
                await RestorePreviousAsync(previousPath);
                throw;
            }

            StatusMessage = DatabaseOpenStatus($"Created {Path.GetFileName(path)}.");
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task ChangeDatabaseProfileAsync()
    {
        if (_profileService is null)
        {
            return;
        }

        await RunAsync("Updating the database profile", async () =>
        {
            IReadOnlyList<InventoryProfileSummary> profiles = _profileService.GetProfiles();

            if (profiles.Count == 0)
            {
                StatusMessage = "Ready";
                return;
            }

            string currentKey = await _profileService.GetDefaultProfileKeyAsync(CancellationToken.None);
            ProfileSelectionViewModel dialog = new(
                profiles,
                currentKey,
                title: "Database profile",
                prompt: "Choose the default inventory profile for this database. Type selectors default to this profile, and you can switch profiles at any time.",
                confirmLabel: "Save");

            string? chosenProfileKey = await _dialogs.ShowChooseProfileAsync(dialog);

            if (chosenProfileKey is null)
            {
                StatusMessage = "Ready";
                return;
            }

            await RunLocalWriteAsync(() => _profileService.SetDefaultProfileAsync(chosenProfileKey, CancellationToken.None));
            ExternalChangeNotice = null;
            await RefreshCurrentProfileAsync(CancellationToken.None);
            StatusMessage = HasCurrentProfile
                ? $"Database profile set to {CurrentProfileName}."
                : "Database profile updated.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanBackupDatabase))]
    private async Task BackupDatabaseAsync()
    {
        if (_backupService is null)
        {
            return;
        }

        await RunAsync("Backing up the database", async () =>
        {
            string baseName = CurrentDatabasePath is null
                ? "inventory"
                : Path.GetFileNameWithoutExtension(CurrentDatabasePath);

            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = "inventory";
            }

            string stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            string? path = await _files.PickSaveDatabaseBackupAsync($"{baseName}-backup-{stamp}.db");

            if (path is null)
            {
                StatusMessage = "Ready";
                return;
            }

            DatabaseBackupResult result = await _backupService.BackupAsync(
                path,
                RecentDatabasePaths(),
                overwrite: true,
                cancellationToken: CancellationToken.None);

            StatusMessage = "Database backed up.";

            await _confirmations.ShowMessageAsync(
                "Database backup complete",
                $"Saved a backup copy of the database to:\n{result.DestinationPath}");
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task ExportJsonLinesAsync()
    {
        await RunAsync("Exporting", async () =>
        {
            string baseName = CurrentDatabasePath is null
                ? "inventory"
                : Path.GetFileNameWithoutExtension(CurrentDatabasePath);

            string stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            string? path = await _files.PickSaveJsonLinesAsync($"{baseName}-{stamp}.jsonl");

            if (path is null)
            {
                StatusMessage = "Ready";
                return;
            }

            ExportOptionsViewModel options = new(path);
            bool? includeAttachments = await _dialogs.ShowExportOptionsAsync(options);

            if (includeAttachments is null)
            {
                StatusMessage = "Ready";
                return;
            }

            ExportResult result = await _exportService.ExportJsonLinesAsync(
                path,
                RecentDatabasePaths(),
                includeAttachments: includeAttachments.Value,
                cancellationToken: CancellationToken.None);

            StatusMessage = includeAttachments.Value
                ? $"Exported {result.RecordCount} records (including attachments)."
                : $"Exported {result.RecordCount} records.";

            string attachmentSummary = includeAttachments.Value
                ? " (including attachments)"
                : " (attachments excluded)";

            await _confirmations.ShowMessageAsync(
                "Export complete",
                $"Wrote {result.RecordCount} records{attachmentSummary} to:\n{path}");
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task ImportJsonLinesAsync()
    {
        await RunAsync("Importing JSON Lines", async () =>
        {
            string? path = await _files.PickOpenJsonLinesAsync();

            if (path is null)
            {
                StatusMessage = "Ready";
                return;
            }

            bool confirmed = await _confirmations.ConfirmAsync(
                "Import JSON Lines",
                "Imported content is attached under Unallocated. A backup of the current database is created first. Continue?",
                "Import");

            if (!confirmed)
            {
                StatusMessage = "Ready";
                return;
            }

            ImportResult result = await RunLocalWriteAsync(() => _importService.ImportJsonLinesAsync(path, CancellationToken.None));
            ExternalChangeNotice = null;
            await RefreshAfterImportAsync();
            StatusMessage = $"Imported {result.Containers} containers and {result.Items} items.";

            await _confirmations.ShowMessageAsync(
                "Import complete",
                $"Imported {result.Containers} containers, {result.Items} items, and {result.FieldValues} field values under Unallocated.");
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task ImportDatabaseAsync()
    {
        await RunAsync("Importing a database", async () =>
        {
            string? path = await _files.PickOpenDatabaseForImportAsync();

            if (path is null)
            {
                StatusMessage = "Ready";
                return;
            }

            bool confirmed = await _confirmations.ConfirmAsync(
                "Import a database",
                "The source database is read only. Its content is attached under Unallocated, and a backup of the current database is created first. Continue?",
                "Import");

            if (!confirmed)
            {
                StatusMessage = "Ready";
                return;
            }

            ImportResult result = await RunLocalWriteAsync(() => _importService.ImportDatabaseAsync(path, CancellationToken.None));
            ExternalChangeNotice = null;
            await RefreshAfterImportAsync();
            StatusMessage = $"Imported {result.Containers} containers and {result.Items} items.";

            await _confirmations.ShowMessageAsync(
                "Import complete",
                $"Imported {result.Containers} containers, {result.Items} items, and {result.FieldValues} field values under Unallocated.");
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task SearchAsync()
    {
        string query = SearchText.Trim();

        if (query.Length == 0)
        {
            RestoreUnfilteredTree();
            return;
        }

        await RunAsync("Searching", async () =>
        {
            if (!IsFiltered)
            {
                _unfilteredRoot = RootNode;
            }

            InventorySearchResult result = await _tree.SearchAsync(query, CancellationToken.None);
            ApplySearchResult(query, result);

            StatusMessage = result.MatchIds.Count == 0
                ? "No matches."
                : $"Found {result.MatchIds.Count} matching nodes.";
        });
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
        RestoreUnfilteredTree();
    }

    [RelayCommand(CanExecute = nameof(CanToggleGlobalVirtualGrouping))]
    private async Task ToggleGlobalVirtualGroupingAsync()
    {
        if (_virtualGrouping is null)
        {
            return;
        }

        bool next = !GlobalVirtualGroupingEnabled;

        await RunAsync("Updating virtual grouping", async () =>
        {
            await RunLocalWriteAsync(() => _virtualGrouping.SetGlobalEnabledAsync(next, CancellationToken.None));
            GlobalVirtualGroupingEnabled = next;
            ExternalChangeNotice = null;
            await RefreshLoadedTreeAsync(_treeCancellation?.Token ?? CancellationToken.None);
            StatusMessage = next
                ? "Virtual item grouping enabled."
                : "Virtual item grouping disabled.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerGrouping))]
    private Task SetSelectedContainerGroupingInheritAsync() =>
        SetSelectedContainerGroupingModeAsync(VirtualGroupingMode.Inherit);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerGrouping))]
    private Task SetSelectedContainerGroupingEnabledAsync() =>
        SetSelectedContainerGroupingModeAsync(VirtualGroupingMode.Enabled);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerGrouping))]
    private Task SetSelectedContainerGroupingDisabledAsync() =>
        SetSelectedContainerGroupingModeAsync(VirtualGroupingMode.Disabled);

    private async Task SetSelectedContainerGroupingModeAsync(VirtualGroupingMode mode)
    {
        if (_virtualGrouping is null ||
            SelectedNode is not { IsContainer: true, IsVirtualGroup: false } container ||
            container.Id == ReservedContainers.RootId)
        {
            return;
        }

        Guid containerId = container.Id;

        await RunAsync("Updating container virtual grouping", async () =>
        {
            await RunLocalWriteAsync(() => _virtualGrouping.SetContainerModeAsync(containerId, mode, CancellationToken.None));
            ClearFilterBeforeMutation();
            container.VirtualGroupingMode = mode;
            SelectedContainerGroupingMode = mode;
            ExternalChangeNotice = null;
            await RefreshNodeAsync(containerId, CancellationToken.None);
            await RefreshSelectionAsync(CancellationToken.None);
            StatusMessage = mode switch
            {
                VirtualGroupingMode.Enabled => $"Virtual grouping set to Always group for '{container.Name}'.",
                VirtualGroupingMode.Disabled => $"Virtual grouping set to Never group for '{container.Name}'.",
                _ => $"Virtual grouping set to Inherit global for '{container.Name}'.",
            };
        });
    }

    [RelayCommand(CanExecute = nameof(CanConfigureGlobalItemSort))]
    private Task ToggleGlobalItemSortDirectionAsync() =>
        SetGlobalItemSortAsync(
            GlobalItemSortField,
            GlobalItemSortDirection == SortDirection.Ascending
                ? SortDirection.Descending
                : SortDirection.Ascending);

    [RelayCommand(CanExecute = nameof(CanConfigureGlobalItemSort))]
    private Task SetGlobalItemSortFieldNameAsync() =>
        SetGlobalItemSortAsync(ItemSortField.Name, GlobalItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureGlobalItemSort))]
    private Task SetGlobalItemSortFieldExpiryAsync() =>
        SetGlobalItemSortAsync(ItemSortField.ExpiryDate, GlobalItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureGlobalItemSort))]
    private Task SetGlobalItemSortFieldMaintenanceAsync() =>
        SetGlobalItemSortAsync(ItemSortField.MaintenanceDate, GlobalItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureGlobalItemSort))]
    private Task SetGlobalItemSortDirectionAscendingAsync() =>
        SetGlobalItemSortAsync(GlobalItemSortField, SortDirection.Ascending);

    [RelayCommand(CanExecute = nameof(CanConfigureGlobalItemSort))]
    private Task SetGlobalItemSortDirectionDescendingAsync() =>
        SetGlobalItemSortAsync(GlobalItemSortField, SortDirection.Descending);

    private async Task SetGlobalItemSortAsync(ItemSortField field, SortDirection direction)
    {
        if (_itemSort is null || !HasDatabase || IsBusy)
        {
            SyncSelectedGlobalItemSortFieldChoice();
            return;
        }

        await RunAsync("Updating item sort", async () =>
        {
            await RunLocalWriteAsync(() => _itemSort.SetGlobalSortAsync(field, direction, CancellationToken.None));
            GlobalItemSortField = field;
            GlobalItemSortDirection = direction;
            SyncSelectedGlobalItemSortFieldChoice();
            ExternalChangeNotice = null;
            await RefreshLoadedTreeAsync(_treeCancellation?.Token ?? CancellationToken.None);
            StatusMessage =
                $"Item sort set to {GlobalItemSortFieldChoice.FormatLabel(field)} " +
                $"({ContainerSortDirectionChoice.FormatGlobalLabel(direction)}).";
        });

        SyncSelectedGlobalItemSortFieldChoice();
    }

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortInheritAsync() =>
        SetSelectedContainerSortAsync(ContainerItemSortField.Inherit, SelectedContainerItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortNameAsync() =>
        SetSelectedContainerSortAsync(ContainerItemSortField.Name, SelectedContainerItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortExpiryAsync() =>
        SetSelectedContainerSortAsync(ContainerItemSortField.ExpiryDate, SelectedContainerItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortMaintenanceAsync() =>
        SetSelectedContainerSortAsync(ContainerItemSortField.MaintenanceDate, SelectedContainerItemSortDirection);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortDirectionInheritAsync() =>
        SetSelectedContainerSortAsync(SelectedContainerItemSortField, ContainerSortDirection.Inherit);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortDirectionAscendingAsync() =>
        SetSelectedContainerSortAsync(SelectedContainerItemSortField, ContainerSortDirection.Ascending);

    [RelayCommand(CanExecute = nameof(CanConfigureSelectedContainerSort))]
    private Task SetSelectedContainerItemSortDirectionDescendingAsync() =>
        SetSelectedContainerSortAsync(SelectedContainerItemSortField, ContainerSortDirection.Descending);

    private async Task SetSelectedContainerSortAsync(
        ContainerItemSortField field,
        ContainerSortDirection direction)
    {
        if (_itemSort is null ||
            SelectedNode is not { IsContainer: true, IsVirtualGroup: false } container ||
            container.Id == ReservedContainers.RootId)
        {
            return;
        }

        Guid containerId = container.Id;

        await RunAsync("Updating container item sort", async () =>
        {
            await RunLocalWriteAsync(() => _itemSort.SetContainerSortAsync(containerId, field, direction, CancellationToken.None));
            ClearFilterBeforeMutation();
            container.ItemSortField = field;
            container.ItemSortDirection = direction;
            SelectedContainerItemSortField = field;
            SelectedContainerItemSortDirection = direction;
            ExternalChangeNotice = null;
            await RefreshNodeAsync(containerId, CancellationToken.None);
            await RefreshSelectionAsync(CancellationToken.None);
            StatusMessage =
                $"Item sort set to {ContainerItemSortFieldChoice.FormatLabel(field)} " +
                $"({ContainerSortDirectionChoice.FormatLabel(direction)}) for '{container.Name}'.";
        });
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task RefreshTreeAsync()
    {
        await RunAsync("Refreshing", async () =>
        {
            // Only drop a search filter once the refresh really runs; a busy
            // window must not clear the filter for a refresh that never happens.
            ClearFilterBeforeMutation();
            await RefreshLoadedTreeAsync(_treeCancellation?.Token ?? CancellationToken.None);
            ExternalChangeNotice = null;
            StatusMessage = "Refreshed.";
        });
    }

    [RelayCommand]
    private void DismissExternalChangeNotice() => ExternalChangeNotice = null;

    /// <summary>
    /// Opens the About dialog. Available with or without an open database, like
    /// the theme selector. It deliberately does not use <c>RunAsync</c>, so this
    /// read-only dialog does not flip the busy state or overwrite the status
    /// message.
    /// </summary>
    [RelayCommand]
    private async Task ShowAboutAsync()
    {
        if (IsBusy)
        {
            return;
        }

        AboutViewModel about = new(_applicationInfo);
        await _dialogs.ShowAboutAsync(about);
    }

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private Task OpenItemsReportAsync() => OpenReportsAsync(ReportKind.ItemsByContainer);

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private Task OpenMaintenanceReportAsync() => OpenReportsAsync(ReportKind.MaintenanceDue);

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private Task OpenExpiryReportAsync() => OpenReportsAsync(ReportKind.ExpiringSoon);

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private Task OpenResupplyReportAsync() => OpenReportsAsync(ReportKind.ItemResupply);

    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private Task OpenConsumptionReportAsync() => OpenReportsAsync(ReportKind.ConsumptionLog);

    /// <summary>
    /// Opens the read-only reports window for the selected subtree. Like About,
    /// it does not use <c>RunAsync</c>: the window reads the database without
    /// changing the shell's busy state or status message.
    /// </summary>
    private async Task OpenReportsAsync(ReportKind kind)
    {
        if (IsBusy)
        {
            return;
        }

        ReportsViewModel reports = new(
            _reportService,
            _reportExporter,
            _files,
            _confirmations,
            CurrentDatabasePath,
            RecentDatabasePaths(),
            ReportScopeContainerId(),
            kind);

        await _dialogs.ShowReportsAsync(reports);
    }

    /// <summary>
    /// Opens the read-only movement log scoped to the selection. An item lists
    /// that item's moves; a container other than Root lists every move into or out
    /// of it or one of its subcontainers; Root or no selection lists every move.
    /// Like the reports window it runs outside <c>RunAsync</c>, so reading the log
    /// never changes the shell's busy state or status message.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasDatabaseForCommand))]
    private async Task OpenMovementLogAsync()
    {
        if (IsBusy)
        {
            return;
        }

        Guid? nodeId = null;
        Guid? subtreeContainerId = null;

        if (_selectedDetails is NodeDetails details)
        {
            if (details.Kind == NodeKind.Item)
            {
                nodeId = details.Id;
            }
            else if (details.Id != ReservedContainers.RootId)
            {
                subtreeContainerId = details.Id;
            }
        }

        MovementLogViewModel movementLog = new(
            _movementLog,
            nodeId,
            _selectedDetails?.Name,
            subtreeContainerId);

        await _dialogs.ShowMovementLogAsync(movementLog);
    }

    [RelayCommand]
    private void DismissError() => ErrorMessage = null;

    private bool HasDatabaseForCommand() => HasDatabase;

    private bool CanBackupDatabase() => HasDatabase && !IsBusy && _backupService is not null;

    private bool CanEditSelectedNode() =>
        HasDatabase &&
        _selectedDetails is not null &&
        !ReservedContainers.IsImmutable(_selectedDetails.Id);

    private bool CanModifySelectedNode() =>
        HasDatabase &&
        _selectedDetails is not null &&
        ReservedContainers.IsOrdinary(_selectedDetails.Id);

    private bool CanToggleGlobalVirtualGrouping() =>
        HasDatabase && _virtualGrouping is not null;

    private bool CanConfigureSelectedContainerGrouping() =>
        CanConfigureContainerVirtualGrouping && _virtualGrouping is not null;

    private bool CanConfigureGlobalItemSort() =>
        HasDatabase && _itemSort is not null;

    private bool CanConfigureSelectedContainerSort() =>
        CanConfigureContainerVirtualGrouping && _itemSort is not null;

    private bool CanMoveSelectedVirtualGroup() =>
        HasDatabase &&
        IsVirtualGroupSelected &&
        SelectedNode is { IsVirtualGroup: true, VirtualGroup: not null } &&
        SelectedVirtualGroupMoveTarget is not null;

    /// <summary>
    /// Brackets one of the view model's own writes so the file watcher ignores
    /// exactly the events that write produced.
    /// </summary>
    private async Task RunLocalWriteAsync(Func<Task> write)
    {
        _changes.BeginLocalWrite();

        try
        {
            await write();
        }
        finally
        {
            _changes.EndLocalWrite();
        }
    }

    private async Task<T> RunLocalWriteAsync<T>(Func<Task<T>> write)
    {
        _changes.BeginLocalWrite();

        try
        {
            return await write();
        }
        finally
        {
            _changes.EndLocalWrite();
        }
    }

    private async Task RunAsync(string operation, Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = $"{operation}…";

        try
        {
            await action();
        }
        catch (NotAInventoryDatabaseException exception)
        {
            await ReportErrorAsync("Not an Inventory Manager database", exception.Message);
        }
        catch (InventoryFileException exception)
        {
            await ReportErrorAsync("File operation failed", exception.Message);
        }
        catch (FileNotFoundException exception)
        {
            await ReportErrorAsync("File operation failed", exception.Message);
        }
        catch (DirectoryNotFoundException exception)
        {
            await ReportErrorAsync("File operation failed", exception.Message);
        }
        catch (ImportException exception)
        {
            await ReportErrorAsync("Import failed", exception.Message);
        }
        catch (InventoryRuleException exception)
        {
            await ReportErrorAsync("Cannot complete the operation", exception.Message);
        }
        catch (UnauthorizedAccessException)
        {
            await ReportErrorAsync("Access denied", "Access to the selected file was denied.");
        }
        catch (IOException)
        {
            await ReportErrorAsync(
                "File operation failed",
                "The selected file could not be read or written. Check that it is not in use and try again.");
        }
        catch (Exception)
        {
            await ReportErrorAsync(
                "Something went wrong",
                "The operation failed unexpectedly. Try again, or check the database file.");
        }
        finally
        {
            IsBusy = false;
            StartQueuedExternalRefresh();
        }
    }

    private async Task ReportErrorAsync(string title, string message)
    {
        ErrorMessage = message;
        StatusMessage = "The last operation did not complete.";

        try
        {
            await _confirmations.ShowErrorAsync(title, message);
        }
        catch
        {
            // The inline banner already carries the message; a failing error
            // dialog must not take the application down.
        }
    }

    private async Task ReportStartupRecoveryAsync()
    {
        const string message =
            "The saved inventory database could not be opened. It may be corrupt or " +
            "from another version. Use Open database or Open recent to choose " +
            "another database, or create a new one.";

        CurrentDatabasePath = _workspace.CurrentDatabasePath;
        HasDatabase = CurrentDatabasePath is not null;
        if (!HasDatabase)
        {
            DefaultProfileKey = null;
            CurrentProfileName = null;
        }
        StatusMessage = "No database open.";
        ErrorMessage = message;

        try
        {
            await _confirmations.ShowErrorAsync("Database could not be opened", message);
        }
        catch
        {
            // The inline banner already carries the recovery instructions.
        }
    }

    private async Task AfterDatabaseOpenedAsync(
        CancellationToken cancellationToken,
        WorkspaceSettings? startupSettings = null)
    {
        ResetSearchState();
        ExternalChangeNotice = null;
        CurrentDatabasePath = _workspace.CurrentDatabasePath;
        HasDatabase = CurrentDatabasePath is not null;
        SelectedNode = null;
        ClearDetails();

        // Watch before the first read so a write that lands during the load is
        // not missed. A watcher that cannot start must not fail the open.
        StartObservingDatabaseBestEffort();

        await LoadTreeAsync(cancellationToken);
        await RefreshCurrentProfileAsync(cancellationToken);
        await RefreshGlobalVirtualGroupingAsync(cancellationToken);
        await RefreshGlobalItemSortAsync(cancellationToken);

        if (startupSettings is null)
        {
            await LoadRecentDatabasesAsync(cancellationToken);
        }
        else
        {
            // Reuse the startup settings; opening the database updated the file
            // on disk, so add the active path for this first display without
            // reading the settings file a second time.
            List<string> recent = [.. startupSettings.RecentDatabases];
            if (CurrentDatabasePath is not null &&
                !recent.Contains(
                    CurrentDatabasePath,
                    OperatingSystem.IsWindows()
                        ? StringComparer.OrdinalIgnoreCase
                        : StringComparer.Ordinal))
            {
                recent.Insert(0, CurrentDatabasePath);
            }

            if (recent.Count > 10)
            {
                recent.RemoveRange(10, recent.Count - 10);
            }

            LoadRecentDatabases(
                startupSettings with
                {
                    LastDatabasePath = CurrentDatabasePath,
                    RecentDatabases = recent,
                });
        }

        await StartWebServerBestEffortAsync();
        NotifyDatabaseCommands();
    }

    private void ApplySearchResult(string query, InventorySearchResult result)
    {
        SelectedNode = null;
        ClearDetails();

        if (result.Nodes.Count == 0 || result.MatchIds.Count == 0)
        {
            Roots.Clear();
            RootNode = null;
            IsFiltered = true;
            FilterStatusText = $"No inventory matches \"{query}\".";
            return;
        }

        Dictionary<Guid, InventoryNodeViewModel> nodes = [];

        foreach (NodeSummary summary in result.Nodes)
        {
            nodes[summary.Id] = new InventoryNodeViewModel(
                _tree,
                summary,
                OnNodeError,
                _profileCatalog,
                _treeCancellation?.Token ?? CancellationToken.None)
            {
                IsSearchMatch = result.MatchIds.Contains(summary.Id),
            };
        }

        foreach (NodeSummary summary in result.Nodes)
        {
            if (summary.ParentContainerId is Guid parentId &&
                nodes.TryGetValue(parentId, out InventoryNodeViewModel? parent))
            {
                InventoryNodeViewModel child = nodes[summary.Id];
                child.ParentNode = parent;
                parent.Children.Add(child);
            }
        }

        foreach (InventoryNodeViewModel node in nodes.Values)
        {
            if (!node.IsContainer)
            {
                continue;
            }

            // Filtered nodes are fully materialised, so lazy loading must stay
            // off and the badge should describe the included children.
            node.HasLoadedChildren = true;
            node.ChildCount = node.Children.Count;
            node.IsExpanded = node.Children.Count > 0;
        }

        NodeSummary? rootSummary = result.Nodes.FirstOrDefault(summary => summary.ParentContainerId is null);
        InventoryNodeViewModel root = rootSummary is not null && nodes.TryGetValue(rootSummary.Id, out InventoryNodeViewModel? rootNode)
            ? rootNode
            : nodes.Values.First();

        Roots.Clear();
        RootNode = root;
        Roots.Add(root);
        IsFiltered = true;
        FilterStatusText = result.MatchIds.Count == 1
            ? $"Showing 1 match for \"{query}\" (ancestors included)."
            : $"Showing {result.MatchIds.Count} matches for \"{query}\" (ancestors included).";
        NotifySelectionCommands();
    }

    private void RestoreUnfilteredTree()
    {
        if (!IsFiltered)
        {
            return;
        }

        // Keep the user on the same node when it survived the filter; the
        // filtered tree holds different view models for the same ids.
        Guid? selectedId = SelectedNode?.Id;

        SelectedNode = null;
        ClearDetails();
        Roots.Clear();
        RootNode = _unfilteredRoot;

        if (_unfilteredRoot is not null)
        {
            Roots.Add(_unfilteredRoot);
        }

        _unfilteredRoot = null;
        IsFiltered = false;
        FilterStatusText = null;
        NotifySelectionCommands();

        if (selectedId is Guid id && FindLoadedNode(id) is InventoryNodeViewModel restored)
        {
            if (restored.ParentNode is { IsVirtualGroup: true } parentGroup)
            {
                parentGroup.IsExpanded = true;
            }

            SelectedNode = restored;
        }
    }

    private void ClearFilterBeforeMutation()
    {
        if (!IsFiltered)
        {
            return;
        }

        SearchText = string.Empty;
        RestoreUnfilteredTree();
    }

    private void ResetSearchState()
    {
        _unfilteredRoot = null;
        SearchText = string.Empty;
        IsFiltered = false;
        FilterStatusText = null;
    }

    private async Task LoadTreeAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? previous = _treeCancellation;
        CancellationTokenSource next = new();
        _treeCancellation = next;
        CancellationToken treeToken = next.Token;

        if (previous is not null)
        {
            try
            {
                await previous.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
                // The previous source was already disposed by an overlapping cancellation.
            }
            finally
            {
                previous.Dispose();
            }
        }

        if (!ReferenceEquals(_treeCancellation, next) ||
            treeToken.IsCancellationRequested ||
            cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Roots.Clear();
        RootNode = null;

        NodeDetails rootDetails = await _tree.GetNodeAsync(ReservedContainers.RootId, cancellationToken)
            ?? throw new InvalidOperationException("The database has no Root container.");

        InventoryNodeViewModel root = new(
            _tree,
            rootDetails,
            OnNodeError,
            _profileCatalog,
            treeToken);

        await root.EnsureChildrenLoadedAsync(treeToken);
        root.IsExpanded = true;

        RootNode = root;
        Roots.Add(root);
    }

    private async Task RestorePreviousAsync(string? previousPath)
    {
        StopObservingDatabase();
        CancelPendingTreeAndSelectionLoads();
        ResetSearchState();
        SelectedNode = null;
        ClearDetails();

        if (previousPath is null)
        {
            await CloseWorkspaceBestEffortAsync();
            ResetOpenState();
            return;
        }

        try
        {
            await _workspace.OpenAsync(previousPath, cancellationToken: CancellationToken.None);
            CurrentDatabasePath = previousPath;
            HasDatabase = true;
            ExternalChangeNotice = null;
            StartObservingDatabaseBestEffort();
            await LoadTreeAsync(CancellationToken.None);
            await RefreshCurrentProfileAsync(CancellationToken.None);
            await RefreshGlobalVirtualGroupingAsync(CancellationToken.None);
            await RefreshGlobalItemSortAsync(CancellationToken.None);
            await StartWebServerBestEffortAsync();
            NotifyDatabaseCommands();
        }
        catch
        {
            await CloseWorkspaceBestEffortAsync();
            ResetOpenState();
        }
    }

    private async Task CloseWorkspaceBestEffortAsync()
    {
        try
        {
            await _workspace.CloseAsync();
        }
        catch (Exception)
        {
            // Best-effort cleanup so a close failure never masks the original
            // error that triggered the restore.
        }
    }

    private void ResetOpenState()
    {
        StopObservingDatabase();
        CancelPendingTreeAndSelectionLoads();
        ResetSearchState();
        ExternalChangeNotice = null;
        SelectedNode = null;
        ClearDetails();
        Roots.Clear();
        RootNode = null;
        CurrentDatabasePath = null;
        HasDatabase = false;
        DefaultProfileKey = null;
        CurrentProfileName = null;
        GlobalVirtualGroupingEnabled = false;
        ResetGlobalItemSortState();
    }

    private void CancelPendingTreeAndSelectionLoads()
    {
        _selectionCancellation?.Cancel();
        _selectionCancellation?.Dispose();
        _selectionCancellation = null;

        _treeCancellation?.Cancel();
        _treeCancellation?.Dispose();
        _treeCancellation = null;
    }

    private async Task RefreshCurrentProfileAsync(CancellationToken cancellationToken)
    {
        if (_profileService is null || !HasDatabase)
        {
            DefaultProfileKey = null;
            CurrentProfileName = null;
            return;
        }

        string key = await _profileService.GetDefaultProfileKeyAsync(cancellationToken);
        DefaultProfileKey = key;

        InventoryProfileSummary? profile = _profileService
            .GetProfiles()
            .FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.Ordinal));
        CurrentProfileName = profile?.Name ?? key;
    }

    private async Task RefreshGlobalVirtualGroupingAsync(CancellationToken cancellationToken)
    {
        if (_virtualGrouping is null || !HasDatabase)
        {
            GlobalVirtualGroupingEnabled = false;
            return;
        }

        GlobalVirtualGroupingEnabled = await _virtualGrouping.GetGlobalEnabledAsync(cancellationToken);
    }

    private async Task RefreshGlobalItemSortAsync(CancellationToken cancellationToken)
    {
        if (_itemSort is null || !HasDatabase)
        {
            ResetGlobalItemSortState();
            return;
        }

        GlobalItemSortSettings settings = await _itemSort.GetGlobalSortAsync(cancellationToken);
        GlobalItemSortField = settings.Field;
        GlobalItemSortDirection = settings.Direction;
        SyncSelectedGlobalItemSortFieldChoice();
    }

    private void ResetGlobalItemSortState()
    {
        GlobalItemSortField = ItemSortField.Name;
        GlobalItemSortDirection = SortDirection.Ascending;
        SyncSelectedGlobalItemSortFieldChoice();
    }

    private void SyncSelectedGlobalItemSortFieldChoice()
    {
        _suppressGlobalSortPersistence = true;
        try
        {
            SelectedGlobalItemSortFieldChoice = GlobalItemSortFieldChoice.For(GlobalItemSortField);
        }
        finally
        {
            _suppressGlobalSortPersistence = false;
        }
    }

    private async Task HandleSavedAsync(EditorSaveResult result, Guid? oldParentId)
    {
        // The write already succeeded; any earlier "changed on disk" notice is
        // stale now.
        ExternalChangeNotice = null;
        ClearFilterBeforeMutation();

        if (oldParentId is Guid oldParent && oldParent != result.ParentContainerId)
        {
            await RefreshNodeAsync(oldParent, CancellationToken.None);
        }

        await RefreshNodeAsync(result.ParentContainerId, CancellationToken.None);

        if (!result.IsNew && FindLoadedNode(result.NodeId) is { IsContainer: true, HasLoadedChildren: true })
        {
            await RefreshNodeAsync(result.NodeId, CancellationToken.None);
        }

        await RevealAsync(result.NodeId, CancellationToken.None);
        await RefreshSelectionAsync(CancellationToken.None);
    }

    private async Task RefreshAfterImportAsync()
    {
        ClearFilterBeforeMutation();
        InventoryNodeViewModel? unallocated = FindLoadedNode(ReservedContainers.UnallocatedId);

        if (unallocated is not null)
        {
            await unallocated.EnsureChildrenLoadedAsync(CancellationToken.None);
            unallocated.IsExpanded = true;
            await unallocated.RefreshAsync(CancellationToken.None);
            await RefreshAncestorSummariesAsync(unallocated, CancellationToken.None);
        }

        await RefreshSelectionAsync(CancellationToken.None);
    }

    private async Task RevealAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        InventoryNodeViewModel? root = RootNode;

        if (root is null)
        {
            return;
        }

        if (nodeId == root.Id)
        {
            SelectedNode = root;
            return;
        }

        IReadOnlyList<ContainerPathNode> path = await _tree.GetPathAsync(nodeId, cancellationToken);
        InventoryNodeViewModel current = root;

        foreach (ContainerPathNode container in path)
        {
            if (container.Id == current.Id)
            {
                continue;
            }

            await current.EnsureChildrenLoadedAsync(cancellationToken);

            InventoryNodeViewModel? next = current.Children.FirstOrDefault(child => child.Id == container.Id);
            if (next is null)
            {
                return;
            }

            await next.EnsureChildrenLoadedAsync(cancellationToken);
            next.IsExpanded = true;
            current = next;
        }

        await current.EnsureChildrenLoadedAsync(cancellationToken);

        InventoryNodeViewModel? target = current.Children.FirstOrDefault(child =>
            !child.IsVirtualGroup && child.Id == nodeId);

        if (target is null)
        {
            foreach (InventoryNodeViewModel groupNode in current.Children)
            {
                if (!groupNode.IsVirtualGroup)
                {
                    continue;
                }

                InventoryNodeViewModel? member = groupNode.Children.FirstOrDefault(child => child.Id == nodeId);
                if (member is not null)
                {
                    groupNode.IsExpanded = true;
                    target = member;
                    break;
                }
            }
        }

        if (target is not null)
        {
            // Expand the destination before selecting it. Avalonia's
            // TreeView.SelectedItem only reliably selects a realized item.
            target.IsExpanded = true;
            SelectedNode = target;
            return;
        }

        if (current.Id == nodeId)
        {
            SelectedNode = current;
        }
    }

    private async Task RefreshNodeAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        InventoryNodeViewModel? node = FindLoadedNode(nodeId);

        if (node is not null)
        {
            await node.RefreshAsync(cancellationToken);
            await RefreshAncestorSummariesAsync(node, cancellationToken);
            return;
        }

        IReadOnlyList<ContainerPathNode> ancestors;
        try
        {
            ancestors = await _tree.GetAncestorsAsync(nodeId, cancellationToken);
        }
        catch (InventoryRuleException)
        {
            return;
        }

        foreach (ContainerPathNode ancestor in ancestors)
        {
            InventoryNodeViewModel? loaded = FindLoadedNode(ancestor.Id);
            if (loaded is not null && loaded.IsContainer)
            {
                await loaded.RefreshSummaryAsync(cancellationToken);
            }
        }
    }

    private static async Task RefreshAncestorSummariesAsync(
        InventoryNodeViewModel node,
        CancellationToken cancellationToken)
    {
        HashSet<Guid> visited = [node.Id];
        InventoryNodeViewModel? current = node.ParentNode;

        while (current is not null && visited.Add(current.Id))
        {
            if (current.IsContainer)
            {
                await current.RefreshSummaryAsync(cancellationToken);
            }

            current = current.ParentNode;
        }
    }

    private void OnDatabaseChanged(object? sender, EventArgs e)
    {
        if (_disposed || !HasDatabase)
        {
            return;
        }

        _externalRefreshQueued = true;
        StartQueuedExternalRefresh();
    }

    private void StartQueuedExternalRefresh()
    {
        if (_disposed ||
            !_externalRefreshQueued ||
            _externalRefreshRunning ||
            IsBusy ||
            !HasDatabase)
        {
            return;
        }

        _externalRefreshQueued = false;
        _externalRefreshRunning = true;
        IsBusy = true;
        _ = RunExternalRefreshAsync();
    }

    private async Task RunExternalRefreshAsync()
    {
        try
        {
            CancellationToken token = _treeCancellation?.Token ?? CancellationToken.None;
            bool filterReapplied = await RefreshLoadedTreePreservingSearchAsync(token);
            // A refresh that succeeded supersedes any earlier load failure notice.
            ErrorMessage = null;
            ExternalChangeNotice = filterReapplied
                ? "The database changed on disk. The view was refreshed and the search filter was re-applied."
                : "The database changed on disk. The view was refreshed.";
            StatusMessage = "Refreshed from disk.";
        }
        catch (OperationCanceledException)
        {
            // A database switch or window close superseded this refresh.
        }
        catch (Exception)
        {
            ExternalChangeNotice =
                "The database changed on disk, but the view could not be refreshed. Press Refresh to try again.";
            StatusMessage = "The view could not be refreshed.";
            ErrorMessage =
                "The database changed on disk and the view could not be refreshed. Press Refresh to try again.";
        }
        finally
        {
            IsBusy = false;
            _externalRefreshRunning = false;
            StartQueuedExternalRefresh();
        }
    }

    /// <summary>
    /// Refreshes the real tree in place and then re-applies the active search, so
    /// a background refresh does not throw the user's filter or selection away.
    /// </summary>
    /// <returns>True when a search filter had to be re-applied.</returns>
    private async Task<bool> RefreshLoadedTreePreservingSearchAsync(CancellationToken cancellationToken)
    {
        string query = SearchText.Trim();
        bool wasFiltered = IsFiltered;
        Guid? selectedId = SelectedNode is { IsVirtualGroup: false } ? SelectedNode.Id : null;
        string? selectedGroupKey = SelectedNode is { IsVirtualGroup: true } vg ? vg.VirtualGroupKey : null;
        Guid? selectedGroupContainerId = SelectedNode is { IsVirtualGroup: true } vgParent ? vgParent.ParentContainerId : null;

        if (wasFiltered)
        {
            // Restoring the real tree keeps SearchText, but it clears the captured
            // unfiltered root; it is captured again once the branches are current.
            RestoreUnfilteredTree();
        }

        List<Guid> expandedIds = CaptureExpandedContainers();
        List<(Guid ContainerId, string GroupKey)> expandedGroups = CaptureExpandedVirtualGroups();

        await RefreshLoadedBranchesAsync(cancellationToken);
        await RestoreExpandedContainersAsync(expandedIds, cancellationToken);
        RestoreExpandedVirtualGroups(expandedGroups);
        await RefreshGlobalVirtualGroupingAsync(cancellationToken);
        await RefreshGlobalItemSortAsync(cancellationToken);
        await RestoreSelectionAsync(selectedId, selectedGroupContainerId, selectedGroupKey, cancellationToken);
        await RefreshCurrentProfileAsync(cancellationToken);

        if (!wasFiltered)
        {
            return false;
        }

        if (query.Length == 0)
        {
            // The filter was already being cleared and had nothing to re-apply.
            return false;
        }

        // Cleared later, the search must restore this refreshed tree rather than
        // an empty one, so capture it before the filtered tree replaces RootNode.
        _unfilteredRoot = RootNode;

        InventorySearchResult result = await _tree.SearchAsync(query, cancellationToken);
        ApplySearchResult(query, result);
        await RestoreSelectionAsync(selectedId, selectedGroupContainerId, selectedGroupKey, cancellationToken);
        return true;
    }

    private async Task RefreshLoadedTreeAsync(CancellationToken cancellationToken)
    {
        if (IsFiltered)
        {
            // The manual refresh deliberately drops a search filter.
            ClearFilterBeforeMutation();
        }

        Guid? selectedId = SelectedNode is { IsVirtualGroup: false } ? SelectedNode.Id : null;
        string? selectedGroupKey = SelectedNode is { IsVirtualGroup: true } vg ? vg.VirtualGroupKey : null;
        Guid? selectedGroupContainerId = SelectedNode is { IsVirtualGroup: true } vgParent ? vgParent.ParentContainerId : null;
        List<Guid> expandedIds = CaptureExpandedContainers();
        List<(Guid ContainerId, string GroupKey)> expandedGroups = CaptureExpandedVirtualGroups();

        await RefreshLoadedBranchesAsync(cancellationToken);
        await RestoreExpandedContainersAsync(expandedIds, cancellationToken);
        RestoreExpandedVirtualGroups(expandedGroups);
        await RefreshGlobalVirtualGroupingAsync(cancellationToken);
        await RefreshGlobalItemSortAsync(cancellationToken);
        await RestoreSelectionAsync(selectedId, selectedGroupContainerId, selectedGroupKey, cancellationToken);
        await RefreshCurrentProfileAsync(cancellationToken);
    }

    private async Task RestoreSelectionAsync(
        Guid? selectedId,
        Guid? selectedGroupContainerId,
        string? selectedGroupKey,
        CancellationToken cancellationToken)
    {
        if (selectedGroupKey is not null && selectedGroupContainerId is Guid containerId)
        {
            InventoryNodeViewModel? groupNode = FindVirtualGroupNode(containerId, selectedGroupKey);

            if (groupNode is null)
            {
                SelectedNode = null;
            }
            else if (!ReferenceEquals(groupNode, SelectedNode))
            {
                SelectedNode = groupNode;
            }
            else
            {
                await RefreshSelectionAsync(cancellationToken);
            }

            return;
        }

        if (selectedId is not Guid id)
        {
            return;
        }

        InventoryNodeViewModel? current = FindLoadedNode(id);

        if (current is null)
        {
            SelectedNode = null;
        }
        else if (!ReferenceEquals(current, SelectedNode))
        {
            if (current.ParentNode is { IsVirtualGroup: true } parentGroup)
            {
                parentGroup.IsExpanded = true;
            }

            SelectedNode = current;
        }
        else
        {
            if (current.ParentNode is { IsVirtualGroup: true } parentGroup)
            {
                parentGroup.IsExpanded = true;
            }

            await RefreshSelectionAsync(cancellationToken);
        }
    }

    private async Task RefreshLoadedBranchesAsync(CancellationToken cancellationToken)
    {
        if (RootNode is not { IsPlaceholder: false } root)
        {
            return;
        }

        Queue<InventoryNodeViewModel> pending = new();
        HashSet<Guid> visited = [];
        pending.Enqueue(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            InventoryNodeViewModel node = pending.Dequeue();

            if (node.IsPlaceholder || node.IsVirtualGroup || !visited.Add(node.Id) || !IsAttached(node))
            {
                continue;
            }

            await node.RefreshAsync(cancellationToken);

            if (!node.IsContainer)
            {
                continue;
            }

            foreach (InventoryNodeViewModel child in node.Children.ToArray())
            {
                if (!child.IsPlaceholder && child.IsContainer && child.HasLoadedChildren)
                {
                    pending.Enqueue(child);
                }
            }
        }
    }

    private List<Guid> CaptureExpandedContainers()
    {
        List<Guid> expanded = [];

        foreach (InventoryNodeViewModel node in EnumerateLoadedNodes())
        {
            if (node.IsContainer && node.IsExpanded)
            {
                expanded.Add(node.Id);
            }
        }

        return expanded;
    }

    private List<(Guid ContainerId, string GroupKey)> CaptureExpandedVirtualGroups()
    {
        List<(Guid ContainerId, string GroupKey)> expanded = [];

        foreach (InventoryNodeViewModel node in EnumerateLoadedNodes())
        {
            if (node.IsVirtualGroup &&
                node.IsExpanded &&
                node.ParentContainerId is Guid containerId &&
                node.VirtualGroupKey is not null)
            {
                expanded.Add((containerId, node.VirtualGroupKey));
            }
        }

        return expanded;
    }

    private void RestoreExpandedVirtualGroups(List<(Guid ContainerId, string GroupKey)> expandedGroups)
    {
        foreach ((Guid containerId, string groupKey) in expandedGroups)
        {
            InventoryNodeViewModel? groupNode = FindVirtualGroupNode(containerId, groupKey);
            if (groupNode is not null)
            {
                groupNode.IsExpanded = true;
            }
        }
    }

    private InventoryNodeViewModel? FindVirtualGroupNode(Guid containerId, string groupKey)
    {
        InventoryNodeViewModel? container = FindLoadedNode(containerId);
        if (container is null)
        {
            return null;
        }

        return container.Children.FirstOrDefault(child =>
            child.IsVirtualGroup &&
            string.Equals(child.VirtualGroupKey, groupKey, StringComparison.Ordinal));
    }

    /// <summary>
    /// Re-expands branches that survived a refresh. Existing view models keep
    /// their state on their own; this reconstitutes branches that were moved by
    /// another process and therefore had to be recreated under a new parent.
    /// </summary>
    private async Task RestoreExpandedContainersAsync(
        List<Guid> expandedIds,
        CancellationToken cancellationToken)
    {
        foreach (Guid id in expandedIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            InventoryNodeViewModel? node = FindLoadedNode(id);

            if (node is null || !node.IsContainer)
            {
                continue;
            }

            node.IsExpanded = true;
            await node.EnsureChildrenLoadedAsync(cancellationToken);
        }
    }

    /// <summary>
    /// A refresh can remove or move a node that was queued earlier. Walking the
    /// parent links avoids touching a detached view model.
    /// </summary>
    private bool IsAttached(InventoryNodeViewModel node)
    {
        InventoryNodeViewModel? current = node;

        while (current is not null)
        {
            if (ReferenceEquals(current, RootNode))
            {
                return true;
            }

            current = current.ParentNode;
        }

        return false;
    }

    /// <summary>
    /// Starts watching the active database. A watcher that cannot start is a
    /// degraded mode, not a failed open: the tree still loads and the user can
    /// refresh by hand.
    /// </summary>
    private void StartObservingDatabaseBestEffort()
    {
        try
        {
            StartObservingDatabase();
        }
        catch (Exception)
        {
            StopObservingDatabase();
            ExternalChangeNotice =
                "Automatic refresh is unavailable for this database. Use Refresh to reload it after " +
                "another program changes it.";
        }
    }

    private void StartObservingDatabase()
    {
        if (_disposed || CurrentDatabasePath is null)
        {
            StopObservingDatabase();
            return;
        }

        _changes.Start(CurrentDatabasePath);
    }

    private void StopObservingDatabase()
    {
        _externalRefreshQueued = false;
        _changes.Stop();
    }

    /// <summary>
    /// Stops the embedded server before a database switch. The server is bound to
    /// one database, so it must not keep serving while the workspace changes. A
    /// stop that fails leaves the old server possibly running; the switch is then
    /// aborted rather than letting an in-flight request reach the new database.
    /// </summary>
    private async Task<bool> TryStopWebServerAsyncForSwitchAsync()
    {
        if (_webServer is null)
        {
            return true;
        }

        ServerStatus status = await _webServer.StopAsync(CancellationToken.None);

        if (!status.IsRunning)
        {
            return true;
        }

        StatusMessage = status.LastError
            ?? "The database was not switched because the web server could not be stopped.";
        return false;
    }

    /// <summary>
    /// Starts the embedded server after a database opens, if the saved settings
    /// enable it. A failure is a status message, never a failed open or a crash.
    /// </summary>
    private async Task StartWebServerBestEffortAsync()
    {
        if (_webServer is null)
        {
            return;
        }

        try
        {
            await _webServer.StartIfEnabledAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            // ApplyAsync already records the reason; this guard only keeps an
            // unexpected failure from failing the database open.
        }
    }

    /// <summary>
    /// The status bar text after a database opens. A server start failure is
    /// reported here without hiding the fact that the database opened.
    /// </summary>
    private string DatabaseOpenStatus(string success) =>
        _webServer?.Status.LastError is { } error
            ? _webServer.Status.IsRunning
                ? $"Web server running with a warning: {error}"
                : $"Web server stopped: {error}"
            : success;

    private async Task RefreshLoadedSummariesAsync()
    {
        foreach (InventoryNodeViewModel node in EnumerateLoadedNodes().ToList())
        {
            await node.RefreshSummaryAsync(CancellationToken.None);
        }

        foreach (InventoryNodeViewModel node in EnumerateLoadedNodes()
                     .Where(static n => n.IsContainer &&
                                        n.HasLoadedChildren &&
                                        n.Children.Any(static child => child.IsVirtualGroup))
                     .ToList())
        {
            await node.LoadChildrenAsync(forceReload: true, CancellationToken.None);
        }
    }

    private IEnumerable<InventoryNodeViewModel> EnumerateLoadedNodes()
    {
        Stack<InventoryNodeViewModel> stack = new();

        foreach (InventoryNodeViewModel root in Roots)
        {
            stack.Push(root);
        }

        while (stack.Count > 0)
        {
            InventoryNodeViewModel node = stack.Pop();

            if (node.IsPlaceholder)
            {
                continue;
            }

            yield return node;

            foreach (InventoryNodeViewModel child in node.Children)
            {
                stack.Push(child);
            }
        }
    }

    private Task RefreshSelectionAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedNode is null)
        {
            return Task.CompletedTask;
        }

        CancellationToken token = cancellationToken.CanBeCanceled
            ? cancellationToken
            : _treeCancellation?.Token ?? CancellationToken.None;

        return LoadSelectionAsync(SelectedNode, token);
    }

    private async Task LoadSelectionObservedAsync(
        InventoryNodeViewModel? node,
        CancellationToken cancellationToken)
    {
        try
        {
            await LoadSelectionAsync(node, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // A newer selection or a database switch superseded this load.
        }
        catch (Exception)
        {
            ErrorMessage = "The selected node could not be loaded. Refresh and try again.";
            StatusMessage = "Could not load the selection.";
        }
    }

    private async Task LoadSelectionAsync(
        InventoryNodeViewModel? node,
        CancellationToken cancellationToken)
    {
        if (node is null)
        {
            ClearDetails();
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (node.IsVirtualGroup && node.VirtualGroup is { } group)
        {
            Guid pathQueryId = group.Members.Count > 0 ? group.Members[0].Id : group.ContainerId;
            IReadOnlyList<ContainerPathNode> groupPath = await _tree.GetPathAsync(pathQueryId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (!ReferenceEquals(SelectedNode, node))
            {
                return;
            }

            IReadOnlyList<ParentOption> moveTargets = ParentOptionFactory
                .Build(choices)
                .Where(option => option.Id != group.ContainerId)
                .ToList();

            ApplyVirtualGroupDetails(node, group, moveTargets);
            SelectedPathText = string.Join(" / ", groupPath.Select(step => step.Name).Append(group.Name));
            return;
        }

        NodeDetails? details = await _tree.GetNodeAsync(node.Id, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (!ReferenceEquals(SelectedNode, node))
        {
            return;
        }

        if (details is null)
        {
            ClearDetails();
            return;
        }

        ApplyDetails(details);

        IReadOnlyList<ContainerPathNode> path = await _tree.GetPathAsync(node.Id, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (!ReferenceEquals(SelectedNode, node))
        {
            return;
        }

        SelectedPathText = string.Join(" / ", path.Select(step => step.Name).Append(details.Name));
    }

    private void ApplyDetails(NodeDetails details)
    {
        _selectedDetails = details;

        HasSelection = true;
        IsVirtualGroupSelected = false;
        ShowSelectedInventoryFields =
            details.Kind == NodeKind.Item &&
            !(details.ItemKind is ItemKind kind && ItemKindRules.IsContent(kind));
        IsContainerSelected = details.Kind == NodeKind.Container;
        IsSelectedSystemNode = details.IsSystem;
        SelectedContainerGroupingMode = details.Kind == NodeKind.Container
            ? details.VirtualGroupingMode
            : VirtualGroupingMode.Inherit;
        SelectedContainerItemSortField = details.Kind == NodeKind.Container
            ? details.ItemSortField
            : ContainerItemSortField.Inherit;
        SelectedContainerItemSortDirection = details.Kind == NodeKind.Container
            ? details.ItemSortDirection
            : ContainerSortDirection.Inherit;
        SelectedName = details.Name;
        SelectedTypeName = details.TypeName;
        SelectedIdText = details.Id.ToString("D");
        SelectedCreatedText = FormatTimestamp(details.CreatedAt);
        SelectedUpdatedText = FormatTimestamp(details.UpdatedAt);
        SelectedChildCountText = details.Kind == NodeKind.Container
            ? Plural(details.ChildCount, "direct child", "direct children")
            : null;
        SelectedTotalItemsText = details.Kind == NodeKind.Container
            ? $"Total items (including items in sub-containers): {details.TotalItemCount.ToString(CultureInfo.CurrentCulture)}"
            : null;
        SelectedTotalQuantityText = details.Kind == NodeKind.Container
            ? $"Total quantity (including items in sub-containers): {FormatQuantity(details.TotalItemQuantity)}"
            : null;
        SelectedGroupMemberCountText = null;
        SelectedGroupTotalQuantityText = null;
        SelectedQuantityText = details.Quantity?.ToString("0.#########", CultureInfo.CurrentCulture);
        SelectedMinimumQuantityText =
            details.MinimumQuantity?.ToString("0.#########", CultureInfo.CurrentCulture) ?? "—";
        CanConsumeSelected =
            HasDatabase &&
            details.Kind == NodeKind.Item &&
            !(details.ItemKind is ItemKind itemKind && ItemKindRules.IsContent(itemKind)) &&
            details.Quantity is double quantity &&
            quantity > 0;
        SelectedExpiryText = FormatDate(details.ExpiryDate) ?? "—";
        SelectedMaintenanceText = FormatDate(details.MaintenanceDate) ?? "—";

        SelectedFieldValues.Clear();
        foreach (FieldValueView value in details.FieldValues)
        {
            SelectedFieldValues.Add(FieldValueDisplayViewModel.From(value));
        }

        HasFieldValues = SelectedFieldValues.Count > 0;

        SelectedListItems.Clear();
        SelectedAttachments.Clear();
        SelectedGroupMembers.Clear();
        VirtualGroupMoveTargets.Clear();
        SelectedVirtualGroupMoveTarget = null;
        SelectedNotes = details.NoteText;
        HasSelectedNotes = !string.IsNullOrWhiteSpace(SelectedNotes);

        if (details.ListEntries is { } listEntries)
        {
            foreach (ItemListEntryView item in listEntries)
            {
                SelectedListItems.Add(new ChecklistItemDisplayViewModel(item.Text, item.IsChecked));
            }
        }

        if (details.Attachment is { } attachment)
        {
            SelectedAttachments.Add(new AttachmentDisplayViewModel(attachment));
        }

        HasSelectedListItems = SelectedListItems.Count > 0;
        HasSelectedAttachments = SelectedAttachments.Count > 0;
        NotifySelectionCommands();
    }

    private void ApplyVirtualGroupDetails(
        InventoryNodeViewModel groupNode,
        VirtualItemGroup group,
        IReadOnlyList<ParentOption> moveTargets)
    {
        _selectedDetails = null;

        HasSelection = true;
        IsVirtualGroupSelected = true;
        ShowSelectedInventoryFields = false;
        IsContainerSelected = false;
        IsSelectedSystemNode = false;
        SelectedContainerGroupingMode = VirtualGroupingMode.Inherit;
        SelectedContainerItemSortField = ContainerItemSortField.Inherit;
        SelectedContainerItemSortDirection = ContainerSortDirection.Inherit;
        SelectedName = group.Name;
        SelectedTypeName = group.TypeName;
        SelectedIdText = null;
        SelectedCreatedText = null;
        SelectedUpdatedText = null;
        SelectedChildCountText = null;
        SelectedGroupMemberCountText = group.Members.Count.ToString(CultureInfo.CurrentCulture);
        SelectedGroupTotalQuantityText = FormatQuantity(group.TotalQuantity);
        SelectedQuantityText = SelectedGroupTotalQuantityText;
        SelectedMinimumQuantityText = FormatQuantity(group.MinimumQuantity);
        CanConsumeSelected = false;
        SelectedExpiryText = FormatDate(group.ExpiryDate) ?? "—";
        SelectedMaintenanceText = FormatDate(group.MaintenanceDate) ?? "—";

        SelectedFieldValues.Clear();
        foreach (FieldValueView value in group.FieldValues)
        {
            SelectedFieldValues.Add(FieldValueDisplayViewModel.From(value));
        }

        HasFieldValues = SelectedFieldValues.Count > 0;

        SelectedListItems.Clear();
        SelectedAttachments.Clear();
        SelectedNotes = null;
        HasSelectedNotes = false;
        HasSelectedListItems = false;
        HasSelectedAttachments = false;

        SelectedGroupMembers.Clear();
        foreach (NodeSummary member in group.Members)
        {
            Guid memberId = member.Id;
            SelectedGroupMembers.Add(new VirtualGroupMemberViewModel(member, id =>
            {
                InventoryNodeViewModel? target = groupNode.Children.FirstOrDefault(child => child.Id == id)
                    ?? FindLoadedNode(id);

                if (target is null)
                {
                    return;
                }

                groupNode.IsExpanded = true;
                SelectedNode = target;
            }));
        }

        VirtualGroupMoveTargets.Clear();
        foreach (ParentOption option in moveTargets)
        {
            VirtualGroupMoveTargets.Add(option);
        }

        SelectedVirtualGroupMoveTarget = null;

        NotifySelectionCommands();
    }

    private void ClearDetails()
    {
        _selectedDetails = null;
        HasSelection = false;
        IsVirtualGroupSelected = false;
        ShowSelectedInventoryFields = false;
        IsContainerSelected = false;
        IsSelectedSystemNode = false;
        SelectedContainerGroupingMode = VirtualGroupingMode.Inherit;
        SelectedContainerItemSortField = ContainerItemSortField.Inherit;
        SelectedContainerItemSortDirection = ContainerSortDirection.Inherit;
        SelectedName = null;
        SelectedTypeName = null;
        SelectedPathText = null;
        SelectedIdText = null;
        SelectedCreatedText = null;
        SelectedUpdatedText = null;
        SelectedChildCountText = null;
        SelectedTotalItemsText = null;
        SelectedTotalQuantityText = null;
        SelectedGroupMemberCountText = null;
        SelectedGroupTotalQuantityText = null;
        SelectedQuantityText = null;
        SelectedMinimumQuantityText = null;
        CanConsumeSelected = false;
        SelectedExpiryText = null;
        SelectedMaintenanceText = null;
        SelectedFieldValues.Clear();
        HasFieldValues = false;
        SelectedNotes = null;
        HasSelectedNotes = false;
        SelectedListItems.Clear();
        HasSelectedListItems = false;
        SelectedAttachments.Clear();
        HasSelectedAttachments = false;
        SelectedGroupMembers.Clear();
        VirtualGroupMoveTargets.Clear();
        SelectedVirtualGroupMoveTarget = null;
        NotifySelectionCommands();
    }

    private void NotifySelectionCommands()
    {
        UpdateSelectedNodeExpansionState();
        OnPropertyChanged(nameof(CanConfigureContainerVirtualGrouping));

        EditCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ExpandSelectedCommand.NotifyCanExecuteChanged();
        CollapseSelectedCommand.NotifyCanExecuteChanged();
        ExpandAllCommand.NotifyCanExecuteChanged();
        CollapseAllCommand.NotifyCanExecuteChanged();
        SetSelectedContainerGroupingInheritCommand.NotifyCanExecuteChanged();
        SetSelectedContainerGroupingEnabledCommand.NotifyCanExecuteChanged();
        SetSelectedContainerGroupingDisabledCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortInheritCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortNameCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortExpiryCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortMaintenanceCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortDirectionInheritCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortDirectionAscendingCommand.NotifyCanExecuteChanged();
        SetSelectedContainerItemSortDirectionDescendingCommand.NotifyCanExecuteChanged();
        MoveSelectedVirtualGroupCommand.NotifyCanExecuteChanged();
    }

    private void NotifyDatabaseCommands()
    {
        AddContainerCommand.NotifyCanExecuteChanged();
        AddItemCommand.NotifyCanExecuteChanged();
        ChangeDatabaseProfileCommand.NotifyCanExecuteChanged();
        ManageTypesCommand.NotifyCanExecuteChanged();
        ManageUsersCommand.NotifyCanExecuteChanged();
        BackupDatabaseCommand.NotifyCanExecuteChanged();
        ExportJsonLinesCommand.NotifyCanExecuteChanged();
        ImportJsonLinesCommand.NotifyCanExecuteChanged();
        ImportDatabaseCommand.NotifyCanExecuteChanged();
        RefreshTreeCommand.NotifyCanExecuteChanged();
        ToggleGlobalVirtualGroupingCommand.NotifyCanExecuteChanged();
        ToggleGlobalItemSortDirectionCommand.NotifyCanExecuteChanged();
        SetGlobalItemSortFieldNameCommand.NotifyCanExecuteChanged();
        SetGlobalItemSortFieldExpiryCommand.NotifyCanExecuteChanged();
        SetGlobalItemSortFieldMaintenanceCommand.NotifyCanExecuteChanged();
        SetGlobalItemSortDirectionAscendingCommand.NotifyCanExecuteChanged();
        SetGlobalItemSortDirectionDescendingCommand.NotifyCanExecuteChanged();
        SearchCommand.NotifyCanExecuteChanged();
        OpenItemsReportCommand.NotifyCanExecuteChanged();
        OpenMaintenanceReportCommand.NotifyCanExecuteChanged();
        OpenExpiryReportCommand.NotifyCanExecuteChanged();
        OpenResupplyReportCommand.NotifyCanExecuteChanged();
        OpenConsumptionReportCommand.NotifyCanExecuteChanged();
        OpenMovementLogCommand.NotifyCanExecuteChanged();
        NotifySelectionCommands();
    }

    private void OnNodeError(Exception exception)
    {
        ErrorMessage = "Part of the inventory tree could not be loaded. Refresh and try again.";
        StatusMessage = "Could not load part of the tree.";
    }

    private InventoryNodeViewModel? FindLoadedNode(Guid nodeId)
    {
        Stack<InventoryNodeViewModel> stack = new();

        foreach (InventoryNodeViewModel root in Roots)
        {
            stack.Push(root);
        }

        while (stack.Count > 0)
        {
            InventoryNodeViewModel node = stack.Pop();

            if (node.IsPlaceholder)
            {
                continue;
            }

            if (!node.IsVirtualGroup && node.Id == nodeId)
            {
                return node;
            }

            foreach (InventoryNodeViewModel child in node.Children)
            {
                stack.Push(child);
            }
        }

        return null;
    }

    private Guid DefaultParentId()
    {
        if (_selectedDetails is { Kind: NodeKind.Container } details &&
            details.Id != ReservedContainers.RootId)
        {
            return details.Id;
        }

        if (SelectedNode is { IsVirtualGroup: true, ParentContainerId: Guid groupContainerId } &&
            groupContainerId != ReservedContainers.RootId)
        {
            return groupContainerId;
        }

        return ReservedContainers.UnallocatedId;
    }

    /// <summary>
    /// The container whose subtree a report covers: the selected container, the
    /// selected item's container, or null for the whole database.
    /// </summary>
    private Guid? ReportScopeContainerId()
    {
        if (_selectedDetails is { } details)
        {
            Guid? scope = details.Kind == NodeKind.Container
                ? details.Id
                : details.ParentContainerId;

            if (scope is not null)
            {
                return scope;
            }
        }

        if (SelectedNode is { } node)
        {
            if (!node.IsPlaceholder)
            {
                Guid? scope = node.IsContainer ? node.Id : node.ParentContainerId;

                if (scope is not null)
                {
                    return scope;
                }
            }

            // A placeholder, or a node whose parent id is missing, is still
            // shown beneath a visible parent. Prefer that parent before
            // widening the report to the whole database, which would silently
            // ignore what the user has selected.
            if (node.ParentNode is { IsPlaceholder: false } parent)
            {
                return parent.Id;
            }
        }

        return null;
    }

    private static string FormatTimestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string? FormatDate(DateOnly? value) =>
        value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatQuantity(double value) =>
        value.ToString("0.#########", CultureInfo.CurrentCulture);

    private static string Plural(int count, string singular, string plural) =>
        count == 1 ? $"1 {singular}" : $"{count} {plural}";
}
