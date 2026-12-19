using System.Globalization;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Settings;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The application shell: database lifecycle, the lazy tree, selection and
/// details, command availability, reveal-after-change, error state, and the
/// transfer commands. Dialogs, pickers, and confirmations are fakes; the
/// inventory services and SQLite database are real.
/// </summary>
public sealed class MainWindowViewModelTests : ViewModelTest
{
    [Fact]
    public async Task InitializeAsync_OpensTheDefaultDatabase_AndLoadsRootWithTwoChildren()
    {
        await App.InitializeAsync();

        MainWindowViewModel viewModel = App.ViewModel;
        Assert.True(viewModel.HasDatabase);
        Assert.Equal(Db.DatabasePath, viewModel.CurrentDatabasePath);
        Assert.EndsWith(Path.GetFileName(Db.DatabasePath), viewModel.WindowTitle);

        InventoryNodeViewModel root = Assert.IsType<InventoryNodeViewModel>(viewModel.RootNode);
        Assert.Equal(ReservedContainers.RootId, root.Id);
        Assert.True(root.IsExpanded);
        Assert.True(root.HasLoadedChildren);

        Assert.Equal(2, root.Children.Count);
        Assert.Contains(root.Children, child => child.Id == ReservedContainers.MainId);
        Assert.Contains(root.Children, child => child.Id == ReservedContainers.UnallocatedId);
        Assert.All(root.Children, child => Assert.False(child.HasLoadedChildren));

        Assert.Equal("Ready", viewModel.StatusMessage);
        Assert.False(viewModel.HasError);
    }

    [Fact]
    public async Task InitializeAsync_CallsTheLegacyMigratorBeforeLoading()
    {
        FakeApplicationDataMigrator migrator = new();
        await using TestApp app = await TestApp.CreateAsync(Clock, migrator: migrator);

        await app.InitializeAsync();

        Assert.True(migrator.Called);
        Assert.True(app.ViewModel.HasDatabase);
        Assert.False(app.ViewModel.HasError);
    }

    [Fact]
    public async Task LegacyMigrationFailure_ShowsANonFatalErrorAndContinues()
    {
        FakeApplicationDataMigrator migrator = new()
        {
            Failure = new ApplicationDataMigrationException(),
        };
        await using TestApp app = await TestApp.CreateAsync(Clock, migrator: migrator);

        await app.InitializeAsync();

        Assert.True(migrator.Called);
        Assert.True(app.ViewModel.HasDatabase);
        Assert.True(app.ViewModel.HasError);
        Assert.Contains("could not be migrated", app.ViewModel.ErrorMessage);
        Assert.Contains(
            "migration",
            app.ViewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InitializeAsync_AppliesTheSavedThemeWithoutSavingIt()
    {
        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(
            Db.DatabasePath,
            [Db.DatabasePath],
            ThemePreference.Dark));

        await App.InitializeAsync();

        FakeThemeService themeService = Assert.IsType<FakeThemeService>(App.ThemeService);
        Assert.Equal(ThemePreference.Dark, App.ViewModel.SelectedTheme!.Preference);
        Assert.Equal(ThemePreference.Dark, themeService.LastApplied);
        Assert.Empty(App.Workspace.SavedThemes);
    }

    [Fact]
    public async Task ChangingTheme_AppliesImmediatelyAndPersistsIt()
    {
        await App.InitializeAsync();
        FakeThemeService themeService = Assert.IsType<FakeThemeService>(App.ThemeService);

        App.ViewModel.SelectedTheme = ThemeCatalog.For(ThemePreference.Light);

        Assert.Equal(ThemePreference.Light, themeService.LastApplied);

        await App.Workspace.ThemeSaved.Task.WaitAsync(TimeSpan.FromSeconds(10));

        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        Assert.Equal(ThemePreference.Light, (await store.LoadAsync()).Theme);
        Assert.Equal([ThemePreference.Light], App.Workspace.SavedThemes);
    }

    [Fact]
    public async Task ThemeSaveFailure_KeepsTheAppliedThemeAndShowsAnError()
    {
        await App.InitializeAsync();
        App.Workspace.SaveThemeFailure = new IOException("Settings are read-only.");

        App.ViewModel.SelectedTheme = ThemeCatalog.For(ThemePreference.Dark);

        await TestApp.WaitForPropertyAsync(
            App.ViewModel,
            nameof(App.ViewModel.ErrorMessage),
            () => App.ViewModel.HasError);

        Assert.Equal(ThemePreference.Dark, App.ViewModel.SelectedTheme!.Preference);
        Assert.Contains("theme preference could not be saved", App.ViewModel.ErrorMessage);
        Assert.Equal("Theme applied, but not saved.", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ThemeSurvivesOpeningAndSwitchingDatabases()
    {
        await App.InitializeAsync();
        App.ViewModel.SelectedTheme = ThemeCatalog.For(ThemePreference.Light);
        await App.Workspace.ThemeSaved.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await using TestDatabase second = await TestDatabase.CreateAsync(Clock);
        App.Files.OpenDatabasePath = second.DatabasePath;
        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(ThemePreference.Light, App.ViewModel.SelectedTheme!.Preference);
        FakeThemeService themeService = Assert.IsType<FakeThemeService>(App.ThemeService);
        Assert.Equal(ThemePreference.Light, themeService.LastApplied);
    }

    [Fact]
    public async Task Zoom_BeforeAndAfterInitialization_DefaultsTo100Percent()
    {
        Assert.Equal(1.0, App.ViewModel.TreeZoom);
        Assert.Equal(1.0, App.ViewModel.DetailZoom);

        await App.InitializeAsync();

        Assert.Equal(1.0, App.ViewModel.TreeZoom);
        Assert.Equal(1.0, App.ViewModel.DetailZoom);
        Assert.Empty(App.Workspace.SavedZooms);
    }

    [Fact]
    public async Task TreeZoomInCommand_StepsByTenPercent_AndClampsAt200Percent()
    {
        await App.InitializeAsync();

        for (int step = 1; step <= 10; step++)
        {
            App.ViewModel.TreeZoomInCommand.Execute(null);
            Assert.Equal(1.0 + (step / 10.0), App.ViewModel.TreeZoom, precision: 10);
        }

        App.ViewModel.TreeZoomInCommand.Execute(null);

        Assert.Equal(2.0, App.ViewModel.TreeZoom);
    }

    [Fact]
    public async Task TreeZoomOutCommand_StepsByTenPercent_AndClampsAt50Percent()
    {
        await App.InitializeAsync();

        for (int step = 1; step <= 5; step++)
        {
            App.ViewModel.TreeZoomOutCommand.Execute(null);
            Assert.Equal(1.0 - (step / 10.0), App.ViewModel.TreeZoom, precision: 10);
        }

        App.ViewModel.TreeZoomOutCommand.Execute(null);

        Assert.Equal(0.5, App.ViewModel.TreeZoom);
    }

    [Fact]
    public async Task DetailZoomCommands_StepClampAndReset()
    {
        await App.InitializeAsync();

        App.ViewModel.DetailZoomOutCommand.Execute(null);
        Assert.Equal(0.9, App.ViewModel.DetailZoom);

        for (int step = 0; step < 10; step++)
        {
            App.ViewModel.DetailZoomOutCommand.Execute(null);
        }

        Assert.Equal(0.5, App.ViewModel.DetailZoom);

        App.ViewModel.DetailZoomResetCommand.Execute(null);
        Assert.Equal(1.0, App.ViewModel.DetailZoom);

        for (int step = 0; step < 20; step++)
        {
            App.ViewModel.DetailZoomInCommand.Execute(null);
        }

        Assert.Equal(2.0, App.ViewModel.DetailZoom);
    }

    [Fact]
    public async Task ZoomCommands_KeepTheTwoPanesIndependent()
    {
        await App.InitializeAsync();

        App.ViewModel.TreeZoomInCommand.Execute(null);
        App.ViewModel.TreeZoomInCommand.Execute(null);
        App.ViewModel.TreeZoomInCommand.Execute(null);
        App.ViewModel.DetailZoomOutCommand.Execute(null);
        App.ViewModel.DetailZoomOutCommand.Execute(null);

        Assert.Equal(1.3, App.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(0.8, App.ViewModel.DetailZoom, precision: 10);

        App.ViewModel.TreeZoomResetCommand.Execute(null);

        Assert.Equal(1.0, App.ViewModel.TreeZoom);
        Assert.Equal(0.8, App.ViewModel.DetailZoom, precision: 10);
    }

    [Fact]
    public async Task ZoomAssignment_IsNormalizedAndClamped()
    {
        await App.InitializeAsync();

        App.ViewModel.TreeZoom = 1.06;
        Assert.Equal(1.1, App.ViewModel.TreeZoom, precision: 10);

        App.ViewModel.TreeZoom = 5.0;
        Assert.Equal(2.0, App.ViewModel.TreeZoom);

        App.ViewModel.DetailZoom = double.NaN;
        Assert.Equal(1.0, App.ViewModel.DetailZoom);

        App.ViewModel.DetailZoom = -3.0;
        Assert.Equal(0.5, App.ViewModel.DetailZoom);
    }

    [Fact]
    public async Task RapidZoomChanges_ProduceOneWriteWithoutAnErrorBanner()
    {
        await App.InitializeAsync();

        // Alternating changes keep cancelling the previous debounce, which is
        // where a token-source race used to surface as a spurious save error.
        for (int change = 0; change < 25; change++)
        {
            App.ViewModel.TreeZoomInCommand.Execute(null);
            App.ViewModel.TreeZoomOutCommand.Execute(null);
            App.ViewModel.DetailZoomInCommand.Execute(null);
            App.ViewModel.DetailZoomOutCommand.Execute(null);
        }

        await App.Workspace.ZoomSaved.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Single(App.Workspace.SavedZooms);
        Assert.Equal((1.0, 1.0), App.Workspace.SavedZooms[0]);
        Assert.False(App.ViewModel.HasError);
        Assert.Null(App.ViewModel.ErrorMessage);
        Assert.DoesNotContain("not saved", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ZoomCommands_AreAvailableWithoutADatabase()
    {
        MainWindowViewModel viewModel = App.ViewModel;
        Assert.False(viewModel.HasDatabase);
        Assert.False(viewModel.AddItemCommand.CanExecute(null));

        Assert.True(viewModel.TreeZoomInCommand.CanExecute(null));
        Assert.True(viewModel.TreeZoomOutCommand.CanExecute(null));
        Assert.True(viewModel.TreeZoomResetCommand.CanExecute(null));
        Assert.True(viewModel.DetailZoomInCommand.CanExecute(null));
        Assert.True(viewModel.DetailZoomOutCommand.CanExecute(null));
        Assert.True(viewModel.DetailZoomResetCommand.CanExecute(null));

        viewModel.TreeZoomInCommand.Execute(null);
        Assert.Equal(1.1, viewModel.TreeZoom, precision: 10);

        await App.InitializeAsync();

        Assert.True(viewModel.HasDatabase);
        Assert.True(viewModel.TreeZoomInCommand.CanExecute(null));
        Assert.True(viewModel.TreeZoomOutCommand.CanExecute(null));
        Assert.True(viewModel.TreeZoomResetCommand.CanExecute(null));
        Assert.True(viewModel.DetailZoomInCommand.CanExecute(null));
        Assert.True(viewModel.DetailZoomOutCommand.CanExecute(null));
        Assert.True(viewModel.DetailZoomResetCommand.CanExecute(null));
    }

    [Fact]
    public async Task InitializeAsync_AppliesTheSavedZoomWithoutWritingItBack()
    {
        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(
            Db.DatabasePath,
            [Db.DatabasePath],
            ThemePreference.System,
            TreeZoom: 1.5,
            DetailZoom: 0.7));

        await App.InitializeAsync();

        Assert.Equal(1.5, App.ViewModel.TreeZoom);
        Assert.Equal(0.7, App.ViewModel.DetailZoom);
        Assert.Empty(App.Workspace.SavedZooms);

        // ApplySavedZoom suppresses persistence; a debounced save would land
        // well inside this window if the suppression were lost.
        await Assert.ThrowsAsync<TimeoutException>(
            () => App.Workspace.ZoomSaved.Task.WaitAsync(TimeSpan.FromMilliseconds(500)));
        Assert.Empty(App.Workspace.SavedZooms);

        WorkspaceSettings persisted = await store.LoadAsync();
        Assert.Equal(1.5, persisted.TreeZoom);
        Assert.Equal(0.7, persisted.DetailZoom);
    }

    [Fact]
    public async Task ChangingZoom_DebouncesAndPersistsBothCurrentValues()
    {
        await App.InitializeAsync();

        App.ViewModel.TreeZoomInCommand.Execute(null);
        App.ViewModel.TreeZoomInCommand.Execute(null);
        App.ViewModel.DetailZoomOutCommand.Execute(null);

        (double treeZoom, double detailZoom) =
            await App.Workspace.ZoomSaved.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1.2, treeZoom, precision: 10);
        Assert.Equal(0.9, detailZoom, precision: 10);
        Assert.Equal(1.2, App.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(0.9, App.ViewModel.DetailZoom, precision: 10);
        Assert.Single(App.Workspace.SavedZooms);

        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        WorkspaceSettings persisted = await store.LoadAsync();
        Assert.Equal(1.2, persisted.TreeZoom);
        Assert.Equal(0.9, persisted.DetailZoom);
    }

    [Fact]
    public async Task ZoomSaveFailure_KeepsTheAppliedZoomAndShowsAnError()
    {
        await App.InitializeAsync();
        App.Workspace.SaveZoomFailure = new IOException("Settings are read-only.");

        App.ViewModel.TreeZoomOutCommand.Execute(null);

        await TestApp.WaitForPropertyAsync(
            App.ViewModel,
            nameof(App.ViewModel.ErrorMessage),
            () => App.ViewModel.HasError);

        Assert.Equal(0.9, App.ViewModel.TreeZoom, precision: 10);
        Assert.Equal(1.0, App.ViewModel.DetailZoom);
        Assert.Contains("zoom preference could not be saved", App.ViewModel.ErrorMessage);
        Assert.Equal("Zoom applied, but not saved.", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task Disposing_CancelsAPendingDebouncedZoomSave()
    {
        await App.InitializeAsync();

        App.ViewModel.TreeZoomInCommand.Execute(null);
        App.ViewModel.Dispose();

        await Assert.ThrowsAsync<TimeoutException>(
            () => App.Workspace.ZoomSaved.Task.WaitAsync(TimeSpan.FromMilliseconds(500)));
        Assert.Empty(App.Workspace.SavedZooms);
    }

    [Fact]
    public async Task InitializeAsync_WhenTheDefaultDatabaseIsMissing_CreatesIt()
    {
        TestDatabase fresh = TestDatabase.Create();
        string defaultPath = Path.Combine(fresh.Directory, "default", "inventory.db");
        TestApp app = TestApp.Create(fresh, defaultPath);

        try
        {
            await app.InitializeAsync();

            Assert.True(File.Exists(defaultPath));
            Assert.Equal(defaultPath, app.ViewModel.CurrentDatabasePath);
            Assert.True(app.ViewModel.HasDatabase);
            Assert.Equal(2, app.ViewModel.RootNode!.Children.Count);
            Assert.Contains(
                app.ViewModel.RootNode.Children,
                child => child.Id == ReservedContainers.UnallocatedId);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task InitializeAsync_OpensTheLastDatabaseFromSettings_InsteadOfTheDefaultPath()
    {
        await using TestDatabase other = await TestDatabase.CreateAsync(Clock);
        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(
            other.DatabasePath,
            [other.DatabasePath, Db.DatabasePath]));

        string defaultPath = Path.Combine(Db.Directory, "fallback", "inventory.db");
        TestApp app = TestApp.Create(Db, defaultPath);

        try
        {
            await app.InitializeAsync();

            Assert.Equal(other.DatabasePath, app.ViewModel.CurrentDatabasePath);
            Assert.False(File.Exists(defaultPath));
            Assert.Contains(app.ViewModel.RecentDatabases, entry => entry.Path == other.DatabasePath);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task InitializeAsync_WhenTheLastDatabaseIsMissing_PromptsAndOpensTheLocatedFile()
    {
        string missingPath = Path.Combine(Db.Directory, "moved.db");
        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(missingPath, [missingPath]));

        string defaultPath = Path.Combine(Db.Directory, "fallback", "inventory.db");
        TestApp app = TestApp.Create(Db, defaultPath);
        app.Confirmations.Answers.Enqueue(true);
        app.Files.OpenDatabasePath = Db.DatabasePath;

        try
        {
            await app.InitializeAsync();

            Assert.Equal(Db.DatabasePath, app.ViewModel.CurrentDatabasePath);
            Assert.False(File.Exists(defaultPath));
            FakeConfirmationService.ConfirmationRequest prompt = Assert.Single(app.Confirmations.Confirmations);
            Assert.Equal("Database not found", prompt.Title);
            Assert.Contains("was not found", prompt.Message);
            Assert.DoesNotContain(Db.Directory, prompt.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task InitializeAsync_WhenTheLastDatabaseIsMissing_AndTheUserChoosesCreate_UsesTheDefaultPath()
    {
        string missingPath = Path.Combine(Db.Directory, "moved.db");
        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(missingPath, [missingPath]));

        string defaultPath = Path.Combine(Db.Directory, "created", "inventory.db");
        TestApp app = TestApp.Create(Db, defaultPath);
        app.Confirmations.Answers.Enqueue(false);

        try
        {
            await app.InitializeAsync();

            Assert.Equal(defaultPath, app.ViewModel.CurrentDatabasePath);
            Assert.True(File.Exists(defaultPath));
            Assert.Contains(app.ViewModel.RecentDatabases, entry => entry.Path == defaultPath);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task InitializeAsync_WhenSettingsAreUnreadable_UsesTheDefaultDatabaseAndReportsTheError()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string settingsPath = Path.Combine(Db.Directory, "settings.json");
        JsonWorkspaceSettingsStore store = new(settingsPath);
        await store.SaveAsync(new WorkspaceSettings(
            Path.Combine(Db.Directory, "missing.db"),
            []));

        await using FileStream held = new(
            settingsPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

        TestApp app = TestApp.Create(Db);

        try
        {
            await app.InitializeAsync();

            Assert.True(app.ViewModel.HasDatabase);
            Assert.Equal(Db.DatabasePath, app.ViewModel.CurrentDatabasePath);
            Assert.True(app.ViewModel.HasError);
            Assert.Contains("settings file could not be read", app.ViewModel.ErrorMessage);
            Assert.Contains("settings could not be read", app.ViewModel.StatusMessage);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task InitializeAsync_WhenTheLastDatabaseIsForeign_ShowsRecoveryAndKeepsRecentEntries()
    {
        string foreign = Path.Combine(Db.Directory, "foreign-last.db");
        await using (SqliteConnection connection = new($"Data Source={foreign};Mode=ReadWriteCreate"))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE SomethingElse (Id INTEGER PRIMARY KEY);";
            await command.ExecuteNonQueryAsync();
        }

        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(foreign, [foreign, Db.DatabasePath]));

        string defaultPath = Path.Combine(Db.Directory, "fallback", "inventory.db");
        TestApp app = TestApp.Create(Db, defaultPath);

        try
        {
            await app.InitializeAsync();

            Assert.True(app.ViewModel.HasError);
            Assert.Contains("could not be opened", app.ViewModel.ErrorMessage);
            Assert.DoesNotContain(Db.Directory, app.ViewModel.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            Assert.False(app.ViewModel.HasDatabase);
            Assert.Null(app.ViewModel.CurrentDatabasePath);

            FakeConfirmationService.MessageRequest error = Assert.Single(app.Confirmations.Errors);
            Assert.Equal("Database could not be opened", error.Title);
            Assert.DoesNotContain(Db.Directory, error.Message, StringComparison.OrdinalIgnoreCase);

            Assert.Contains(app.ViewModel.RecentDatabases, entry => entry.Path == foreign);
            RecentDatabaseViewModel recent = Assert.Single(
                app.ViewModel.RecentDatabases,
                entry => entry.Path == Db.DatabasePath);
            Assert.False(File.Exists(defaultPath));

            await recent.OpenCommand.ExecuteAsync(null);

            Assert.True(app.ViewModel.HasDatabase);
            Assert.Equal(Db.DatabasePath, app.ViewModel.CurrentDatabasePath);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task InitializeAsync_WhenTheLastDatabaseHasABrokenStructure_ShowsRecovery()
    {
        DateTimeOffset now = Clock.GetUtcNow();
        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt)
            VALUES ({Guid.NewGuid()}, 'Intruder', {TestInventory.BoxContainerTypeId},
                    {ReservedContainers.RootId}, {now}, {now});
            """);

        JsonWorkspaceSettingsStore store = new(Path.Combine(Db.Directory, "settings.json"));
        await store.SaveAsync(new WorkspaceSettings(Db.DatabasePath, [Db.DatabasePath]));

        TestApp app = TestApp.Create(Db);

        try
        {
            await app.InitializeAsync();

            Assert.True(app.ViewModel.HasError);
            Assert.Contains("could not be opened", app.ViewModel.ErrorMessage);
            Assert.False(app.ViewModel.HasDatabase);
            Assert.Contains(app.ViewModel.RecentDatabases, entry => entry.Path == Db.DatabasePath);

            FakeConfirmationService.MessageRequest error = Assert.Single(app.Confirmations.Errors);
            Assert.Equal("Database could not be opened", error.Title);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task RecentDatabaseEntry_OpensTheChosenDatabase()
    {
        await App.InitializeAsync();
        string secondPath = Path.Combine(Db.Directory, "second.db");
        App.Files.SaveDatabasePath = secondPath;

        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(secondPath, App.ViewModel.CurrentDatabasePath);
        Assert.Contains(App.ViewModel.RecentDatabases, entry => entry.Path == secondPath);

        RecentDatabaseViewModel previous = App.ViewModel.RecentDatabases
            .Single(entry => entry.Path == Db.DatabasePath);

        await previous.OpenCommand.ExecuteAsync(null);

        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
    }

    [Fact]
    public async Task SearchCommand_BuildsAFilteredTreeWithAncestors_AndClearRestoresIt()
    {
        Guid box = await Db.AddContainerAsync("Inventory box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        Assert.NotNull(App.FindNode(rice));

        App.ViewModel.SearchText = "beans";
        await App.ViewModel.SearchCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.IsFiltered);
        Assert.Contains("1 match", App.ViewModel.FilterStatusText);
        Assert.NotNull(App.FindNode(beans));
        Assert.NotNull(App.FindNode(box));
        Assert.NotNull(App.FindNode(ReservedContainers.MainId));
        Assert.Null(App.FindNode(rice));
        Assert.True(App.FindNode(beans)!.IsSearchMatch);
        Assert.False(App.FindNode(box)!.IsSearchMatch);
        Assert.True(App.FindNode(box)!.IsExpanded);

        Stack<InventoryNodeViewModel> filtered = new();
        filtered.Push(App.ViewModel.RootNode!);
        while (filtered.Count > 0)
        {
            InventoryNodeViewModel node = filtered.Pop();
            Assert.False(node.IsPlaceholder);
            Assert.False(node.HasPlaceholder);
            foreach (InventoryNodeViewModel child in node.Children)
            {
                filtered.Push(child);
            }
        }

        App.ViewModel.ClearSearchCommand.Execute(null);

        Assert.False(App.ViewModel.IsFiltered);
        Assert.Empty(App.ViewModel.SearchText);
        Assert.NotNull(App.ViewModel.RootNode);
        Assert.NotNull(App.FindNode(rice));
    }

    [Fact]
    public async Task SearchCommand_WithNoMatches_ShowsTheEmptyFilteredState()
    {
        await App.InitializeAsync();
        App.ViewModel.SearchText = "nothing here";

        await App.ViewModel.SearchCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.IsFiltered);
        Assert.Null(App.ViewModel.RootNode);
        Assert.Contains("No inventory matches", App.ViewModel.FilterStatusText);

        App.ViewModel.ClearSearchCommand.Execute(null);

        Assert.False(App.ViewModel.IsFiltered);
        Assert.NotNull(App.ViewModel.RootNode);
    }

    [Fact]
    public async Task Tree_LoadsChildrenLazily_AndPreservesExpansionAndChildViewModelsOnRefresh()
    {
        Guid firstChild = await Db.AddContainerAsync("First", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        Assert.False(main.HasLoadedChildren);
        InventoryNodeViewModel placeholder = Assert.Single(main.Children);
        Assert.True(main.HasPlaceholder);
        Assert.True(placeholder.IsPlaceholder);
        Assert.False(placeholder.IsVisible);
        Assert.Null(App.FindNode(placeholder.Id));

        await TestApp.ExpandAsync(main);

        Assert.True(main.HasLoadedChildren);
        Assert.False(main.HasPlaceholder);
        InventoryNodeViewModel firstNode = Assert.Single(main.Children);
        Assert.Equal(firstChild, firstNode.Id);

        Guid secondChild = await Db.AddContainerAsync("Second", ReservedContainers.MainId);
        await main.RefreshAsync();

        Assert.True(main.IsExpanded);
        Assert.False(main.HasPlaceholder);
        Assert.Equal(2, main.Children.Count);
        Assert.Equal(2, main.ChildCount);
        Assert.Same(firstNode, main.Children.Single(child => child.Id == firstChild));
        Assert.Contains(main.Children, child => child.Id == secondChild);
    }

    [Fact]
    public async Task ExpandAllCommand_ExpandsTheSelectedContainerSubtree_AndCollapseAllCollapsesIt()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid middle = await Db.AddContainerAsync("Middle", top);
        Guid item = await Db.AddItemAsync("Beans", middle);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel topNode = App.FindNode(top)!;
        await App.SelectAsync(top, "Top");

        Assert.True(App.ViewModel.IsContainerSelected);
        Assert.True(App.ViewModel.ExpandAllCommand.CanExecute(null));

        await App.ViewModel.ExpandAllCommand.ExecuteAsync(null);

        Assert.True(topNode.IsExpanded);
        Assert.True(topNode.HasLoadedChildren);
        InventoryNodeViewModel middleNode = App.FindNode(middle)!;
        Assert.True(middleNode.IsExpanded);
        Assert.True(middleNode.HasLoadedChildren);
        Assert.Contains(middleNode.Children, child => child.Id == item);

        Assert.True(App.ViewModel.CollapseAllCommand.CanExecute(null));
        App.ViewModel.CollapseAllCommand.Execute(null);

        Assert.False(topNode.IsExpanded);
        Assert.False(middleNode.IsExpanded);
    }

    [Fact]
    public async Task ExpandAllAndCollapseAll_AreUnavailableWhenAnItemIsSelected()
    {
        Guid item = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(item, "Beans");

        Assert.False(App.ViewModel.IsContainerSelected);
        Assert.False(App.ViewModel.ExpandAllCommand.CanExecute(null));
        Assert.False(App.ViewModel.CollapseAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task Tree_RecreatesThePlaceholderWhenARefreshRevealsChildrenBeforeLoading()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        Assert.False(boxNode.HasLoadedChildren);
        Assert.False(boxNode.HasPlaceholder);

        await Db.AddItemAsync("Late item", box);
        await boxNode.RefreshAsync();

        Assert.False(boxNode.HasLoadedChildren);
        Assert.True(boxNode.HasPlaceholder);
        Assert.True(Assert.Single(boxNode.Children).IsPlaceholder);

        await TestApp.ExpandAsync(boxNode);

        Assert.True(boxNode.HasLoadedChildren);
        Assert.False(boxNode.HasPlaceholder);
        Assert.Contains(boxNode.Children, child => child.Name == "Late item");
    }

    [Fact]
    public async Task LazyNode_KeepsItsPlaceholderAfterACancelledLoad_AndRetries()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Child", box);
        NodeSummary summary = Assert.Single(
            await Db.Tree.GetChildrenAsync(ReservedContainers.MainId),
            child => child.Id == box);

        InventoryNodeViewModel node = new(Db.Tree, summary, _ => { }, cancellationToken: CancellationToken.None);
        Assert.True(node.HasPlaceholder);

        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => node.LoadChildrenAsync(cancellationToken: cancellation.Token));

        Assert.False(node.HasLoadedChildren);
        Assert.True(node.HasPlaceholder);

        await node.LoadChildrenAsync();

        Assert.True(node.HasLoadedChildren);
        Assert.False(node.HasPlaceholder);
        Assert.Contains(node.Children, child => child.Name == "Child");
    }

    [Fact]
    public async Task CanMoveNode_AllowsValidMovesAndRejectsReservedItemsAndDescendants()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", top);
        Guid grandchild = await Db.AddContainerAsync("Grandchild", child);
        Guid item = await Db.AddItemAsync("Beans", top);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel topNode = App.FindNode(top)!;
        await TestApp.ExpandAsync(topNode);
        InventoryNodeViewModel childNode = App.FindNode(child)!;
        await TestApp.ExpandAsync(childNode);
        InventoryNodeViewModel grandchildNode = App.FindNode(grandchild)!;
        InventoryNodeViewModel itemNode = App.FindNode(item)!;
        InventoryNodeViewModel unallocatedNode = App.FindNode(ReservedContainers.UnallocatedId)!;

        Assert.True(itemNode.CanDrag);
        Assert.True(topNode.CanDrag);
        Assert.True(unallocatedNode.CanAcceptDrop);
        Assert.False(main.CanDrag);
        Assert.False(itemNode.CanAcceptDrop);
        Assert.True(MainWindowViewModel.CanMoveNode(itemNode, childNode));
        Assert.True(MainWindowViewModel.CanMoveNode(topNode, unallocatedNode));
        Assert.False(MainWindowViewModel.CanMoveNode(topNode, childNode));
        Assert.False(MainWindowViewModel.CanMoveNode(topNode, grandchildNode));
        Assert.False(MainWindowViewModel.CanMoveNode(topNode, topNode));
        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, itemNode));
        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, App.FindNode(ReservedContainers.RootId)!));
        Assert.False(MainWindowViewModel.CanMoveNode(main, childNode));
        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, topNode));
    }

    [Fact]
    public async Task CanMoveNode_RejectsNullAndPlaceholderNodes()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        InventoryNodeViewModel placeholder = Assert.Single(main.Children);
        Assert.True(placeholder.IsPlaceholder);

        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        await TestApp.ExpandAsync(boxNode);
        InventoryNodeViewModel itemNode = Assert.Single(boxNode.Children);

        Assert.False(MainWindowViewModel.CanMoveNode(null, boxNode));
        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, null));
        Assert.False(MainWindowViewModel.CanMoveNode(null, null));
        Assert.False(MainWindowViewModel.CanMoveNode(placeholder, boxNode));
        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, placeholder));
    }

    [Fact]
    public async Task CanMoveNode_AcceptsOnlyContainerTargetsAndRefusesReservedDragSources()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        Guid otherItem = await Db.AddItemAsync("Rice", target);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel targetNode = App.FindNode(target)!;
        await TestApp.ExpandAsync(targetNode);
        InventoryNodeViewModel itemNode = App.FindNode(item)!;
        InventoryNodeViewModel otherItemNode = App.FindNode(otherItem)!;
        InventoryNodeViewModel unallocatedNode = App.FindNode(ReservedContainers.UnallocatedId)!;
        InventoryNodeViewModel rootNode = App.FindNode(ReservedContainers.RootId)!;

        Assert.True(MainWindowViewModel.CanMoveNode(itemNode, main));
        Assert.False(MainWindowViewModel.CanMoveNode(sourceNode, main));
        Assert.True(MainWindowViewModel.CanMoveNode(itemNode, unallocatedNode));
        Assert.True(MainWindowViewModel.CanMoveNode(sourceNode, unallocatedNode));
        Assert.True(MainWindowViewModel.CanMoveNode(sourceNode, targetNode));

        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, rootNode));
        Assert.False(MainWindowViewModel.CanMoveNode(sourceNode, rootNode));
        Assert.False(MainWindowViewModel.CanMoveNode(itemNode, otherItemNode));
        Assert.False(MainWindowViewModel.CanMoveNode(sourceNode, sourceNode));

        Assert.True(itemNode.CanDrag);
        Assert.True(sourceNode.CanDrag);
        Assert.False(rootNode.CanDrag);
        Assert.False(main.CanDrag);
        Assert.False(unallocatedNode.CanDrag);
        Assert.False(rootNode.CanAcceptDrop);
        Assert.True(main.CanAcceptDrop);
        Assert.True(unallocatedNode.CanAcceptDrop);
        Assert.True(targetNode.CanAcceptDrop);
    }

    [Fact]
    public async Task CanMoveNode_RejectsDescendantDropsButAllowsItemsAnywhereValid()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid middle = await Db.AddContainerAsync("Middle", top);
        Guid deep = await Db.AddContainerAsync("Deep", middle);
        Guid item = await Db.AddItemAsync("Beans", middle);
        Guid sibling = await Db.AddContainerAsync("Sibling", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel topNode = App.FindNode(top)!;
        await TestApp.ExpandAsync(topNode);
        InventoryNodeViewModel middleNode = App.FindNode(middle)!;
        await TestApp.ExpandAsync(middleNode);

        InventoryNodeViewModel deepNode = App.FindNode(deep)!;
        InventoryNodeViewModel itemNode = App.FindNode(item)!;
        InventoryNodeViewModel siblingNode = App.FindNode(sibling)!;

        Assert.False(MainWindowViewModel.CanMoveNode(topNode, middleNode));
        Assert.False(MainWindowViewModel.CanMoveNode(topNode, deepNode));
        Assert.False(MainWindowViewModel.CanMoveNode(middleNode, deepNode));
        Assert.True(MainWindowViewModel.CanMoveNode(itemNode, topNode));
        Assert.True(MainWindowViewModel.CanMoveNode(itemNode, deepNode));
        Assert.True(MainWindowViewModel.CanMoveNode(middleNode, siblingNode));
    }

    [Fact]
    public async Task MoveNodeAsync_MovesAnItemAndRevealsItUnderTheNewParent()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel itemNode = App.FindNode(item)!;
        InventoryNodeViewModel targetNode = App.FindNode(target)!;
        Assert.False(targetNode.HasLoadedChildren);

        await App.ViewModel.MoveNodeAsync(itemNode, targetNode);

        Assert.Equal(target, await Db.GetContainerOfItemAsync(item));
        Assert.Equal(item, App.ViewModel.SelectedNode!.Id);
        Assert.Equal(targetNode.Id, App.ViewModel.SelectedNode.ParentContainerId);
        Assert.Equal("Beans", App.ViewModel.SelectedName);
        Assert.True(targetNode.HasLoadedChildren);
        Assert.True(targetNode.IsExpanded);
        Assert.Contains(targetNode.Children, child => child.Id == item);
        Assert.DoesNotContain(sourceNode.Children, child => child.Id == item);
        await App.WaitForPathAsync("Target / Beans");
        Assert.Equal($"Moved 'Beans' to 'Target'.", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task MoveNodeAsync_RefreshesOnlyTheAffectedBranches_PreservesExpansionAndRefreshesDetails()
    {
        TestDatabase database = await TestDatabase.CreateAsync(Clock);
        RecordingTreeQueryService recorder = new(database.Tree);
        await using TestApp app = TestApp.Create(database, tree: recorder);

        Guid source = await database.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await database.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid unrelated = await database.AddContainerAsync("Unrelated", ReservedContainers.MainId);
        Guid item = await database.AddItemAsync("Beans", source);
        await app.InitializeAsync();

        InventoryNodeViewModel main = app.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = app.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel targetNode = app.FindNode(target)!;
        await TestApp.ExpandAsync(targetNode);
        InventoryNodeViewModel unrelatedNode = app.FindNode(unrelated)!;
        await TestApp.ExpandAsync(unrelatedNode);
        InventoryNodeViewModel itemNode = app.FindNode(item)!;

        await app.SelectAsync(item, "Beans");
        recorder.Clear();
        Clock.Advance(TimeSpan.FromHours(1));

        await app.ViewModel.MoveNodeAsync(itemNode, targetNode);

        Assert.Equal(new[] { source, target }, recorder.ChildQueries);
        Assert.True(sourceNode.IsExpanded);
        Assert.True(targetNode.IsExpanded);
        Assert.True(unrelatedNode.IsExpanded);
        Assert.Same(unrelatedNode, main.Children.Single(child => child.Id == unrelated));
        Assert.Equal(target, await database.GetContainerOfItemAsync(item));
        Assert.Equal(item, app.ViewModel.SelectedNode!.Id);
        await app.WaitForPathAsync("Target / Beans");
        Assert.Equal(
            Clock.GetUtcNow().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture),
            app.ViewModel.SelectedUpdatedText);
    }

    [Fact]
    public async Task MoveNodeAsync_WhileFiltered_ClearsTheFilterAndRestoresTheUnfilteredTree()
    {
        Guid source = await Db.AddContainerAsync("Sauce box", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Soup shelf", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Soup", source);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel unfilteredItem = App.FindNode(item)!;

        App.ViewModel.SearchText = "soup";
        await App.ViewModel.SearchCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.IsFiltered);
        InventoryNodeViewModel filteredItem = App.FindNode(item)!;
        InventoryNodeViewModel filteredTarget = App.FindNode(target)!;
        Assert.NotSame(unfilteredItem, filteredItem);
        Assert.NotSame(main, App.FindNode(ReservedContainers.MainId));

        await App.ViewModel.MoveNodeAsync(filteredItem, filteredTarget);

        Assert.False(App.ViewModel.IsFiltered);
        Assert.Empty(App.ViewModel.SearchText);
        Assert.Null(App.ViewModel.FilterStatusText);
        Assert.Equal(ReservedContainers.RootId, App.ViewModel.RootNode!.Id);
        Assert.Equal(target, await Db.GetContainerOfItemAsync(item));
        await App.WaitForSelectionAsync("Soup");
        Assert.Equal(item, App.ViewModel.SelectedNode!.Id);
        Assert.Same(main, App.FindNode(ReservedContainers.MainId));
        Assert.NotNull(App.FindNode(item));
        Assert.Equal(target, App.FindNode(item)!.ParentContainerId);
    }

    [Fact]
    public async Task MoveNodeAsync_WhenTheServiceRejectsTheMove_ShowsTheErrorAndLeavesTheNodeInPlace()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", source);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel itemNode = App.FindNode(item)!;
        InventoryNodeViewModel targetNode = App.FindNode(target)!;

        // The tree still shows the target, but the database no longer has it.
        await Db.Inventory.DeleteContainerAsync(target, ContainerDeleteMode.DeleteContents);

        await App.ViewModel.MoveNodeAsync(itemNode, targetNode);

        Assert.True(App.ViewModel.HasError);
        Assert.Equal("The parent container was not found.", App.ViewModel.ErrorMessage);
        Assert.Equal("The last operation did not complete.", App.ViewModel.StatusMessage);
        Assert.False(App.ViewModel.IsBusy);
        Assert.Equal("Cannot complete the operation", Assert.Single(App.Confirmations.Errors).Title);
        Assert.Equal(source, await Db.GetContainerOfItemAsync(item));
        Assert.Contains(sourceNode.Children, child => child.Id == item);
    }

    [Fact]
    public async Task MoveNodeAsync_MovesAContainerSubtreeAndKeepsDescendantsAttached()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", source);
        Guid item = await Db.AddItemAsync("Beans", child);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        InventoryNodeViewModel targetNode = App.FindNode(target)!;

        await App.ViewModel.MoveNodeAsync(sourceNode, targetNode);

        Assert.Equal(target, await Db.GetParentOfContainerAsync(source));
        Assert.Equal(source, await Db.GetParentOfContainerAsync(child));
        Assert.Equal(child, await Db.GetContainerOfItemAsync(item));
        Assert.Equal(source, App.ViewModel.SelectedNode!.Id);
        Assert.Contains(targetNode.Children, node => node.Id == source);
    }

    [Fact]
    public async Task MoveNodeAsync_WhenTheServiceRejects_KeepsTheFilterAndSelection()
    {
        Guid source = await Db.AddContainerAsync("Match source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Match target", ReservedContainers.MainId);
        await App.InitializeAsync();

        App.ViewModel.SearchText = "Match";
        await App.ViewModel.SearchCommand.ExecuteAsync(null);

        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        InventoryNodeViewModel targetNode = App.FindNode(target)!;
        await App.SelectAsync(source, "Match source");

        string filterText = App.ViewModel.FilterStatusText!;
        Assert.True(App.ViewModel.IsFiltered);

        await Db.Inventory.DeleteContainerAsync(target, ContainerDeleteMode.DeleteContents);

        await App.ViewModel.MoveNodeAsync(sourceNode, targetNode);

        Assert.True(App.ViewModel.IsFiltered);
        Assert.Equal("Match", App.ViewModel.SearchText);
        Assert.Equal(filterText, App.ViewModel.FilterStatusText);
        Assert.Same(sourceNode, App.ViewModel.SelectedNode);
        Assert.Equal("Match source", App.ViewModel.SelectedName);
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(source));
    }

    [Fact]
    public async Task MoveNodeAsync_PreservesExpansionOfTheMovedSubtree()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", source);
        Guid grandchild = await Db.AddContainerAsync("Grandchild", child);
        await Db.AddItemAsync("Leaf", grandchild);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel sourceNode = App.FindNode(source)!;
        await TestApp.ExpandAsync(sourceNode);
        InventoryNodeViewModel childNode = App.FindNode(child)!;
        await TestApp.ExpandAsync(childNode);
        InventoryNodeViewModel grandchildNode = App.FindNode(grandchild)!;
        await TestApp.ExpandAsync(grandchildNode);

        Assert.True(grandchildNode.IsExpanded);
        Assert.True(grandchildNode.HasLoadedChildren);

        InventoryNodeViewModel targetNode = App.FindNode(target)!;
        await App.ViewModel.MoveNodeAsync(sourceNode, targetNode);

        InventoryNodeViewModel movedGrandchild = App.FindNode(grandchild)!;
        Assert.Equal(grandchild, movedGrandchild.Id);
        Assert.True(movedGrandchild.IsExpanded);
        Assert.True(movedGrandchild.HasLoadedChildren);
        Assert.Contains(movedGrandchild.Children, child => child.Name == "Leaf");
    }

    [Fact]
    public async Task MoveNodeAsync_WithAnInvalidOrSameParentDrop_IsANoOpWithFeedback()
    {
        Guid parent = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", parent);
        Guid item = await Db.AddItemAsync("Beans", parent);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel parentNode = App.FindNode(parent)!;
        await TestApp.ExpandAsync(parentNode);
        InventoryNodeViewModel childNode = App.FindNode(child)!;
        InventoryNodeViewModel itemNode = App.FindNode(item)!;

        await App.ViewModel.MoveNodeAsync(itemNode, parentNode);
        Assert.Equal(parent, await Db.GetContainerOfItemAsync(item));
        Assert.Contains("already in that container", App.ViewModel.StatusMessage);

        await App.ViewModel.MoveNodeAsync(parentNode, childNode);
        Assert.Equal(ReservedContainers.MainId, await Db.GetParentOfContainerAsync(parent));
        Assert.Contains("not allowed", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task SelectingANode_PopulatesTheDetailsPaneAndItsPath()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.UnallocatedId,
            quantity: 3,
            expiryDate: new DateOnly(2027, 4, 30));
        await App.InitializeAsync();

        await App.SelectAsync(ReservedContainers.MainId, "Storage");

        MainWindowViewModel viewModel = App.ViewModel;
        Assert.True(viewModel.HasSelection);
        Assert.True(viewModel.IsContainerSelected);
        Assert.False(viewModel.ShowSelectedInventoryFields);
        Assert.False(viewModel.IsSelectedSystemNode);
        Assert.Equal("Storage", viewModel.SelectedName);
        Assert.Equal("Storage Room or Zone", viewModel.SelectedTypeName);
        Assert.Equal("0 direct children", viewModel.SelectedChildCountText);
        Assert.Equal("Total items (including items in sub-containers): 0", viewModel.SelectedTotalItemsText);
        Assert.Equal("Total quantity (including items in sub-containers): 0", viewModel.SelectedTotalQuantityText);
        await App.WaitForPathAsync("Root / Storage");

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        Assert.True(viewModel.ShowSelectedInventoryFields);
        Assert.False(viewModel.IsContainerSelected);
        Assert.Null(viewModel.SelectedTotalItemsText);
        Assert.Null(viewModel.SelectedTotalQuantityText);
        Assert.Equal(3d.ToString("0.###", CultureInfo.CurrentCulture), viewModel.SelectedQuantityText);
        Assert.Equal("2027-04-30", viewModel.SelectedExpiryText);
        Assert.Equal("—", viewModel.SelectedMaintenanceText);

        await App.SelectAsync(ReservedContainers.UnallocatedId, "Unallocated");
        Assert.True(viewModel.IsSelectedSystemNode);
    }

    [Fact]
    public async Task SelectingAnItem_ShowsItsMinimumQuantityInTheDetailsPane()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.UnallocatedId,
            quantity: 2,
            minimumQuantity: 7.5);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        Assert.Equal(
            7.5.ToString("0.#########", CultureInfo.CurrentCulture),
            App.ViewModel.SelectedMinimumQuantityText);
    }

    [Fact]
    public async Task SelectingAContainer_ShowsNoMinimumQuantity()
    {
        await App.InitializeAsync();

        await App.SelectAsync(ReservedContainers.MainId, "Storage");

        Assert.Equal("—", App.ViewModel.SelectedMinimumQuantityText);
    }

    [Fact]
    public async Task SelectingANode_ShowsItsFullId_AndClearingTheSelectionClearsIt()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        await App.SelectAsync(ReservedContainers.MainId, "Storage");
        Assert.Equal(ReservedContainers.MainId.ToString("D"), App.ViewModel.SelectedIdText);

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");
        Assert.Equal(itemId.ToString("D"), App.ViewModel.SelectedIdText);

        App.ViewModel.SelectedNode = null;

        Assert.False(App.ViewModel.HasSelection);
        Assert.Null(App.ViewModel.SelectedIdText);
    }

    [Fact]
    public async Task OpenMovementLogCommand_WithAContainerSelected_ScopesToItsSubtree()
    {
        await App.InitializeAsync();
        await App.SelectAsync(ReservedContainers.MainId, "Storage");

        await App.ViewModel.OpenMovementLogCommand.ExecuteAsync(null);

        MovementLogViewModel log = Assert.Single(App.Dialogs.MovementLogs);
        Assert.True(log.HasFilter);
        Assert.True(log.IsSubtreeScope);
        Assert.Equal(ReservedContainers.MainId, log.SubtreeContainerId);
        Assert.Equal(
            $"Moves into or out of Storage and its current subcontainers · {ReservedContainers.MainId:D}",
            log.FilterText);
        await WaitForLogAsync(log);
        Assert.Empty(log.Entries);
        Assert.Equal("Chain intact: 0 entries verified.", log.VerificationMessage);
    }

    [Fact]
    public async Task OpenMovementLogCommand_WithAnItemSelected_FiltersByTheExactNode()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        await App.ViewModel.OpenMovementLogCommand.ExecuteAsync(null);

        MovementLogViewModel log = Assert.Single(App.Dialogs.MovementLogs);
        Assert.True(log.HasFilter);
        Assert.False(log.IsSubtreeScope);
        Assert.Null(log.SubtreeContainerId);
        Assert.Equal($"Beans · {itemId:D}", log.FilterText);
        await WaitForLogAsync(log);
    }

    [Fact]
    public async Task OpenMovementLogCommand_WithRootOrNoSelection_ShowsEveryNode()
    {
        await App.InitializeAsync();

        await App.ViewModel.OpenMovementLogCommand.ExecuteAsync(null);
        MovementLogViewModel noSelection = Assert.Single(App.Dialogs.MovementLogs);
        Assert.False(noSelection.HasFilter);
        Assert.Null(noSelection.SubtreeContainerId);
        Assert.Equal("All nodes", noSelection.FilterText);
        await WaitForLogAsync(noSelection);

        await App.SelectAsync(ReservedContainers.RootId, "Root");
        await App.ViewModel.OpenMovementLogCommand.ExecuteAsync(null);

        MovementLogViewModel root = App.Dialogs.MovementLogs[^1];
        Assert.False(root.HasFilter);
        Assert.Null(root.SubtreeContainerId);
        Assert.Equal("All nodes", root.FilterText);
        await WaitForLogAsync(root);
    }

    private static Task WaitForLogAsync(MovementLogViewModel log) =>
        TestApp.WaitForPropertyAsync(
            log,
            nameof(MovementLogViewModel.IsLoading),
            () => !log.IsLoading && log.HasVerification);

    [Fact]
    public async Task Selection_CommandsAreEnabledOnlyWhereTheRulesAllow()
    {
        Guid ordinary = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        MainWindowViewModel viewModel = App.ViewModel;
        Assert.False(viewModel.EditCommand.CanExecute(null));
        Assert.False(viewModel.DuplicateCommand.CanExecute(null));
        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        await App.SelectAsync(ReservedContainers.RootId, "Root");
        Assert.False(viewModel.EditCommand.CanExecute(null));
        Assert.False(viewModel.DuplicateCommand.CanExecute(null));
        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        await App.SelectAsync(ReservedContainers.MainId, "Storage");
        Assert.True(viewModel.EditCommand.CanExecute(null));
        Assert.False(viewModel.DuplicateCommand.CanExecute(null));
        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        await App.SelectAsync(ReservedContainers.UnallocatedId, "Unallocated");
        Assert.False(viewModel.EditCommand.CanExecute(null));
        Assert.False(viewModel.DuplicateCommand.CanExecute(null));
        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        await App.SelectAsync(ordinary, "Box");
        Assert.True(viewModel.EditCommand.CanExecute(null));
        Assert.True(viewModel.DuplicateCommand.CanExecute(null));
        Assert.True(viewModel.DeleteCommand.CanExecute(null));

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(item, "Beans");
        Assert.True(viewModel.EditCommand.CanExecute(null));
        Assert.True(viewModel.DuplicateCommand.CanExecute(null));
        Assert.True(viewModel.DeleteCommand.CanExecute(null));

        viewModel.SelectedNode = null;
        Assert.False(viewModel.HasSelection);
        Assert.False(viewModel.EditCommand.CanExecute(null));
    }

    [Fact]
    public async Task AddItemCommand_WithAConfirmedEditor_CreatesSelectsAndRevealsTheItem()
    {
        await App.InitializeAsync();

        App.Dialogs.OnShowItemEditor = async editor =>
        {
            Assert.Equal(ReservedContainers.UnallocatedId, editor.SelectedParent!.Id);
            Assert.DoesNotContain(editor.ParentOptions, option => option.Id == ReservedContainers.RootId);
            editor.Name = "Beans";
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };

        await App.ViewModel.AddItemCommand.ExecuteAsync(null);

        Assert.Equal("Item added.", App.ViewModel.StatusMessage);
        Assert.Equal(1, await Db.CountItemsAsync());
        Assert.Equal("Beans", App.ViewModel.SelectedNode!.Name);
        await App.WaitForSelectionAsync("Beans");
        Assert.True(App.ViewModel.ShowSelectedInventoryFields);
        Assert.False(App.ViewModel.IsContainerSelected);

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        Assert.Contains(unallocated.Children, child => child.Name == "Beans");
    }

    [Fact]
    public async Task AddItemCommand_UsesTheSelectedContainerAsTheDefaultParent()
    {
        await App.InitializeAsync();
        await App.SelectAsync(ReservedContainers.MainId, "Storage");

        App.Dialogs.OnShowItemEditor = async editor =>
        {
            Assert.Equal(ReservedContainers.MainId, editor.SelectedParent!.Id);
            editor.Name = "Beans";
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };

        await App.ViewModel.AddItemCommand.ExecuteAsync(null);

        Guid itemId = Assert.Single(await Db.Tree.GetChildrenAsync(ReservedContainers.MainId)).Id;
        Assert.Equal(ReservedContainers.MainId, await Db.GetContainerOfItemAsync(itemId));
    }

    [Fact]
    public async Task AddContainerCommand_WhenTheDialogIsCancelled_ChangesNothing()
    {
        await App.InitializeAsync();

        await App.ViewModel.AddContainerCommand.ExecuteAsync(null);

        Assert.Equal("Ready", App.ViewModel.StatusMessage);
        Assert.Equal(3, await Db.CountContainersAsync());
        Assert.Single(App.Dialogs.ContainerEditors);
    }

    [Fact]
    public async Task DuplicateCommand_SelectsAndRevealsTheCopy()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        await App.ViewModel.DuplicateCommand.ExecuteAsync(null);

        await TestApp.WaitForPropertyAsync(
            App.ViewModel,
            nameof(App.ViewModel.SelectedNode),
            () => App.ViewModel.SelectedNode is { IsVirtualGroup: false } node
                && node.Id != itemId
                && node.Name == "Beans");
        Assert.NotNull(App.ViewModel.SelectedNode);
        Assert.NotEqual(itemId, App.ViewModel.SelectedNode!.Id);
        Assert.Equal("Beans", App.ViewModel.SelectedNode.Name);
        Assert.Equal("Duplicated.", App.ViewModel.StatusMessage);
        Assert.Equal(2, await Db.CountItemsAsync());

        await TestApp.ExpandAsync(unallocated);
        Assert.Equal(2, unallocated.Children.Count(child => child.Kind == NodeKind.Item));
    }

    [Fact]
    public async Task DeleteItemCommand_RequiresConfirmationAndSelectsTheParent()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        App.Confirmations.Answers.Enqueue(false);
        await App.ViewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Single(App.Confirmations.Confirmations);
        Assert.Equal(1, await Db.CountItemsAsync());
        Assert.Equal("Beans", App.ViewModel.SelectedNode!.Name);

        App.Confirmations.Answers.Enqueue(true);
        await App.ViewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(0, await Db.CountItemsAsync());
        Assert.Equal("Item removed.", App.ViewModel.StatusMessage);
        Assert.Equal(ReservedContainers.UnallocatedId, App.ViewModel.SelectedNode!.Id);
        FakeConfirmationService.ConfirmationRequest request = App.Confirmations.Confirmations[^1];
        Assert.Contains("Beans", request.Message);
        Assert.Contains("Canned Food", request.Message);
    }

    [Fact]
    public async Task DeleteContainerCommand_UsesTheDeleteDialogAndRefreshesUnallocatedWhenKeepingContents()
    {
        Guid containerId = await Db.AddContainerAsync("Doomed", ReservedContainers.UnallocatedId);
        Guid survivor = await Db.AddItemAsync("Survivor", containerId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(containerId, "Doomed");

        App.Dialogs.OnShowDeleteContainer = dialog =>
        {
            Assert.Equal("Doomed", dialog.ContainerName);
            Assert.Equal("Delete everything: 1 container and 1 item.", dialog.DeleteContentsLabel);
            Assert.Equal("Keep contents: move 0 containers and 1 item to Unallocated.", dialog.KeepContentsLabel);
            return Task.FromResult<ContainerDeleteMode?>(ContainerDeleteMode.ReparentChildren);
        };

        await App.ViewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Single(App.Dialogs.DeleteDialogs);
        Assert.Null(await Db.Tree.GetNodeAsync(containerId));
        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetContainerOfItemAsync(survivor));
        Assert.Equal("Container removed.", App.ViewModel.StatusMessage);
        Assert.Equal(ReservedContainers.UnallocatedId, App.ViewModel.SelectedNode!.Id);

        await unallocated.RefreshAsync();
        Assert.Contains(unallocated.Children, child => child.Id == survivor);

        await App.SelectAsync(survivor, "Survivor");
        Assert.True(App.ViewModel.HasSelection);
        Assert.True(App.ViewModel.ShowSelectedInventoryFields);
        Assert.False(App.ViewModel.IsContainerSelected);
        Assert.Equal("Survivor", App.ViewModel.SelectedName);
    }

    [Fact]
    public async Task DeleteContainerCommand_WhenTheDialogIsCancelled_ChangesNothing()
    {
        Guid containerId = await Db.AddContainerAsync("Doomed", ReservedContainers.UnallocatedId);
        await App.InitializeAsync();

        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(containerId, "Doomed");

        await App.ViewModel.DeleteCommand.ExecuteAsync(null);

        Assert.NotNull(await Db.Tree.GetNodeAsync(containerId));
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ManageTypesCommand_RenamesTypesInTheLoadedTree()
    {
        Guid typeId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Gear",
            []));
        Guid containerId = await Db.AddContainerAsync(
            "Rack",
            ReservedContainers.MainId,
            typeId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        await App.SelectAsync(containerId, "Rack");
        Assert.Equal("Gear", App.ViewModel.SelectedTypeName);

        App.Dialogs.OnShowTypeEditor = async editor =>
        {
            editor.SelectedType = editor.Types.Single(type => type.Id == typeId);
            editor.Name = "Field gear";
            await editor.SaveCommand.ExecuteAsync(null);
        };

        await App.ViewModel.ManageTypesCommand.ExecuteAsync(null);

        Assert.Equal("Types updated.", App.ViewModel.StatusMessage);
        Assert.Equal("Field gear", App.ViewModel.SelectedTypeName);
        Assert.Equal("Field gear", App.FindNode(containerId)!.TypeName);
    }

    [Fact]
    public async Task OpenDatabaseCommand_OpensThePickedFile_AndReportsTheName()
    {
        await App.InitializeAsync();
        App.Files.OpenDatabasePath = Db.DatabasePath;

        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal($"Opened {Path.GetFileName(Db.DatabasePath)}.", App.ViewModel.StatusMessage);
        Assert.Equal(2, App.ViewModel.RootNode!.Children.Count);
    }

    [Fact]
    public async Task OpenDatabaseCommand_WithACancelledPicker_DoesNothing()
    {
        await App.InitializeAsync();
        App.Files.OpenDatabasePath = null;

        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Equal("Ready", App.ViewModel.StatusMessage);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
    }

    [Fact]
    public async Task OpenDatabaseCommand_WhenTheFileIsMissing_ShowsTheErrorAndKeepsTheCurrentDatabase()
    {
        await App.InitializeAsync();
        App.Files.OpenDatabasePath = Path.Combine(Db.Directory, "missing.db");

        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasError);
        Assert.Contains("not found", App.ViewModel.ErrorMessage);
        Assert.DoesNotContain(Db.Directory, App.ViewModel.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("The last operation did not complete.", App.ViewModel.StatusMessage);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.NotNull(App.ViewModel.RootNode);
        FakeConfirmationService.MessageRequest error = Assert.Single(App.Confirmations.Errors);
        Assert.Equal("File operation failed", error.Title);
    }

    [Fact]
    public async Task OpenDatabaseCommand_OfAForeignSqliteFile_ReportsNotAInventoryDatabase()
    {
        await App.InitializeAsync();
        string foreign = Path.Combine(Db.Directory, "foreign.db");

        await using (SqliteConnection connection = new($"Data Source={foreign};Mode=ReadWriteCreate"))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE SomethingElse (Id INTEGER PRIMARY KEY);";
            await command.ExecuteNonQueryAsync();
        }

        App.Files.OpenDatabasePath = foreign;
        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasError);
        Assert.Contains("not an Inventory Manager database", App.ViewModel.ErrorMessage);
        Assert.DoesNotContain(Db.Directory, App.ViewModel.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.NotNull(App.ViewModel.RootNode);
        Assert.Equal("Not an Inventory Manager database", Assert.Single(App.Confirmations.Errors).Title);
    }

    [Fact]
    public async Task OpenDatabaseCommand_WhenAfterDatabaseOpenedFails_RestoresPreviousDatabaseTreeAndProfile()
    {
        TestDatabase dbA = await TestDatabase.CreateAsync(Clock);
        Guid alphaBoxId = await dbA.AddContainerAsync("Alpha Box", ReservedContainers.MainId);
        RecordingTreeQueryService tree = new(dbA.Tree);
        await using TestApp app = TestApp.Create(dbA, tree: tree);
        await using TestDatabase dbB = await TestDatabase.CreateWithProfileAsync("electronics-workshop", Clock);
        await dbB.AddContainerAsync("Beta Rack", ReservedContainers.MainId);

        await app.InitializeAsync();
        Assert.Equal(dbA.DatabasePath, app.ViewModel.CurrentDatabasePath);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, app.ViewModel.DefaultProfileKey);

        // Fail the first Root load after DB B opens so OpenAsync succeeds,
        // AfterDatabaseOpenedAsync throws, and rollback reloads DB A cleanly.
        tree.FailNextGetNode(
            new IOException("The root container could not be read."),
            ReservedContainers.RootId);
        app.Files.OpenDatabasePath = dbB.DatabasePath;

        await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(app.ViewModel.HasError);
        Assert.Equal(dbA.DatabasePath, app.ViewModel.CurrentDatabasePath);
        Assert.Equal(dbA.DatabasePath, app.Workspace.CurrentDatabasePath);
        Assert.True(app.ViewModel.HasDatabase);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, app.ViewModel.DefaultProfileKey);
        Assert.Equal("Emergency Preparation", app.ViewModel.CurrentProfileName);

        InventoryNodeViewModel root = Assert.IsType<InventoryNodeViewModel>(app.ViewModel.RootNode);
        Assert.Equal(ReservedContainers.RootId, root.Id);
        Assert.True(root.IsExpanded);

        InventoryNodeViewModel home = Assert.IsType<InventoryNodeViewModel>(app.FindNode(ReservedContainers.MainId));
        await TestApp.ExpandAsync(home);
        Assert.Contains(home.Children, child => child.Id == alphaBoxId && child.Name == "Alpha Box");
        Assert.DoesNotContain(home.Children, child => child.Name == "Beta Rack");
    }

    [Fact]
    public async Task OpenDatabaseCommand_WhenAfterDatabaseOpenedFailsWithNoPreviousDatabase_ClosesWorkspaceAndResetsOpenState()
    {
        TestDatabase fresh = TestDatabase.Create(Clock);
        RecordingTreeQueryService tree = new(fresh.Tree);
        await using TestApp app = TestApp.Create(fresh, tree: tree);
        await using TestDatabase dbB = await TestDatabase.CreateWithProfileAsync("electronics-workshop", Clock);

        Assert.Null(app.Workspace.CurrentDatabasePath);
        Assert.False(app.ViewModel.HasDatabase);

        tree.FailNextGetNode(
            new IOException("The root container could not be read."),
            ReservedContainers.RootId);
        app.Files.OpenDatabasePath = dbB.DatabasePath;

        await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(app.ViewModel.HasError);
        Assert.False(app.ViewModel.HasDatabase);
        Assert.Null(app.ViewModel.CurrentDatabasePath);
        Assert.Null(app.ViewModel.RootNode);
        Assert.Empty(app.ViewModel.Roots);
        Assert.Null(app.ViewModel.DefaultProfileKey);
        Assert.Null(app.ViewModel.CurrentProfileName);
        Assert.Null(app.Workspace.CurrentDatabasePath);
    }

    [Fact]
    public async Task Errors_AreShownInline_EvenWhenTheErrorDialogFails_AndCanBeDismissed()
    {
        await App.InitializeAsync();
        App.Confirmations.ThrowOnError = true;
        App.Files.OpenDatabasePath = Path.Combine(Db.Directory, "missing.db");

        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasError);
        Assert.NotNull(App.ViewModel.ErrorMessage);

        App.ViewModel.DismissErrorCommand.Execute(null);

        Assert.False(App.ViewModel.HasError);
        Assert.Null(App.ViewModel.ErrorMessage);
    }

    [Fact]
    public async Task CreateDatabaseCommand_CreatesThePickedDatabaseAndLoadsItsTree()
    {
        await App.InitializeAsync();
        string newPath = Path.Combine(Db.Directory, "created.db");
        App.Files.SaveDatabasePath = newPath;

        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.True(File.Exists(newPath));
        Assert.Equal(newPath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal($"Created {Path.GetFileName(newPath)}.", App.ViewModel.StatusMessage);
        Assert.Equal(2, App.ViewModel.RootNode!.Children.Count);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task CreateDatabaseCommand_WhenTheFileExists_RestoresThePreviousDatabase()
    {
        await App.InitializeAsync();
        App.Files.SaveDatabasePath = Db.DatabasePath;

        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasError);
        Assert.Contains("already exists", App.ViewModel.ErrorMessage);
        Assert.DoesNotContain(Db.Directory, App.ViewModel.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.NotNull(App.ViewModel.RootNode);
    }

    [Fact]
    public async Task ExportCommand_WritesWherePicked_AndReportsTheRecordCount()
    {
        await App.InitializeAsync();
        string destination = Path.Combine(Db.Directory, "export.jsonl");
        App.Files.SaveJsonLinesPath = destination;

        await App.ViewModel.ExportJsonLinesCommand.ExecuteAsync(null);

        Assert.Equal(1, App.ExportService.CallCount);
        Assert.Equal(destination, App.ExportService.LastDestinationPath);
        Assert.Equal(false, App.ExportService.LastIncludeAttachments);
        ExportOptionsViewModel shownOptions = Assert.Single(App.Dialogs.ExportDialogs);
        Assert.Equal(destination, shownOptions.DestinationPath);
        Assert.False(shownOptions.IncludeAttachments);
        Assert.Equal("Exported 7 records.", App.ViewModel.StatusMessage);
        FakeConfirmationService.MessageRequest message = Assert.Single(App.Confirmations.Messages);
        Assert.Equal("Export complete", message.Title);
        Assert.Contains(destination, message.Message);
        Assert.Contains("attachments excluded", message.Message);
        Assert.Contains(
            App.Files.SuggestedFileNames,
            name => name == $"inventory-{Clock.GetLocalNow():yyyyMMdd-HHmm}.jsonl");
    }

    [Fact]
    public async Task ExportCommand_WhenUserOptsInToAttachments_ExportsWithAttachmentsEnabled()
    {
        await App.InitializeAsync();
        string destination = Path.Combine(Db.Directory, "export-with-attachments.jsonl");
        App.Files.SaveJsonLinesPath = destination;
        App.Dialogs.OnShowExportOptions = options =>
        {
            Assert.False(options.IncludeAttachments);
            options.IncludeAttachments = true;
            options.ExportCommand.Execute(null);
            return Task.FromResult(options.Result);
        };

        await App.ViewModel.ExportJsonLinesCommand.ExecuteAsync(null);

        Assert.Equal(1, App.ExportService.CallCount);
        Assert.Equal(destination, App.ExportService.LastDestinationPath);
        Assert.Equal(true, App.ExportService.LastIncludeAttachments);
        Assert.Equal("Exported 7 records (including attachments).", App.ViewModel.StatusMessage);
        FakeConfirmationService.MessageRequest message = Assert.Single(App.Confirmations.Messages);
        Assert.Equal("Export complete", message.Title);
        Assert.Contains("including attachments", message.Message);
        Assert.Contains(destination, message.Message);
    }

    [Fact]
    public async Task ExportCommand_WhenOptionsDialogIsCancelled_DoesNotExport()
    {
        await App.InitializeAsync();
        string destination = Path.Combine(Db.Directory, "cancelled-export.jsonl");
        App.Files.SaveJsonLinesPath = destination;
        App.Dialogs.OnShowExportOptions = options =>
        {
            options.CancelCommand.Execute(null);
            return Task.FromResult(options.Result);
        };

        await App.ViewModel.ExportJsonLinesCommand.ExecuteAsync(null);

        Assert.Single(App.Dialogs.ExportDialogs);
        Assert.Equal(0, App.ExportService.CallCount);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task BackupDatabaseCommand_IsDisabledWithoutADatabase_AndEnabledWhenOpen()
    {
        Assert.False(App.ViewModel.HasDatabase);
        Assert.False(App.ViewModel.BackupDatabaseCommand.CanExecute(null));

        await App.InitializeAsync();

        Assert.True(App.ViewModel.HasDatabase);
        Assert.True(App.ViewModel.BackupDatabaseCommand.CanExecute(null));

        int canExecuteChanges = 0;
        App.ViewModel.BackupDatabaseCommand.CanExecuteChanged += (_, _) => canExecuteChanges++;

        App.ViewModel.IsBusy = true;
        Assert.False(App.ViewModel.BackupDatabaseCommand.CanExecute(null));

        App.ViewModel.IsBusy = false;
        Assert.True(App.ViewModel.BackupDatabaseCommand.CanExecute(null));
        Assert.True(canExecuteChanges >= 2);
    }

    [Fact]
    public async Task BackupDatabaseCommand_WithACancelledPicker_DoesNotBackUpOrConfirm()
    {
        await App.InitializeAsync();
        Clock.Advance(TimeSpan.FromMinutes(17));
        App.Files.SaveBackupDatabasePath = null;

        await App.ViewModel.BackupDatabaseCommand.ExecuteAsync(null);

        string expectedSuggested = $"inventory-backup-{Clock.GetLocalNow():yyyyMMdd-HHmm}.db";
        Assert.Contains(App.Files.SuggestedFileNames, name => name == expectedSuggested);
        Assert.Equal(0, App.FakeBackupService.CallCount);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
        Assert.Empty(App.Confirmations.Messages);
        Assert.False(App.ViewModel.HasError);
    }

    [Fact]
    public async Task BackupDatabaseCommand_WritesWherePicked_DoesNotSwitchOrRecordRecent()
    {
        await using TestDatabase otherRecent = await TestDatabase.CreateAsync(Clock);
        JsonWorkspaceSettingsStore store = new(Db.SettingsPath);
        await store.SaveAsync(new WorkspaceSettings(
            Db.DatabasePath,
            [Db.DatabasePath, otherRecent.DatabasePath],
            ThemePreference.System));

        await App.InitializeAsync();
        string destination = Path.Combine(Db.Directory, "backups", "manual-backup.db");
        App.Files.SaveBackupDatabasePath = destination;

        await App.ViewModel.BackupDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(1, App.FakeBackupService.CallCount);
        Assert.Equal(destination, App.FakeBackupService.LastDestinationPath);
        Assert.True(App.FakeBackupService.LastOverwrite);
        Assert.Equal(
            [Db.DatabasePath, otherRecent.DatabasePath],
            App.FakeBackupService.LastKnownDatabasePaths);
        Assert.Equal("Database backed up.", App.ViewModel.StatusMessage);
        FakeConfirmationService.MessageRequest confirmation = Assert.Single(App.Confirmations.Messages);
        Assert.Equal("Database backup complete", confirmation.Title);
        Assert.Contains(destination, confirmation.Message);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.DoesNotContain(
            App.ViewModel.RecentDatabases,
            entry => string.Equals(entry.Path, destination, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            App.Files.SuggestedFileNames,
            name => name == $"inventory-backup-{Clock.GetLocalNow():yyyyMMdd-HHmm}.db");
    }

    [Fact]
    public async Task BackupDatabaseCommand_UsesActiveDatabaseStemInSuggestedFilename()
    {
        await App.InitializeAsync();
        string namedDbPath = Path.Combine(Db.Directory, "workshop.db");
        App.Files.SaveDatabasePath = namedDbPath;
        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Clock.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(5));
        App.Files.SaveBackupDatabasePath = null;

        await App.ViewModel.BackupDatabaseCommand.ExecuteAsync(null);

        Assert.Contains(
            App.Files.SuggestedFileNames,
            name => name == $"workshop-backup-{Clock.GetLocalNow():yyyyMMdd-HHmm}.db");
    }

    [Fact]
    public async Task BackupDatabaseCommand_WhenBackupFails_SurfacesErrorWithoutChangingActiveDatabase()
    {
        await App.InitializeAsync();
        App.Files.SaveBackupDatabasePath = Path.Combine(Db.Directory, "bad-backup.db");
        App.FakeBackupService.Failure = new InventoryRuleException("Choose a different location. That target is protected.");

        await App.ViewModel.BackupDatabaseCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasError);
        Assert.Contains("protected", App.ViewModel.ErrorMessage);
        FakeConfirmationService.MessageRequest error = Assert.Single(App.Confirmations.Errors);
        Assert.Equal("Cannot complete the operation", error.Title);
        Assert.Contains("protected", error.Message);
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.Empty(App.Confirmations.Messages);
    }

    [Fact]
    public async Task BackupDatabaseCommand_WithRealBackupService_CreatesStandaloneCopyWithoutTouchingActiveDatabase()
    {
        await using TestApp realBackupApp = TestApp.Create(Db, backupService: Db.BackupService);
        await realBackupApp.InitializeAsync();
        Guid boxId = await Db.AddContainerAsync("Real Backup Box", ReservedContainers.MainId);
        string destination = Path.Combine(Db.Directory, "backups", "real-copy.db");
        realBackupApp.Files.SaveBackupDatabasePath = destination;

        await realBackupApp.ViewModel.BackupDatabaseCommand.ExecuteAsync(null);

        Assert.False(realBackupApp.ViewModel.HasError);
        Assert.Equal("Database backed up.", realBackupApp.ViewModel.StatusMessage);
        Assert.Equal(Db.DatabasePath, realBackupApp.ViewModel.CurrentDatabasePath);
        Assert.True(File.Exists(destination));
        Assert.DoesNotContain(
            realBackupApp.ViewModel.RecentDatabases,
            entry => string.Equals(entry.Path, destination, StringComparison.OrdinalIgnoreCase));

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite($"Data Source={destination};Mode=ReadOnly;Pooling=False")
            .Options;
        await using InventoryDbContext backupContext = new(options);
        Assert.True(await backupContext.Containers.AsNoTracking().AnyAsync(container => container.Id == boxId));
    }

    [Fact]
    public async Task ExportCommand_WithACancelledPicker_DoesNotExport()
    {
        await App.InitializeAsync();
        App.Files.SaveJsonLinesPath = null;

        await App.ViewModel.ExportJsonLinesCommand.ExecuteAsync(null);

        Assert.Equal(0, App.ExportService.CallCount);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ImportJsonLinesCommand_RequiresConfirmationBeforeImporting()
    {
        await App.InitializeAsync();
        string source = Path.Combine(Db.Directory, "import.jsonl");
        App.Files.OpenJsonLinesPath = source;

        App.Confirmations.Answers.Enqueue(false);
        await App.ViewModel.ImportJsonLinesCommand.ExecuteAsync(null);

        Assert.Null(App.ImportService.LastJsonLinesPath);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);

        App.ImportService.Result = new ImportResult(1, 1, 2, 3, 4, 5);
        App.Confirmations.Answers.Enqueue(true);
        await App.ViewModel.ImportJsonLinesCommand.ExecuteAsync(null);

        Assert.Equal(source, App.ImportService.LastJsonLinesPath);
        Assert.Equal("Imported 3 containers and 4 items.", App.ViewModel.StatusMessage);
        Assert.Equal(2, App.Confirmations.Confirmations.Count);
        FakeConfirmationService.ConfirmationRequest request = App.Confirmations.Confirmations[^1];
        Assert.Equal("Import JSON Lines", request.Title);
        Assert.Contains("backup", request.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Import complete", App.Confirmations.Messages[^1].Title);
    }

    [Fact]
    public async Task ImportJsonLinesCommand_WhenTheImportFails_ShowsTheLineAndLeavesTheUiUsable()
    {
        await App.InitializeAsync();
        App.Files.OpenJsonLinesPath = Path.Combine(Db.Directory, "bad.jsonl");
        App.Confirmations.Answers.Enqueue(true);
        App.ImportService.Failure = new ImportException("Duplicate container id 'x'.", 12);

        await App.ViewModel.ImportJsonLinesCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.HasError);
        Assert.Contains("Line 12", App.ViewModel.ErrorMessage);
        Assert.Contains("Duplicate container id", App.ViewModel.ErrorMessage);
        Assert.Equal("Import failed", Assert.Single(App.Confirmations.Errors).Title);
        Assert.True(App.ViewModel.HasDatabase);
        Assert.NotNull(App.ViewModel.RootNode);
    }

    [Fact]
    public async Task ImportDatabaseCommand_RequiresConfirmationBeforeImporting()
    {
        await App.InitializeAsync();
        string source = Path.Combine(Db.Directory, "other.db");
        App.Files.ImportDatabasePath = source;

        App.Confirmations.Answers.Enqueue(false);
        await App.ViewModel.ImportDatabaseCommand.ExecuteAsync(null);
        Assert.Null(App.ImportService.LastDatabasePath);

        App.Confirmations.Answers.Enqueue(true);
        await App.ViewModel.ImportDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(source, App.ImportService.LastDatabasePath);
        Assert.Equal("Imported 4 containers and 5 items.", App.ViewModel.StatusMessage);
        Assert.Equal("Import complete", App.Confirmations.Messages[^1].Title);
    }

    [Fact]
    public async Task ImportDatabaseCommand_WhenThePickerIsCancelled_DoesNothing()
    {
        await App.InitializeAsync();
        App.Files.ImportDatabasePath = null;

        await App.ViewModel.ImportDatabaseCommand.ExecuteAsync(null);

        Assert.Null(App.ImportService.LastDatabasePath);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ConsumeCommand_WithAnOrdinaryItem_ConsumesPartAndKeepsItSelected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId, quantity: 10);
        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        Assert.True(App.ViewModel.CanConsumeSelected);
        Assert.True(App.ViewModel.ConsumeCommand.CanExecute(null));

        App.Dialogs.OnShowConsumeItem = dialog =>
        {
            Assert.Equal("Beans", dialog.ItemName);
            Assert.Equal("10", dialog.AvailableQuantityText);
            return Task.FromResult<double?>(2.5);
        };

        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        NodeDetails item = await Db.GetNodeAsync(itemId);
        Assert.Equal(7.5, item.Quantity);
        Assert.Equal(itemId, App.ViewModel.SelectedNode!.Id);
        Assert.Equal(7.5.ToString("0.###", CultureInfo.CurrentCulture), App.ViewModel.SelectedQuantityText);
        Assert.True(App.ViewModel.CanConsumeSelected);
        Assert.Equal(1, await CountConsumptionEntriesAsync());
        Assert.Contains("left", App.ViewModel.StatusMessage);
        Assert.Single(App.Dialogs.ConsumeDialogs);
    }

    [Fact]
    public async Task ConsumeCommand_StatusMessageKeepsASmallRemainderPrecise()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId, quantity: 10);
        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        App.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(0.0004);

        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        Assert.Equal(
            "Consumed 0.0004 of 'Beans'. 9.9996 left.",
            App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ConsumeCommand_ConsumingTheLastItem_SelectsTheParentAndRemovesTheItem()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId, quantity: 4);
        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        App.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(4);

        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        Assert.Null(await Db.Tree.GetNodeAsync(itemId));
        Assert.Equal(ReservedContainers.UnallocatedId, App.ViewModel.SelectedNode!.Id);
        Assert.False(App.ViewModel.CanConsumeSelected);
        Assert.Equal(1, await CountConsumptionEntriesAsync());
        Assert.Contains("removed", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ConsumeCommand_WhenTheDialogIsCancelled_ChangesNothing()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId, quantity: 10);
        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Beans");

        App.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(null);

        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        Assert.Equal(10, (await Db.GetNodeAsync(itemId)).Quantity);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
        Assert.Equal(0, await CountConsumptionEntriesAsync());
    }

    [Fact]
    public async Task ConsumeCommand_WhenThePostCommitRefreshFails_ReportsTheConsumeAsSucceeded()
    {
        TestDatabase database = await TestDatabase.CreateAsync(Clock);
        RecordingTreeQueryService tree = new(database.Tree);
        await using TestApp app = TestApp.Create(database, tree: tree);

        Guid itemId = await database.AddItemAsync("Beans", ReservedContainers.UnallocatedId, quantity: 10);
        await app.InitializeAsync();
        InventoryNodeViewModel unallocated = app.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await app.SelectAsync(itemId, "Beans");

        app.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(2.5);

        // The write commits before the tree refresh. A refresh failure must not be
        // reported as a failed consume, or the user could consume the same amount
        // again.
        tree.GetNodeFailure = new IOException("The tree could not be read.");

        await app.ViewModel.ConsumeCommand.ExecuteAsync(null);

        await using var context = await database.CreateContextAsync();
        Assert.Equal(1, await context.ConsumptionLogEntries.CountAsync());
        Assert.Equal(
            "Consumed, but the view could not be refreshed.",
            app.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ConsumeCommand_WithAContentItemOrContainer_IsDisabled()
    {
        Guid noteId = await Db.AddItemAsync(
            "Note",
            ReservedContainers.UnallocatedId,
            BuiltInTypes.NoteItemTypeId);
        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);

        await App.SelectAsync(noteId, "Note");
        Assert.False(App.ViewModel.CanConsumeSelected);
        Assert.False(App.ViewModel.ConsumeCommand.CanExecute(null));

        await App.SelectAsync(ReservedContainers.UnallocatedId, "Unallocated");
        Assert.False(App.ViewModel.CanConsumeSelected);
        Assert.False(App.ViewModel.ConsumeCommand.CanExecute(null));
    }

    [Fact]
    public async Task ConsumeCommand_WithAnOrdinaryItemAndNoQuantity_IsDisabled()
    {
        Guid itemId = await Db.AddItemAsync("Empty jar", ReservedContainers.UnallocatedId, quantity: 0);
        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        await App.SelectAsync(itemId, "Empty jar");

        Assert.True(App.ViewModel.ShowSelectedInventoryFields);
        Assert.False(App.ViewModel.IsContainerSelected);
        Assert.False(App.ViewModel.CanConsumeSelected);
        Assert.False(App.ViewModel.ConsumeCommand.CanExecute(null));
    }

    [Fact]
    public async Task CreateDatabaseCommand_PromptsForProfileAndPersistsChosenProfile()
    {
        await App.InitializeAsync();
        string newPath = Path.Combine(Db.Directory, "electronics.db");
        App.Files.SaveDatabasePath = newPath;
        App.Dialogs.OnShowChooseProfile = dialog =>
        {
            Assert.Equal("Choose database profile", dialog.Title);
            Assert.Equal("Create database", dialog.ConfirmLabel);
            Assert.Equal(BuiltInTypes.DefaultProfileKey, dialog.SelectedProfile?.Key);
            return Task.FromResult<string?>("electronics-workshop");
        };

        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.Single(App.Dialogs.ProfileDialogs);
        Assert.True(File.Exists(newPath));
        Assert.Equal(newPath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal("electronics-workshop", App.ViewModel.DefaultProfileKey);
        Assert.Equal("Electronics Workshop Storeroom", App.ViewModel.CurrentProfileName);
        Assert.True(App.ViewModel.HasCurrentProfile);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task CreateDatabaseCommand_WhenProfileSelectionIsCancelled_CreatesNoFileAndKeepsCurrentDatabase()
    {
        await App.InitializeAsync();
        string cancelledPath = Path.Combine(Db.Directory, "cancelled.db");
        App.Files.SaveDatabasePath = cancelledPath;
        App.Dialogs.OnShowChooseProfile = _ => Task.FromResult<string?>(null);

        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.Single(App.Dialogs.ProfileDialogs);
        Assert.False(File.Exists(cancelledPath));
        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, App.ViewModel.DefaultProfileKey);
        Assert.Equal("Ready", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ChangeDatabaseProfileCommand_PreselectsCurrentProfileSavesChangeAndNotifiesLocalWrite()
    {
        await App.InitializeAsync();
        Assert.Equal(BuiltInTypes.DefaultProfileKey, App.ViewModel.DefaultProfileKey);
        Assert.Equal("Emergency Preparation", App.ViewModel.CurrentProfileName);

        int beginBefore = App.Changes.BeginWriteCount;
        int endBefore = App.Changes.LocalWriteCount;

        App.Dialogs.OnShowChooseProfile = dialog =>
        {
            Assert.Equal("Database profile", dialog.Title);
            Assert.Equal(BuiltInTypes.DefaultProfileKey, dialog.SelectedProfile?.Key);
            return Task.FromResult<string?>("woodworking-carpentry");
        };

        await App.ViewModel.ChangeDatabaseProfileCommand.ExecuteAsync(null);

        Assert.Single(App.Dialogs.ProfileDialogs);
        Assert.Equal("woodworking-carpentry", App.ViewModel.DefaultProfileKey);
        Assert.Equal("Carpentry, Joinery & Woodworking Workshop Storeroom", App.ViewModel.CurrentProfileName);
        Assert.Equal("woodworking-carpentry", await Db.Profiles.GetDefaultProfileKeyAsync());
        Assert.Equal(beginBefore + 1, App.Changes.BeginWriteCount);
        Assert.Equal(endBefore + 1, App.Changes.LocalWriteCount);
        Assert.Equal(
            "Database profile set to Carpentry, Joinery & Woodworking Workshop Storeroom.",
            App.ViewModel.StatusMessage);

        // Cancelling keeps the updated profile unchanged.
        App.Dialogs.OnShowChooseProfile = dialog =>
        {
            Assert.Equal("woodworking-carpentry", dialog.SelectedProfile?.Key);
            return Task.FromResult<string?>(null);
        };

        await App.ViewModel.ChangeDatabaseProfileCommand.ExecuteAsync(null);

        Assert.Equal("woodworking-carpentry", App.ViewModel.DefaultProfileKey);
        Assert.Equal("woodworking-carpentry", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public void ChangeDatabaseProfileCommand_WhenNoDatabaseIsOpen_IsDisabled()
    {
        Assert.False(App.ViewModel.HasDatabase);
        Assert.False(App.ViewModel.ChangeDatabaseProfileCommand.CanExecute(null));
    }

    [Fact]
    public async Task SwitchingDatabases_UpdatesDefaultProfileAndCurrentProfileNameWithoutLeakingState()
    {
        await App.InitializeAsync();
        Assert.Equal(BuiltInTypes.DefaultProfileKey, App.ViewModel.DefaultProfileKey);
        Assert.Equal("Emergency Preparation", App.ViewModel.CurrentProfileName);

        string secondPath = Path.Combine(Db.Directory, "plumbers.db");
        App.Files.SaveDatabasePath = secondPath;
        App.Dialogs.OnShowChooseProfile = _ => Task.FromResult<string?>("plumbers-storeroom");

        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(secondPath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal("plumbers-storeroom", App.ViewModel.DefaultProfileKey);
        Assert.Equal("Plumbers Storeroom", App.ViewModel.CurrentProfileName);

        RecentDatabaseViewModel firstDatabase = App.ViewModel.RecentDatabases
            .Single(entry => entry.Path == Db.DatabasePath);

        await firstDatabase.OpenCommand.ExecuteAsync(null);

        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, App.ViewModel.DefaultProfileKey);
        Assert.Equal("Emergency Preparation", App.ViewModel.CurrentProfileName);
    }

    [Fact]
    public async Task HasRecentDatabases_FollowsRecentDatabaseList()
    {
        Assert.Empty(App.ViewModel.RecentDatabases);
        Assert.False(App.ViewModel.HasRecentDatabases);

        List<string?> changedProperties = [];
        App.ViewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        await App.InitializeAsync();

        Assert.NotEmpty(App.ViewModel.RecentDatabases);
        Assert.True(App.ViewModel.HasRecentDatabases);
        Assert.Contains(nameof(MainWindowViewModel.HasRecentDatabases), changedProperties);
    }

    [Fact]
    public async Task OpenRecentDatabase_SwitchesFromLoadedDatabaseToAnotherAndRefreshesTreeAndProfile()
    {
        await Db.AddContainerAsync("Alpha Pantry", ReservedContainers.MainId);
        await App.InitializeAsync();
        Assert.Equal(BuiltInTypes.DefaultProfileKey, App.ViewModel.DefaultProfileKey);
        Assert.Equal("Emergency Preparation", App.ViewModel.CurrentProfileName);

        string secondPath = Path.Combine(Db.Directory, "plumbers-storeroom.db");
        App.Files.SaveDatabasePath = secondPath;
        App.Dialogs.OnShowChooseProfile = _ => Task.FromResult<string?>("plumbers-storeroom");
        await App.ViewModel.CreateDatabaseCommand.ExecuteAsync(null);
        Guid pipeRackId = await Db.AddContainerAsync("Copper Pipe Rack", ReservedContainers.MainId);

        // Switch back to DB A so DB A is active while DB B sits in RecentDatabases.
        App.Files.OpenDatabasePath = Db.DatabasePath;
        await App.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(Db.DatabasePath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal("Emergency Preparation", App.ViewModel.CurrentProfileName);
        Assert.Equal(Db.DatabasePath, App.ViewModel.RecentDatabases[0].Path);

        RecentDatabaseViewModel secondRecent = App.ViewModel.RecentDatabases
            .Single(entry => entry.Path == secondPath);

        await secondRecent.OpenCommand.ExecuteAsync(null);

        Assert.False(App.ViewModel.HasError);
        Assert.Equal(secondPath, App.ViewModel.CurrentDatabasePath);
        Assert.Equal("plumbers-storeroom", App.ViewModel.DefaultProfileKey);
        Assert.Equal("Plumbers Storeroom", App.ViewModel.CurrentProfileName);
        Assert.Equal($"Inventory Manager — {Path.GetFileName(secondPath)}", App.ViewModel.WindowTitle);
        Assert.Equal(secondPath, App.ViewModel.RecentDatabases[0].Path);

        InventoryNodeViewModel root = Assert.IsType<InventoryNodeViewModel>(App.ViewModel.RootNode);
        Assert.Equal(ReservedContainers.RootId, root.Id);
        Assert.True(root.IsExpanded);
        Assert.Equal(2, root.Children.Count);
        Assert.Contains(root.Children, child => child.Id == ReservedContainers.MainId);
        Assert.Contains(root.Children, child => child.Id == ReservedContainers.UnallocatedId);

        InventoryNodeViewModel home = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(home);
        Assert.Contains(home.Children, child => child.Id == pipeRackId && child.Name == "Copper Pipe Rack");
        Assert.DoesNotContain(home.Children, child => child.Name == "Alpha Pantry");
    }

    [Fact]
    public async Task RemovedExternalProfile_InitializesGracefullyAndAllowsSwitchingToAvailableProfile()
    {
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE DatabaseSettings SET DefaultProfileKey = {"removed-lab"} WHERE Id = {DatabaseSettings.SingletonId};");

        await App.InitializeAsync();

        Assert.False(App.ViewModel.HasError);
        Assert.Equal("removed-lab", App.ViewModel.DefaultProfileKey);
        Assert.Equal("removed-lab", App.ViewModel.CurrentProfileName);
        Assert.True(App.ViewModel.HasCurrentProfile);

        App.Dialogs.OnShowChooseProfile = dialog =>
        {
            Assert.NotNull(dialog.SelectedProfile);
            Assert.Equal(BuiltInTypes.DefaultProfileKey, dialog.SelectedProfile!.Key);
            return Task.FromResult<string?>("electronics-workshop");
        };

        await App.ViewModel.ChangeDatabaseProfileCommand.ExecuteAsync(null);

        Assert.Equal("electronics-workshop", App.ViewModel.DefaultProfileKey);
        Assert.Equal("Electronics Workshop Storeroom", App.ViewModel.CurrentProfileName);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task ContainerNode_DisplaysRecursiveTotalsInDetailTextAndAccessibleName_AndExcludesContentOnly()
    {
        Guid garage = await Db.AddContainerAsync("Garage", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", garage);
        Guid notesOnly = await Db.AddContainerAsync("Notes", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", shelf, quantity: 2.5);
        await Db.AddItemAsync("Rice", garage, quantity: 1.5);
        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            BuiltInTypes.ListItemTypeId,
            notesOnly,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            ListEntries: [new ItemListEntryInput(null, "Step", false)]));

        await App.InitializeAsync();
        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);

        InventoryNodeViewModel garageNode = App.FindNode(garage)!;
        InventoryNodeViewModel notesNode = App.FindNode(notesOnly)!;

        string expectedQuantity = 4d.ToString("0.###", CultureInfo.CurrentCulture);
        Assert.True(garageNode.HasDetail);
        Assert.Equal($"2 items · ×{expectedQuantity} total", garageNode.DetailText);
        Assert.Contains($"2 items · ×{expectedQuantity} total", garageNode.AccessibleName);

        Assert.False(notesNode.HasDetail);
        Assert.Equal(string.Empty, notesNode.DetailText);
        Assert.Equal("Notes, Box, 1 children", notesNode.AccessibleName);

        await App.SelectAsync(garage, "Garage");
        Assert.Equal("2 direct children", App.ViewModel.SelectedChildCountText);
        Assert.Equal("Total items (including items in sub-containers): 2", App.ViewModel.SelectedTotalItemsText);
        Assert.Equal(
            $"Total quantity (including items in sub-containers): {4d.ToString("0.#########", CultureInfo.CurrentCulture)}",
            App.ViewModel.SelectedTotalQuantityText);
    }

    [Fact]
    public async Task NestedItemMutations_RefreshLoadedAncestorContainerTotalsThroughRoot()
    {
        Guid garage = await Db.AddContainerAsync("Garage", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", garage);
        Guid targetBox = await Db.AddContainerAsync("Target Box", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync("Beans", shelf, quantity: 5);

        await App.InitializeAsync();
        InventoryNodeViewModel root = App.ViewModel.RootNode!;
        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel garageNode = App.FindNode(garage)!;
        await TestApp.ExpandAsync(garageNode);
        InventoryNodeViewModel shelfNode = App.FindNode(shelf)!;
        await TestApp.ExpandAsync(shelfNode);
        InventoryNodeViewModel targetNode = App.FindNode(targetBox)!;
        InventoryNodeViewModel itemNode = App.FindNode(itemId)!;

        Assert.Equal(1, root.TotalItemCount);
        Assert.Equal(5, root.TotalItemQuantity, 6);
        Assert.Equal(1, main.TotalItemCount);
        Assert.Equal(5, main.TotalItemQuantity, 6);
        Assert.Equal(1, garageNode.TotalItemCount);
        Assert.Equal(5, garageNode.TotalItemQuantity, 6);

        // 1. Add item inside nested shelf -> updates shelf, garage, main, root.
        await App.SelectAsync(shelf, "Shelf");
        App.Dialogs.OnShowItemEditor = async editor =>
        {
            editor.Name = "Rice";
            editor.Quantity = 3m;
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };
        await App.ViewModel.AddItemCommand.ExecuteAsync(null);

        Assert.Equal(2, shelfNode.TotalItemCount);
        Assert.Equal(8, shelfNode.TotalItemQuantity, 6);
        Assert.Equal(2, garageNode.TotalItemCount);
        Assert.Equal(8, garageNode.TotalItemQuantity, 6);
        Assert.Equal(2, main.TotalItemCount);
        Assert.Equal(8, main.TotalItemQuantity, 6);
        Assert.Equal(2, root.TotalItemCount);
        Assert.Equal(8, root.TotalItemQuantity, 6);

        // 2. Edit Beans quantity from 5 -> 7.
        await App.SelectAsync(itemId, "Beans");
        App.Dialogs.OnShowItemEditor = async editor =>
        {
            editor.Quantity = 7m;
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };
        await App.ViewModel.EditCommand.ExecuteAsync(null);

        Assert.Equal(2, garageNode.TotalItemCount);
        Assert.Equal(10, garageNode.TotalItemQuantity, 6);
        Assert.Equal(10, root.TotalItemQuantity, 6);

        // 3. Consume 2 from Beans (10 -> 8).
        App.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(2);
        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        Assert.Equal(2, garageNode.TotalItemCount);
        Assert.Equal(8, garageNode.TotalItemQuantity, 6);
        Assert.Equal(8, root.TotalItemQuantity, 6);

        // 4. Move Beans from shelf to targetBox (target=5, garage=3, main=8).
        itemNode = App.FindNode(itemId)!;
        await App.ViewModel.MoveNodeAsync(itemNode, targetNode);

        Assert.Equal(1, shelfNode.TotalItemCount);
        Assert.Equal(3, shelfNode.TotalItemQuantity, 6);
        Assert.Equal(1, garageNode.TotalItemCount);
        Assert.Equal(3, garageNode.TotalItemQuantity, 6);
        Assert.Equal(1, targetNode.TotalItemCount);
        Assert.Equal(5, targetNode.TotalItemQuantity, 6);
        Assert.Equal(2, main.TotalItemCount);
        Assert.Equal(8, main.TotalItemQuantity, 6);

        // 5. Delete Beans from targetBox -> target=0, main=1/3, root=1/3.
        await App.SelectAsync(itemId, "Beans");
        await App.ViewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(0, targetNode.TotalItemCount);
        Assert.Equal(0, targetNode.TotalItemQuantity, 6);
        Assert.Equal(1, main.TotalItemCount);
        Assert.Equal(3, main.TotalItemQuantity, 6);
        Assert.Equal(1, root.TotalItemCount);
        Assert.Equal(3, root.TotalItemQuantity, 6);
    }

    [Fact]
    public async Task EditCommand_ForItemAndContainer_PassesTreeQueryServiceForConflictRecovery()
    {
        Guid containerId = await Db.AddContainerAsync("Conflict Box", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync("Conflict Beans", containerId, quantity: 2);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel containerNode = App.FindNode(containerId)!;
        await TestApp.ExpandAsync(containerNode);

        // 1. Item edit conflict recovery wired via MainWindowViewModel.EditAsync().
        await App.SelectAsync(itemId, "Conflict Beans");
        App.Dialogs.OnShowItemEditor = async editor =>
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                itemId, "Externally Renamed", TestInventory.CannedFoodTypeId, containerId, 5, null, null, []));

            editor.Name = "Overwritten Beans";
            editor.Quantity = 11m;
            await editor.SaveCommand.ExecuteAsync(null);

            Assert.Null(editor.Result);
            Assert.Contains("Your edits are still here; saving again will overwrite the newer version.", editor.ValidationMessage);

            Clock.Advance(TimeSpan.FromMinutes(1));
            await editor.SaveCommand.ExecuteAsync(null);

            Assert.NotNull(editor.Result);
            return true;
        };

        await App.ViewModel.EditCommand.ExecuteAsync(null);

        NodeDetails updatedItem = await Db.GetNodeAsync(itemId);
        Assert.Equal("Overwritten Beans", updatedItem.Name);
        Assert.Equal(11, updatedItem.Quantity);

        // 2. Container edit conflict recovery wired via MainWindowViewModel.EditAsync().
        await App.SelectAsync(containerId, "Conflict Box");
        App.Dialogs.OnShowContainerEditor = async editor =>
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
                containerId, "Externally Renamed Box", TestInventory.BoxContainerTypeId, ReservedContainers.MainId, []));

            editor.Name = "Overwritten Box";
            await editor.SaveCommand.ExecuteAsync(null);

            Assert.Null(editor.Result);
            Assert.Contains("Your edits are still here; saving again will overwrite the newer version.", editor.ValidationMessage);

            Clock.Advance(TimeSpan.FromMinutes(1));
            await editor.SaveCommand.ExecuteAsync(null);

            Assert.NotNull(editor.Result);
            return true;
        };

        await App.ViewModel.EditCommand.ExecuteAsync(null);

        NodeDetails updatedContainer = await Db.GetNodeAsync(containerId);
        Assert.Equal("Overwritten Box", updatedContainer.Name);
    }

    private async Task<int> CountConsumptionEntriesAsync()
    {
        await using var context = await Db.CreateContextAsync();
        return await context.ConsumptionLogEntries.CountAsync();
    }
}
