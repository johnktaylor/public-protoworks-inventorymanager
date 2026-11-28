using System.Globalization;
using System.Net;
using System.Net.Sockets;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Server;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The web server settings window: loading, validation, persistence, applying
/// start/stop, and the inline failure messages. The server is real; the
/// workspace settings store and file picker are test doubles.
/// </summary>
[Collection("Server tests")]
public sealed class ServerSettingsViewModelTests : DatabaseTest
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task Load_WithNoSavedSettings_ShowsTheDocumentedDefaults()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);

            Assert.False(viewModel.EnableServer);
            Assert.Equal(ServerBindCatalog.Loopback, viewModel.SelectedBind);
            Assert.Equal(ServerSettings.DefaultPort, viewModel.Port);
            Assert.False(viewModel.UseHttps);
            Assert.Null(viewModel.CertificatePath);
            Assert.Equal("Stopped", viewModel.StatusText);
            Assert.False(viewModel.HasUrls);
            Assert.False(viewModel.HasError);
            Assert.Contains(Path.GetFileName(Db.DatabasePath), viewModel.DatabaseText);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Load_WithSavedSettings_FillsTheControls()
    {
        await Db.Workspace.SaveServerAsync(new ServerSettings(
            Enabled: true,
            BindAddress: ServerSettings.AnyAddress,
            Port: 5190,
            UseHttps: false));
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);

            Assert.True(viewModel.EnableServer);
            Assert.Equal(ServerBindCatalog.Lan, viewModel.SelectedBind);
            Assert.Equal(5190m, viewModel.Port);
            Assert.False(viewModel.UseHttps);
            Assert.Null(viewModel.CertificatePath);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WithNoDatabase_FailsClearly_AndWritesNoSettings()
    {
        StubWorkspace workspace = new(currentDatabasePath: null);
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, workspace: workspace);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);
            viewModel.EnableServer = true;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Equal(
                "Open an inventory database before enabling the web server.",
                viewModel.ErrorMessage);
            Assert.Empty(workspace.SavedServers);
            Assert.False(server.Status.IsRunning);
            Assert.Equal(
                "No database is open. Open one before enabling the server.",
                viewModel.DatabaseText);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WithNoUsers_FailsClearly_AndDoesNotStart()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.EnableServer = true;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Contains("Add at least one user", viewModel.ErrorMessage);
            Assert.False((await Db.Workspace.GetSettingsAsync()).Server.Enabled);
            Assert.False(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_EnabledStartsTheServer_AndApplyingDisabledStopsIt()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        int port = FreePort.Reserve();
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.EnableServer = true;
            viewModel.Port = port;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.True(server.Status.IsRunning);
            Assert.Equal("Running", viewModel.StatusText);
            Assert.True(viewModel.HasUrls);
            Assert.Contains(port.ToString(), viewModel.UrlsText);
            Assert.True((await Db.Workspace.GetSettingsAsync()).Server.Enabled);

            viewModel.EnableServer = false;
            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.False(server.Status.IsRunning);
            Assert.Equal("Stopped", viewModel.StatusText);
            Assert.False(viewModel.HasUrls);

            ServerSettings saved = (await Db.Workspace.GetSettingsAsync()).Server;
            Assert.False(saved.Enabled);
            Assert.Equal(port, saved.Port);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WithThePortInUse_ShowsTheStartError()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        using TcpListener occupied = new(IPAddress.Loopback, 0);
        occupied.Start();
        int port = ((IPEndPoint)occupied.LocalEndpoint).Port;

        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.EnableServer = true;
            viewModel.Port = port;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.False(server.Status.IsRunning);
            Assert.NotNull(viewModel.ErrorMessage);
            Assert.Equal("Stopped \u2014 start failed", viewModel.StatusText);
            Assert.False(viewModel.HasUrls);
            Assert.False((await Db.Workspace.GetSettingsAsync()).Server.Enabled);
        }
        finally
        {
            occupied.Stop();
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WithHttpsAndNoCertificate_FailsBeforeSaving()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.EnableServer = true;
            viewModel.UseHttps = true;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Equal("Choose a PFX certificate file before enabling HTTPS.", viewModel.ErrorMessage);
            Assert.False((await Db.Workspace.GetSettingsAsync()).Server.Enabled);
            Assert.False(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WithAMissingCertificateFile_ShowsTheServerError()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.EnableServer = true;
            viewModel.UseHttps = true;
            viewModel.CertificatePath = Path.Combine(Db.Directory, "missing.pfx");

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.False(server.Status.IsRunning);
            Assert.Contains("certificate file was not found", viewModel.ErrorMessage);
            Assert.Equal("Stopped \u2014 start failed", viewModel.StatusText);
            Assert.False((await Db.Workspace.GetSettingsAsync()).Server.Enabled);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_DisabledWithHttpsAndNoCertificate_SavesTheSettings()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.EnableServer = false;
            viewModel.UseHttps = true;
            viewModel.CertificatePath = null;
            viewModel.Port = 5197m;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.False(viewModel.HasError);
            ServerSettings saved = (await Db.Workspace.GetSettingsAsync()).Server;
            Assert.False(saved.Enabled);
            Assert.True(saved.UseHttps);
            Assert.Null(saved.CertificatePath);
            Assert.Equal(5197, saved.Port);
            Assert.False(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WhenTheServerApplyThrows_ReportsAStartFailure()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        StubWorkspace workspace = new(Db.DatabasePath)
        {
            FailPathReadNumber = 2,
            PathReadFailure = new IOException("The active database path is unavailable."),
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, workspace: workspace);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);
            viewModel.EnableServer = true;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Equal("The web server could not be started.", viewModel.ErrorMessage);
            Assert.False(server.Status.IsRunning);
            Assert.Empty(workspace.SavedServers);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WhenTheUserStoreCannotBeRead_ReportsAUserReadFailure()
    {
        ThrowingAppUserService users = new()
        {
            ListFailure = new IOException("The user table is locked."),
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(
                Db.Workspace,
                server,
                users: users);
            viewModel.EnableServer = true;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Equal(
                "The web users could not be read, so the server was not started.",
                viewModel.ErrorMessage);
            Assert.False(server.Status.IsRunning);
            Assert.False((await Db.Workspace.GetSettingsAsync()).Server.Enabled);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ShowCleartextWarning_IsOnOnlyForAnEnabledLanHttpServer()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);

            viewModel.EnableServer = true;
            viewModel.SelectedBind = ServerBindCatalog.Lan;
            viewModel.UseHttps = false;
            Assert.True(viewModel.ShowCleartextWarning);

            viewModel.UseHttps = true;
            Assert.False(viewModel.ShowCleartextWarning);

            viewModel.UseHttps = false;
            viewModel.SelectedBind = ServerBindCatalog.Loopback;
            Assert.False(viewModel.ShowCleartextWarning);

            viewModel.SelectedBind = ServerBindCatalog.Lan;
            viewModel.EnableServer = false;
            Assert.False(viewModel.ShowCleartextWarning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("1.5")]
    public async Task Apply_WithAnInvalidPort_ShowsThePortMessage(string? portText)
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.Port = portText is null
                ? null
                : decimal.Parse(portText, CultureInfo.InvariantCulture);

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Equal(
                "The port must be a whole number between 1 and 65535.",
                viewModel.ErrorMessage);
            Assert.False(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WithTheLanBind_SavesTheAnyAddress()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            viewModel.SelectedBind = ServerBindCatalog.Lan;
            viewModel.Port = 5195m;

            await viewModel.ApplyCommand.ExecuteAsync(null);

            ServerSettings saved = (await Db.Workspace.GetSettingsAsync()).Server;
            Assert.Equal(ServerSettings.AnyAddress, saved.BindAddress);
            Assert.Equal(5195, saved.Port);
            Assert.False(saved.Enabled);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Save_AfterASuccessfulApply_RequestsClose_ButApplyDoesNot()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server);
            int closeRequests = 0;
            viewModel.CloseRequested += () => closeRequests++;

            await viewModel.ApplyCommand.ExecuteAsync(null);
            Assert.Equal(0, closeRequests);

            await viewModel.SaveCommand.ExecuteAsync(null);
            Assert.Equal(1, closeRequests);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WhenTheSettingsWriteFails_ShowsTheSaveError()
    {
        TestWorkspace workspace = new(Db.Workspace, Db.DatabasePath)
        {
            SaveServerFailure = new IOException("The disk is full."),
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, workspace: workspace);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.Equal(
                "The server was applied, but the settings could not be saved.",
                viewModel.ErrorMessage);
            Assert.False(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Save_WhenTheRunningSettingsDiffer_DoesNotPersistOrClose()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        ServerSettings running = TestServerFactory.EnabledSettings(FreePort.Reserve());
        SwitchableSettingsStore settings = new()
        {
            Settings = WorkspaceSettings.Empty with { Server = running },
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, settingsStore: settings);
        try
        {
            Assert.True((await server.StartIfEnabledAsync()).IsRunning);
            await server.DisposeAsync();
            Assert.True(server.Status.IsRunning);
            Assert.Null(server.Status.LastError);

            TestWorkspace workspace = new(Db.Workspace, Db.DatabasePath);
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);
            viewModel.EnableServer = true;
            viewModel.Port = FreePort.Reserve();
            int closeRequests = 0;
            viewModel.CloseRequested += () => closeRequests++;

            await viewModel.SaveCommand.ExecuteAsync(null);

            Assert.Equal(
                "The web server did not start with the requested settings.",
                viewModel.ErrorMessage);
            Assert.Empty(workspace.SavedServers);
            Assert.Equal(0, closeRequests);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Save_WhenTheServerStillReportsRunning_DoesNotPersistOrClose()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        ServerSettings desired = TestServerFactory.EnabledSettings(FreePort.Reserve());
        SwitchableSettingsStore settings = new()
        {
            Settings = WorkspaceSettings.Empty with { Server = desired },
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, settingsStore: settings);
        try
        {
            Assert.True((await server.StartIfEnabledAsync()).IsRunning);

            settings.LoadFailure = new IOException("The settings file is locked.");
            ServerStatus warning = await server.StartIfEnabledAsync();
            Assert.True(warning.IsRunning);
            Assert.NotNull(warning.LastError);

            // Freeze the failed status: the server now reports running, with the
            // warning, for every later apply, exactly like a failed stop.
            await server.DisposeAsync();
            Assert.True(server.Status.IsRunning);

            TestWorkspace workspace = new(Db.Workspace, Db.DatabasePath);
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);
            viewModel.EnableServer = true;
            viewModel.Port = FreePort.Reserve();
            int closeRequests = 0;
            viewModel.CloseRequested += () => closeRequests++;

            await viewModel.SaveCommand.ExecuteAsync(null);

            Assert.Equal(warning.LastError, viewModel.ErrorMessage);
            Assert.Empty(workspace.SavedServers);
            Assert.Equal(0, closeRequests);
            Assert.True(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Apply_WhenSavingFailsAfterASuccessfulStart_LeavesTheServerRunningAndSaysSo()
    {
        await Db.AppUsers.CreateAsync("alice", Password);
        TestWorkspace workspace = new(Db.Workspace, Db.DatabasePath)
        {
            SaveServerFailure = new IOException("The disk is full."),
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, workspace: workspace);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);
            viewModel.EnableServer = true;
            viewModel.Port = FreePort.Reserve();

            await viewModel.ApplyCommand.ExecuteAsync(null);

            Assert.True(server.Status.IsRunning);
            Assert.Equal(
                "The server was applied, but the settings could not be saved.",
                viewModel.ErrorMessage);
            Assert.Equal("Running", viewModel.StatusText);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task Load_WhenTheSettingsCannotBeRead_ShowsTheLoadError()
    {
        StubWorkspace workspace = new(Db.DatabasePath)
        {
            GetSettingsFailure = new IOException("The settings file is locked."),
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, workspace: workspace);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(workspace, server);

            Assert.Equal("The server settings could not be loaded.", viewModel.ErrorMessage);
            Assert.False(viewModel.IsBusy);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task BrowseCertificate_SetsThePickedPath_AndClearRemovesIt()
    {
        FakeFilePickerService files = new() { CertificatePath = "C:/certs/server.pfx" };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerSettingsViewModel viewModel = await CreateViewModelAsync(Db.Workspace, server, files);

            await viewModel.BrowseCertificateCommand.ExecuteAsync(null);
            Assert.Equal("C:/certs/server.pfx", viewModel.CertificatePath);

            viewModel.ClearCertificateCommand.Execute(null);
            Assert.Null(viewModel.CertificatePath);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    private async Task<ServerSettingsViewModel> CreateViewModelAsync(
        IInventoryWorkspace workspace,
        InventoryWebServer server,
        FakeFilePickerService? files = null,
        IAppUserService? users = null)
    {
        ServerSettingsViewModel viewModel = new(
            workspace,
            server,
            users ?? Db.AppUsers,
            files ?? new FakeFilePickerService());

        await TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(viewModel.IsBusy),
            () => !viewModel.IsBusy);

        return viewModel;
    }
}
