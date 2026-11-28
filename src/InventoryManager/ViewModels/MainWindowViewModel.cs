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

    private NodeDetails? _selectedDetails;
    private InventoryNodeViewModel? _observedSelectedNode;
    private InventoryNodeViewModel? _unfilteredRoot;
    private CancellationTokenSource? _treeCancellation;
    private CancellationTokenSource? _selectionCancellation;
    private bool _initialized;
    private bool _suppressThemePersistence;
    private bool _suppressZoomPersistence;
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
        IInventoryProfileCatalog? profileCatalog = null)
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

        _changes.Changed += OnDatabaseChanged;
    }

    public ObservableCollection<InventoryNodeViewModel> Roots { get; } = [];

    public ObservableCollection<RecentDatabaseViewModel> RecentDatabases { get; } = [];

    public bool HasRecentDatabases => RecentDatabases.Count > 0;

    public ObservableCollection<FieldValueDisplayViewModel> SelectedFieldValues { get; } = [];

    public ObservableCollection<ChecklistItemDisplayViewModel> SelectedListItems { get; } = [];

    public ObservableCollection<AttachmentDisplayViewModel> SelectedAttachments { get; } = [];

    public IReadOnlyList<ThemeChoice> ThemeChoices => ThemeCatalog.All;

    [ObservableProperty]
    private ThemeChoice? _selectedTheme = ThemeCatalog.System;

    /// <summary>
    /// Scale applied to the tree pane (1.0 = 100%). Kept independent of the
    /// detail pane and clamped to the documented 50%–200% range in 10% steps.
    /// </summary>
    [ObservableProperty]
    private double _treeZoom = 1.0;

    /// <summary>
    /// Scale applied to the details pane (1.0 = 100%). Independent of the tree.
    /// </summary>
    [ObservableProperty]
    private double _detailZoom = 1.0;

    public string WindowTitle => CurrentDatabasePath is null
        ? _applicationInfo.Name
        : $"{_applicationInfo.Name} — {Path.GetFileName(CurrentDatabasePath)}";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty]
    private InventoryNodeViewModel? _rootNode;

    [ObservableProperty]
    private InventoryNodeViewModel? _selectedNode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string? _currentDatabasePath;

    [ObservableProperty]
    private bool _hasDatabase;

    [ObservableProperty]
    private string? _defaultProfileKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrentProfile))]
    private string? _currentProfileName;

    public bool HasCurrentProfile => !string.IsNullOrWhiteSpace(CurrentProfileName);

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalChangeNotice))]
    private string? _externalChangeNotice;

    public bool HasExternalChangeNotice => !string.IsNullOrWhiteSpace(ExternalChangeNotice);

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private bool _isItemSelected;

    /// <summary>
    /// True only for an ordinary item. Note, List, and Attachment leaves have no
    /// meaningful quantity or dates, so the details pane hides that section.
    /// </summary>
    [ObservableProperty]
    private bool _showSelectedInventoryFields;

    [ObservableProperty]
    private bool _isContainerSelected;

    /// <summary>
    /// True when the selected container is collapsed and has children, so the
    /// context menu offers a single-node Expand in addition to Expand all.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExpandSelectedCommand))]
    private bool _canExpandSelectedNode;

    /// <summary>
    /// True when the selected container is expanded and has children, so the
    /// context menu offers a single-node Collapse in addition to Collapse all.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CollapseSelectedCommand))]
    private bool _canCollapseSelectedNode;

    [ObservableProperty]
    private bool _isSelectedSystemNode;

    [ObservableProperty]
    private string? _selectedName;

    [ObservableProperty]
    private string? _selectedTypeName;

    [ObservableProperty]
    private string? _selectedPathText;

    /// <summary>The selected node's full id, shown read-only in the details pane.</summary>
    [ObservableProperty]
    private string? _selectedIdText;

    [ObservableProperty]
    private string? _selectedCreatedText;

    [ObservableProperty]
    private string? _selectedUpdatedText;

    [ObservableProperty]
    private string? _selectedChildCountText;

    [ObservableProperty]
    private string? _selectedQuantityText;

    /// <summary>The desired minimum quantity for an ordinary item, read-only.</summary>
    [ObservableProperty]
    private string? _selectedMinimumQuantityText;

    /// <summary>
    /// True when the selected node is an ordinary item with a quantity left to
    /// consume. Note, List, and Attachment items carry no quantity to consume, so
    /// they never offer the action.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConsumeCommand))]
    private bool _canConsumeSelected;

    [ObservableProperty]
    private string? _selectedExpiryText;

    [ObservableProperty]
    private string? _selectedMaintenanceText;

    [ObservableProperty]
    private bool _hasFieldValues;

    [ObservableProperty]
    private string? _selectedNotes;

    [ObservableProperty]
    private bool _hasSelectedNotes;

    [ObservableProperty]
    private bool _hasSelectedListItems;

    [ObservableProperty]
    private bool _hasSelectedAttachments;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isFiltered;

    [ObservableProperty]
    private string? _filterStatusText;

    [ObservableProperty]
    private bool _hasSearchNoResults;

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
                    await _workspace.OpenAsync(lastPath, cancellationToken);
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

                        await _workspace.OpenAsync(pickedPath, cancellationToken);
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
            await _workspace.OpenAsync(defaultPath, cancellationToken);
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
    private IReadOnlyList<string> RecentDatabasePaths() =>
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
                await _workspace.OpenAsync(path);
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
            await _workspace.SaveThemeAsync(preference);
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

        if (normalized != value)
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

        if (normalized != value)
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
            previous?.Cancel();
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
            SelectedNode is not { IsContainer: true, IsPlaceholder: false, ChildCount: > 0 } node)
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
            IReadOnlyList<ContainerTypeDetails> types = await _typeService.GetContainerTypesAsync();

            if (types.Count == 0)
            {
                StatusMessage = "Ready";
                await _confirmations.ShowMessageAsync(
                    "No container types",
                    "Create a container type in Manage types first.");
                return;
            }

            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync();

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
                DefaultProfileKey);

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
            IReadOnlyList<ItemTypeDetails> types = await _typeService.GetItemTypesAsync();

            if (types.Count == 0)
            {
                StatusMessage = "Ready";
                await _confirmations.ShowMessageAsync(
                    "No item types",
                    "Create an item type in Manage types first.");
                return;
            }

            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync();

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
            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync();
            EditorSaveResult? result;

            if (details.Kind == NodeKind.Item)
            {
                IReadOnlyList<ItemTypeDetails> itemTypes = await _typeService.GetItemTypesAsync();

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
                    DefaultProfileKey);

                if (!await _dialogs.ShowItemEditorAsync(editor))
                {
                    StatusMessage = "Ready";
                    return;
                }

                result = editor.Result;
            }
            else
            {
                IReadOnlyList<ContainerTypeDetails> containerTypes = await _typeService.GetContainerTypesAsync();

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
                    DefaultProfileKey);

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
                ? _inventory.DuplicateContainerAsync(details.Id)
                : _inventory.DuplicateItemAsync(details.Id));

            ExternalChangeNotice = null;
            ClearFilterBeforeMutation();
            Guid parentId = details.ParentContainerId ?? ReservedContainers.UnallocatedId;

            await RefreshNodeAsync(parentId);
            await RevealAsync(newId);
            await RefreshSelectionAsync();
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
                () => _inventory.ConsumeItemAsync(details.Id, consumed));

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
                await RefreshNodeAsync(parentId);

                if (result.ItemDeleted)
                {
                    await RevealAsync(parentId);
                }
                else
                {
                    await RevealAsync(details.Id);
                }

                await RefreshSelectionAsync();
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
                await RunLocalWriteAsync(() => _inventory.DeleteItemAsync(details.Id));
                ExternalChangeNotice = null;
                await RefreshNodeAsync(parentId);
                await RevealAsync(parentId);
                await RefreshSelectionAsync();
                StatusMessage = "Item removed.";
            });

            return;
        }

        await RunAsync("Removing the container", async () =>
        {
            SubtreeSummary summary = await _tree.GetSubtreeSummaryAsync(details.Id);
            DeleteContainerViewModel dialog = new(details.Name, summary);
            ContainerDeleteMode? mode = await _dialogs.ShowDeleteContainerAsync(dialog);

            if (mode is null)
            {
                StatusMessage = "Ready";
                return;
            }

            ClearFilterBeforeMutation();
            await RunLocalWriteAsync(() => _inventory.DeleteContainerAsync(details.Id, mode.Value));
            ExternalChangeNotice = null;
            await RefreshNodeAsync(parentId);

            if (mode.Value == ContainerDeleteMode.ReparentChildren)
            {
                // Survivors moved to Unallocated, which may already be cached.
                await RefreshNodeAsync(ReservedContainers.UnallocatedId);
            }

            await RevealAsync(parentId);
            await RefreshSelectionAsync();
            StatusMessage = "Container removed.";
        });
    }

    /// <summary>
    /// Validates a drag/drop move without touching the database. The target's
    /// loaded parent links make the self/descendant walk O(depth).
    /// </summary>
    public bool CanMoveNode(InventoryNodeViewModel? source, InventoryNodeViewModel? target)
    {
        if (source is null || target is null ||
            source.IsPlaceholder || target.IsPlaceholder ||
            !source.CanDrag || !target.CanAcceptDrop ||
            source.Id == target.Id ||
            source.ParentContainerId == target.Id)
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

        await RunAsync("Moving the node", async () =>
        {
            Guid? oldParentId = source.ParentContainerId;
            IReadOnlyList<Guid> expandedDescendants = CaptureExpandedDescendants(source);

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

    private static IReadOnlyList<Guid> CaptureExpandedDescendants(InventoryNodeViewModel source)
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
        IReadOnlyList<Guid> expandedDescendants,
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
        if (SelectedNode is not { IsContainer: true, IsPlaceholder: false, ChildCount: > 0 } node)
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
        if (SelectedNode is not { IsContainer: true, IsPlaceholder: false, ChildCount: > 0 } node)
        {
            return;
        }

        // Collapse only this container. Unlike Collapse all, descendants are
        // left exactly as the user had them.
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
            await editor.InitializeAsync();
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
            await RefreshSelectionAsync();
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
                await _workspace.OpenAsync(path);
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
                    await _workspace.CreateAsync(path, chosenProfileKey);
                }
                else
                {
                    await _workspace.CreateAsync(path);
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

            string currentKey = await _profileService.GetDefaultProfileKeyAsync();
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

            await RunLocalWriteAsync(() => _profileService.SetDefaultProfileAsync(chosenProfileKey));
            ExternalChangeNotice = null;
            await RefreshCurrentProfileAsync(CancellationToken.None);
            StatusMessage = HasCurrentProfile
                ? $"Database profile set to {CurrentProfileName}."
                : "Database profile updated.";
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
                includeAttachments: includeAttachments.Value);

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

            ImportResult result = await RunLocalWriteAsync(() => _importService.ImportJsonLinesAsync(path));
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

            ImportResult result = await RunLocalWriteAsync(() => _importService.ImportDatabaseAsync(path));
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

    private bool CanEditSelectedNode() =>
        HasDatabase &&
        _selectedDetails is not null &&
        !ReservedContainers.IsImmutable(_selectedDetails.Id);

    private bool CanModifySelectedNode() =>
        HasDatabase &&
        _selectedDetails is not null &&
        ReservedContainers.IsOrdinary(_selectedDetails.Id);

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
            HasSearchNoResults = true;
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
                _treeCancellation?.Token ?? CancellationToken.None,
                _profileCatalog)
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
        HasSearchNoResults = false;
        FilterStatusText = result.MatchIds.Count == 1
            ? $"Showing 1 match for \"{query}\" (ancestors included)."
            : $"Showing {result.MatchIds.Count} matches for \"{query}\" (ancestors included).";
        NotifySelectionCommands();
    }

    private void RestoreUnfilteredTree()
    {
        if (!IsFiltered)
        {
            HasSearchNoResults = false;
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
        HasSearchNoResults = false;
        FilterStatusText = null;
        NotifySelectionCommands();

        if (selectedId is Guid id && FindLoadedNode(id) is InventoryNodeViewModel restored)
        {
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
        HasSearchNoResults = false;
        FilterStatusText = null;
    }

    private async Task LoadTreeAsync(CancellationToken cancellationToken)
    {
        _treeCancellation?.Cancel();
        _treeCancellation?.Dispose();
        _treeCancellation = new CancellationTokenSource();
        CancellationToken treeToken = _treeCancellation.Token;

        Roots.Clear();
        RootNode = null;

        NodeDetails rootDetails = await _tree.GetNodeAsync(ReservedContainers.RootId, cancellationToken)
            ?? throw new InvalidOperationException("The database has no Root container.");

        InventoryNodeViewModel root = new(
            _tree,
            rootDetails,
            OnNodeError,
            treeToken,
            _profileCatalog);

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
            await _workspace.OpenAsync(previousPath);
            CurrentDatabasePath = previousPath;
            HasDatabase = true;
            ExternalChangeNotice = null;
            StartObservingDatabaseBestEffort();
            await LoadTreeAsync(CancellationToken.None);
            await RefreshCurrentProfileAsync(CancellationToken.None);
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

    private async Task HandleSavedAsync(EditorSaveResult result, Guid? oldParentId)
    {
        // The write already succeeded; any earlier "changed on disk" notice is
        // stale now.
        ExternalChangeNotice = null;
        ClearFilterBeforeMutation();

        if (oldParentId is Guid oldParent && oldParent != result.ParentContainerId)
        {
            await RefreshNodeAsync(oldParent);
        }

        await RefreshNodeAsync(result.ParentContainerId);
        await RevealAsync(result.NodeId);
        await RefreshSelectionAsync();
    }

    private async Task RefreshAfterImportAsync()
    {
        ClearFilterBeforeMutation();
        InventoryNodeViewModel? unallocated = FindLoadedNode(ReservedContainers.UnallocatedId);

        if (unallocated is not null)
        {
            await unallocated.EnsureChildrenLoadedAsync();
            unallocated.IsExpanded = true;
            await unallocated.RefreshAsync();
        }

        await RefreshSelectionAsync();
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

        InventoryNodeViewModel? target = current.Children.FirstOrDefault(child => child.Id == nodeId);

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
        Guid? selectedId = SelectedNode?.Id;

        if (wasFiltered)
        {
            // Restoring the real tree keeps SearchText, but it clears the captured
            // unfiltered root; it is captured again once the branches are current.
            RestoreUnfilteredTree();
        }

        IReadOnlyList<Guid> expandedIds = CaptureExpandedContainers();

        await RefreshLoadedBranchesAsync(cancellationToken);
        await RestoreExpandedContainersAsync(expandedIds, cancellationToken);
        await RestoreSelectionAsync(selectedId, cancellationToken);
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
        await RestoreSelectionAsync(selectedId, cancellationToken);
        return true;
    }

    private async Task RefreshLoadedTreeAsync(CancellationToken cancellationToken)
    {
        if (IsFiltered)
        {
            // The manual refresh deliberately drops a search filter.
            ClearFilterBeforeMutation();
        }

        Guid? selectedId = SelectedNode?.Id;
        IReadOnlyList<Guid> expandedIds = CaptureExpandedContainers();

        await RefreshLoadedBranchesAsync(cancellationToken);
        await RestoreExpandedContainersAsync(expandedIds, cancellationToken);
        await RestoreSelectionAsync(selectedId, cancellationToken);
        await RefreshCurrentProfileAsync(cancellationToken);
    }

    private async Task RestoreSelectionAsync(Guid? selectedId, CancellationToken cancellationToken)
    {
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
            SelectedNode = current;
        }
        else
        {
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

            if (node.IsPlaceholder || !visited.Add(node.Id) || !IsAttached(node))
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

    private IReadOnlyList<Guid> CaptureExpandedContainers()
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

    /// <summary>
    /// Re-expands branches that survived a refresh. Existing view models keep
    /// their state on their own; this reconstitutes branches that were moved by
    /// another process and therefore had to be recreated under a new parent.
    /// </summary>
    private async Task RestoreExpandedContainersAsync(
        IReadOnlyList<Guid> expandedIds,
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

        ServerStatus status = await _webServer.StopAsync();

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
            await _webServer.StartIfEnabledAsync();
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
            await node.RefreshSummaryAsync();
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
        IsItemSelected = details.Kind == NodeKind.Item;
        ShowSelectedInventoryFields =
            details.Kind == NodeKind.Item &&
            !(details.ItemKind is ItemKind kind && ItemKindRules.IsContent(kind));
        IsContainerSelected = details.Kind == NodeKind.Container;
        IsSelectedSystemNode = details.IsSystem;
        SelectedName = details.Name;
        SelectedTypeName = details.TypeName;
        SelectedIdText = details.Id.ToString("D");
        SelectedCreatedText = FormatTimestamp(details.CreatedAt);
        SelectedUpdatedText = FormatTimestamp(details.UpdatedAt);
        SelectedChildCountText = details.Kind == NodeKind.Container
            ? Plural(details.ChildCount, "direct child", "direct children")
            : null;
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

    private void ClearDetails()
    {
        _selectedDetails = null;
        HasSelection = false;
        IsItemSelected = false;
        ShowSelectedInventoryFields = false;
        IsContainerSelected = false;
        IsSelectedSystemNode = false;
        SelectedName = null;
        SelectedTypeName = null;
        SelectedPathText = null;
        SelectedIdText = null;
        SelectedCreatedText = null;
        SelectedUpdatedText = null;
        SelectedChildCountText = null;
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
        NotifySelectionCommands();
    }

    private void NotifySelectionCommands()
    {
        UpdateSelectedNodeExpansionState();

        EditCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ExpandSelectedCommand.NotifyCanExecuteChanged();
        CollapseSelectedCommand.NotifyCanExecuteChanged();
        ExpandAllCommand.NotifyCanExecuteChanged();
        CollapseAllCommand.NotifyCanExecuteChanged();
    }

    private void NotifyDatabaseCommands()
    {
        AddContainerCommand.NotifyCanExecuteChanged();
        AddItemCommand.NotifyCanExecuteChanged();
        ChangeDatabaseProfileCommand.NotifyCanExecuteChanged();
        ManageTypesCommand.NotifyCanExecuteChanged();
        ManageUsersCommand.NotifyCanExecuteChanged();
        ExportJsonLinesCommand.NotifyCanExecuteChanged();
        ImportJsonLinesCommand.NotifyCanExecuteChanged();
        ImportDatabaseCommand.NotifyCanExecuteChanged();
        RefreshTreeCommand.NotifyCanExecuteChanged();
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

            if (node.Id == nodeId)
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

    private Guid DefaultParentId() =>
        _selectedDetails is { Kind: NodeKind.Container } details && details.Id != ReservedContainers.RootId
            ? details.Id
            : ReservedContainers.UnallocatedId;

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
