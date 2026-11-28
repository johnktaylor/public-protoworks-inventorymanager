using InventoryManager.Server;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The desktop shell's server lifecycle: start after a successful open when the
/// saved settings enable it, stay stopped when disabled, turn a start failure
/// into a status message, and re-evaluate the server when the database changes.
/// </summary>
[Collection("Server tests")]
public sealed class MainWindowWebServerTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";

    private TestTimeProvider _clock = null!;
    private TestDatabase _database = null!;
    private InventoryWebServer? _server;
    private TestApp? _app;

    public async Task InitializeAsync()
    {
        _clock = new TestTimeProvider();
        _database = await TestDatabase.CreateAsync(_clock);
    }

    public async Task DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.StopAsync();
            _server.Dispose();
        }

        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
        else
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task Initialize_WhenTheServerIsEnabled_StartsItAfterOpeningTheDatabase()
    {
        await _database.AppUsers.CreateAsync("alice", Password);
        await _database.Workspace.SaveServerAsync(
            TestServerFactory.EnabledSettings(FreePort.Reserve()));
        TestApp app = CreateApp();

        await app.InitializeAsync();

        Assert.True(app.ViewModel.HasDatabase);
        Assert.True(_server!.Status.IsRunning);
        Assert.Equal(_database.DatabasePath, _server.Status.DatabasePath);
        Assert.Equal("Ready", app.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task Initialize_WhenTheServerIsDisabled_LeavesItStopped()
    {
        TestApp app = CreateApp();

        await app.InitializeAsync();

        Assert.True(app.ViewModel.HasDatabase);
        Assert.False(_server!.Status.IsRunning);
        Assert.Equal("Ready", app.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task Initialize_WithUnreadableServerSettings_ReportsAStoppedServerInsteadOfReady()
    {
        SwitchableSettingsStore settings = new()
        {
            LoadFailure = new IOException("The settings file is locked."),
        };
        _server = TestServerFactory.Create(_database, _clock, settingsStore: settings);
        _app = TestApp.Create(
            _database,
            appUsers: _database.AppUsers,
            webServer: _server);

        await _app.InitializeAsync();

        Assert.True(_app.ViewModel.HasDatabase);
        Assert.False(_server.Status.IsRunning);
        Assert.NotNull(_server.Status.LastError);
        Assert.NotEqual("Ready", _app.ViewModel.StatusMessage);
        Assert.Contains("Web server stopped:", _app.ViewModel.StatusMessage);
        Assert.Contains("settings could not be read", _app.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task Initialize_WhenTheServerCannotStart_ReportsAStatusMessage_AndKeepsTheDatabaseOpen()
    {
        // Enabled, but this database has no users, so the server must refuse to
        // start. The desktop must still open the inventory.
        await _database.Workspace.SaveServerAsync(
            TestServerFactory.EnabledSettings(FreePort.Reserve()));
        TestApp app = CreateApp();

        await app.InitializeAsync();

        Assert.True(app.ViewModel.HasDatabase);
        Assert.False(_server!.Status.IsRunning);
        Assert.Contains("Web server stopped: Add at least one user", app.ViewModel.StatusMessage);
        Assert.False(app.ViewModel.HasError);
    }

    [Fact]
    public async Task SwitchingToADatabaseWithoutUsers_StopsThePreviousServer()
    {
        await _database.AppUsers.CreateAsync("alice", Password);
        await _database.Workspace.SaveServerAsync(
            TestServerFactory.EnabledSettings(FreePort.Reserve()));
        TestApp app = CreateApp();
        await app.InitializeAsync();
        Assert.True(_server!.Status.IsRunning);

        TestDatabase other = await TestDatabase.CreateAsync(_clock);
        try
        {
            app.Files.OpenDatabasePath = other.DatabasePath;
            await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

            Assert.Equal(other.DatabasePath, app.ViewModel.CurrentDatabasePath);
            Assert.False(_server.Status.IsRunning);
            Assert.Equal(other.DatabasePath, _server.Status.DatabasePath);
            Assert.Contains("Add at least one user", _server.Status.LastError);

            // Leave the shared workspace on the first database so the temporary
            // second database can be deleted safely.
            app.Files.OpenDatabasePath = _database.DatabasePath;
            await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);
            Assert.True(_server.Status.IsRunning);
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task SwitchingToADatabaseWithUsers_RestartsTheServerAgainstTheNewDatabase()
    {
        await _database.AppUsers.CreateAsync("alice", Password);
        await _database.Workspace.SaveServerAsync(
            TestServerFactory.EnabledSettings(FreePort.Reserve()));
        TestApp app = CreateApp();
        await app.InitializeAsync();

        TestDatabase other = await TestDatabase.CreateAsync(_clock);
        try
        {
            await other.AppUsers.CreateAsync("bob", Password);

            app.Files.OpenDatabasePath = other.DatabasePath;
            await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

            Assert.True(_server!.Status.IsRunning);
            Assert.Equal(other.DatabasePath, _server.Status.DatabasePath);

            app.Files.OpenDatabasePath = _database.DatabasePath;
            await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);
            Assert.True(_server.Status.IsRunning);
            Assert.Equal(_database.DatabasePath, _server.Status.DatabasePath);
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_FailedSwitch_RestoresThePreviousDatabaseAndRestartsTheServer()
    {
        await _database.AppUsers.CreateAsync("alice", Password);
        await _database.Workspace.SaveServerAsync(
            TestServerFactory.EnabledSettings(FreePort.Reserve()));
        TestApp app = CreateApp();
        await app.InitializeAsync();
        Assert.True(_server!.Status.IsRunning);

        app.Files.OpenDatabasePath = Path.Combine(_database.Directory, "missing.db");
        await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.True(app.ViewModel.HasDatabase);
        Assert.Equal(_database.DatabasePath, app.ViewModel.CurrentDatabasePath);
        Assert.True(app.ViewModel.HasError);
        Assert.True(_server.Status.IsRunning);
        Assert.Equal(_database.DatabasePath, _server.Status.DatabasePath);
    }

    [Fact]
    public async Task ASwitchIsAborted_WhenTheServerStillReportsThatItIsRunning()
    {
        await _database.AppUsers.CreateAsync("alice", Password);
        await _database.Workspace.SaveServerAsync(
            TestServerFactory.EnabledSettings(FreePort.Reserve()));
        TestApp app = CreateApp();
        await app.InitializeAsync();
        Assert.True(_server!.Status.IsRunning);

        // A failed stop leaves Status.IsRunning true. Disposing the server leaves
        // the same last snapshot, so StopAsync returns it without a second real
        // attempt; that is the exact guard the view model must honour.
        await _server.DisposeAsync();
        Assert.True(_server.Status.IsRunning);

        TestDatabase other = await TestDatabase.CreateAsync(_clock);
        try
        {
            app.Files.OpenDatabasePath = other.DatabasePath;

            await app.ViewModel.OpenDatabaseCommand.ExecuteAsync(null);

            Assert.Equal(_database.DatabasePath, app.ViewModel.CurrentDatabasePath);
            Assert.True(_server.Status.IsRunning);
            Assert.Equal(
                "The database was not switched because the web server could not be stopped.",
                app.ViewModel.StatusMessage);
            Assert.Equal(3, await other.CountContainersAsync());
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task OpenServerSettings_WithoutAWebServer_ReportsThatItIsUnavailable()
    {
        _app = TestApp.Create(_database);

        await _app.ViewModel.OpenServerSettingsCommand.ExecuteAsync(null);

        Assert.Equal("The web server is not available in this build.", _app.ViewModel.StatusMessage);
        Assert.Empty(_app.Dialogs.ServerSettings);
    }

    [Fact]
    public async Task OpenServerSettings_WithAWebServer_OpensTheSettingsWindow()
    {
        TestApp app = CreateApp();

        await app.ViewModel.OpenServerSettingsCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.ServerSettings);
        Assert.Equal("Ready", app.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task ManageUsers_WithAWebServer_OpensTheUsersWindow()
    {
        TestApp app = CreateApp();
        await app.InitializeAsync();

        await app.ViewModel.ManageUsersCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.UserDialogs);
        Assert.Equal("Ready", app.ViewModel.StatusMessage);
    }

    private TestApp CreateApp()
    {
        _server = TestServerFactory.Create(_database, _clock);
        _app = TestApp.Create(
            _database,
            appUsers: _database.AppUsers,
            webServer: _server);
        return _app;
    }
}
