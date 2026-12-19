using System.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Server;
using InventoryManager.Services;
using InventoryManager.ViewModels;

namespace InventoryManager.Tests.Support;

/// <summary>
/// A main-window view model wired to a real temporary database plus fake
/// dialogs, file pickers, and confirmations. No Avalonia control or view is
/// created.
/// </summary>
public sealed class TestApp : IAsyncDisposable
{
    private const string AppVersion = "9.8.7-test";

    private TestApp(
        TestDatabase database,
        TestWorkspace workspace,
        ITreeQueryService tree,
        IThemeService themeService,
        IApplicationDataMigrator migrator,
        FakeDatabaseChangeMonitor changes,
        IAppUserService? appUsers,
        InventoryWebServer? webServer,
        IDatabaseProfileService? profileService,
        IVirtualGroupingService? virtualGrouping,
        IItemSortService? itemSort,
        IDatabaseBackupService? backupService,
        IInventoryProfileCatalog? profileCatalog)
    {
        AppUsers = appUsers;
        WebServer = webServer;
        ProfileService = profileService;
        VirtualGrouping = virtualGrouping ?? database.VirtualGrouping;
        ItemSort = itemSort ?? database.ItemSort;
        Database = database;
        Workspace = workspace;
        Dialogs = new FakeDialogService();
        Confirmations = new FakeConfirmationService();
        Files = new FakeFilePickerService();
        ReportExporter = new FakeReportPdfExporter();
        FakeBackupService = new FakeDatabaseBackupService();
        BackupService = backupService ?? FakeBackupService;
        ExportService = new FakeExportService();
        ImportService = new FakeImportService();
        ThemeService = themeService;
        Migrator = migrator;
        Changes = changes;

        ViewModel = new MainWindowViewModel(
            workspace,
            tree,
            database.Inventory,
            database.Attachments,
            database.Types,
            database.ReportService,
            ReportExporter,
            database.MovementLog,
            ExportService,
            ImportService,
            Dialogs,
            Files,
            Confirmations,
            database.Clock,
            themeService,
            migrator,
            changes,
            new ApplicationInfo("Inventory Manager", AppVersion, "Protoworks"),
            appUsers,
            webServer,
            profileService,
            profileCatalog: profileCatalog,
            virtualGrouping: VirtualGrouping,
            itemSort: ItemSort,
            backupService: BackupService);
    }

    public IAppUserService? AppUsers { get; }

    public InventoryWebServer? WebServer { get; }

    public IDatabaseProfileService? ProfileService { get; }

    public IVirtualGroupingService VirtualGrouping { get; }

    public IItemSortService ItemSort { get; }

    public TestDatabase Database { get; }

    public TestWorkspace Workspace { get; }

    public FakeDialogService Dialogs { get; }

    public FakeConfirmationService Confirmations { get; }

    public FakeFilePickerService Files { get; }

    public FakeReportPdfExporter ReportExporter { get; }

    public FakeDatabaseBackupService FakeBackupService { get; }

    public IDatabaseBackupService BackupService { get; }

    public FakeExportService ExportService { get; }

    public FakeImportService ImportService { get; }

    public IThemeService ThemeService { get; }

    public IApplicationDataMigrator Migrator { get; }

    public FakeDatabaseChangeMonitor Changes { get; }

    public MainWindowViewModel ViewModel { get; }

    /// <summary>
    /// Creates the view model over an existing database. By default the
    /// workspace's default path is that database, so <c>InitializeAsync</c>
    /// opens it instead of creating anything in the user profile.
    /// </summary>
    public static TestApp Create(
        TestDatabase database,
        string? defaultDatabasePath = null,
        ITreeQueryService? tree = null,
        IThemeService? themeService = null,
        IApplicationDataMigrator? migrator = null,
        FakeDatabaseChangeMonitor? changes = null,
        IAppUserService? appUsers = null,
        InventoryWebServer? webServer = null,
        IDatabaseProfileService? profileService = null,
        IVirtualGroupingService? virtualGrouping = null,
        IItemSortService? itemSort = null,
        IDatabaseBackupService? backupService = null,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        TestWorkspace workspace = new(
            database.Workspace,
            defaultDatabasePath ?? database.DatabasePath);

        return new TestApp(
            database,
            workspace,
            tree ?? database.Tree,
            themeService ?? new FakeThemeService(),
            migrator ?? new FakeApplicationDataMigrator(),
            changes ?? new FakeDatabaseChangeMonitor(),
            appUsers,
            webServer,
            profileService ?? database.Profiles,
            virtualGrouping ?? database.VirtualGrouping,
            itemSort ?? database.ItemSort,
            backupService,
            profileCatalog);
    }

    public static async Task<TestApp> CreateAsync(
        TestTimeProvider? clock = null,
        string? defaultDatabasePath = null,
        ITreeQueryService? tree = null,
        IThemeService? themeService = null,
        IApplicationDataMigrator? migrator = null,
        FakeDatabaseChangeMonitor? changes = null,
        IAppUserService? appUsers = null,
        InventoryWebServer? webServer = null,
        IDatabaseProfileService? profileService = null,
        IVirtualGroupingService? virtualGrouping = null,
        IItemSortService? itemSort = null,
        IDatabaseBackupService? backupService = null,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        TestDatabase database = await TestDatabase.CreateAsync(clock);
        return Create(
            database,
            defaultDatabasePath,
            tree,
            themeService,
            migrator,
            changes,
            appUsers,
            webServer,
            profileService,
            virtualGrouping,
            itemSort,
            backupService,
            profileCatalog);
    }

    public async Task InitializeAsync() => await ViewModel.InitializeAsync();

    /// <summary>Opens the test database through the normal open command.</summary>
    public async Task OpenCurrentDatabaseAsync()
    {
        Files.OpenDatabasePath = Database.DatabasePath;
        await ViewModel.OpenDatabaseCommand.ExecuteAsync(null);
    }

    public InventoryNodeViewModel? FindNode(Guid nodeId)
    {
        Stack<InventoryNodeViewModel> stack = new();

        if (ViewModel.RootNode is not null)
        {
            stack.Push(ViewModel.RootNode);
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

    /// <summary>
    /// Waits for an asynchronous selection load (the setter starts it without
    /// awaiting) by observing a property change rather than sleeping.
    /// </summary>
    public static Task WaitForPropertyAsync(
        INotifyPropertyChanged source,
        string propertyName,
        Func<bool> condition)
    {
        if (condition())
        {
            return Task.CompletedTask;
        }

        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        void Handler(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == propertyName && condition())
            {
                source.PropertyChanged -= Handler;
                completion.TrySetResult();
            }
        }

        source.PropertyChanged += Handler;

        if (condition())
        {
            source.PropertyChanged -= Handler;
            completion.TrySetResult();
        }

        return completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    public Task WaitForSelectionAsync(string expectedName) =>
        WaitForPropertyAsync(
            ViewModel,
            nameof(ViewModel.SelectedName),
            () => ViewModel.HasSelection && ViewModel.SelectedName == expectedName);

    public static async Task ExpandAsync(InventoryNodeViewModel node)
    {
        node.IsExpanded = true;
        await WaitForPropertyAsync(
            node,
            nameof(node.HasLoadedChildren),
            () => node.HasLoadedChildren);
    }

    public async Task SelectAsync(Guid nodeId, string expectedName)
    {
        InventoryNodeViewModel node = FindNode(nodeId)
            ?? throw new InvalidOperationException($"The node '{nodeId}' is not loaded.");
        ViewModel.SelectedNode = node;
        await WaitForSelectionAsync(expectedName);
    }

    public Task WaitForPathAsync(string expectedSuffix) =>
        WaitForPropertyAsync(
            ViewModel,
            nameof(ViewModel.SelectedPathText),
            () => ViewModel.SelectedPathText?.EndsWith(expectedSuffix, StringComparison.Ordinal) == true);

    public async ValueTask DisposeAsync()
    {
        // Stop observing before the database and window go away.
        ViewModel.Dispose();
        await Database.DisposeAsync();
    }
}
