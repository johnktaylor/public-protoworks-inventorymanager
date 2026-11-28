using System.Net;
using System.Net.Sockets;
using InventoryManager.Core.Models;
using InventoryManager.Data.Settings;
using InventoryManager.Server;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The embedded server lifecycle: it starts only when it has a database and a
/// user, reports a clear failure instead of throwing, and start/stop are
/// idempotent. These tests use a real Kestrel instance on a loopback port.
/// </summary>
[Collection("Server tests")]
public sealed class InventoryWebServerTests : DatabaseTest
{
    [Fact]
    public async Task ApplyAsync_WhenDisabled_ReturnsStoppedWithoutStarting()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerStatus status = await server.ApplyAsync(ServerSettings.Default);

            Assert.False(status.IsRunning);
            Assert.Empty(status.Urls);
            Assert.Null(status.LastError);
            Assert.False(server.Status.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WithoutAnOpenDatabase_ReturnsAClearError()
    {
        StubWorkspace workspace = new(currentDatabasePath: null);
        InventoryWebServer server = TestServerFactory.Create(
            Db,
            Clock,
            workspace: workspace);
        try
        {
            ServerStatus status = await server.ApplyAsync(
                TestServerFactory.EnabledSettings(FreePort.Reserve()));

            Assert.False(status.IsRunning);
            Assert.Contains("Open an inventory database", status.LastError);
            Assert.Null(status.DatabasePath);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WithNoUsers_ReturnsAClearError()
    {
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerStatus status = await server.ApplyAsync(
                TestServerFactory.EnabledSettings(FreePort.Reserve()));

            Assert.False(status.IsRunning);
            Assert.Contains("Add at least one user", status.LastError);
            Assert.Equal(Db.DatabasePath, status.DatabasePath);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WhenHttpsHasNoCertificate_ReturnsAClearError()
    {
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerStatus status = await server.ApplyAsync(new ServerSettings(
                Enabled: true,
                BindAddress: ServerSettings.LoopbackAddress,
                Port: FreePort.Reserve(),
                UseHttps: true,
                CertificatePath: null));

            Assert.False(status.IsRunning);
            Assert.Contains("PFX certificate", status.LastError);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WhenTheCertificateFileIsMissing_ReturnsAClearError()
    {
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerStatus status = await server.ApplyAsync(new ServerSettings(
                Enabled: true,
                BindAddress: ServerSettings.LoopbackAddress,
                Port: FreePort.Reserve(),
                UseHttps: true,
                CertificatePath: Path.Combine(Db.Directory, "missing.pfx")));

            Assert.False(status.IsRunning);
            Assert.Contains("certificate file was not found", status.LastError);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WhenThePortIsInUse_ReportsAnErrorInsteadOfThrowing()
    {
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        using TcpListener occupied = new(IPAddress.Loopback, 0);
        occupied.Start();
        int port = ((IPEndPoint)occupied.LocalEndpoint).Port;

        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerStatus status = await server.ApplyAsync(
                TestServerFactory.EnabledSettings(port));

            Assert.False(status.IsRunning);
            Assert.NotNull(status.LastError);
            Assert.Equal(Db.DatabasePath, status.DatabasePath);
        }
        finally
        {
            occupied.Stop();
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task StartAndStop_AreIdempotent_AndReportTheListeningUrls()
    {
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        int port = FreePort.Reserve();
        ServerSettings settings = TestServerFactory.EnabledSettings(port);
        InventoryWebServer server = TestServerFactory.Create(Db, Clock);
        try
        {
            ServerStatus started = await server.ApplyAsync(settings);

            Assert.True(started.IsRunning);
            Assert.NotEmpty(started.Urls);
            Assert.All(started.Urls, url => Assert.Contains(port.ToString(), url));
            Assert.Null(started.LastError);

            ServerStatus startedAgain = await server.ApplyAsync(settings);
            Assert.True(startedAgain.IsRunning);
            Assert.Equal(started.Urls, startedAgain.Urls);

            ServerStatus stopped = await server.StopAsync();
            Assert.False(stopped.IsRunning);
            Assert.Empty(stopped.Urls);
            Assert.Null(stopped.LastError);

            ServerStatus stoppedAgain = await server.StopAsync();
            Assert.False(stoppedAgain.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task StartIfEnabledAsync_WhenTheSettingsCannotBeRead_ReportsAnErrorInsteadOfDisabled()
    {
        SwitchableSettingsStore store = new()
        {
            LoadFailure = new IOException("The settings file is locked."),
        };
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, settingsStore: store);
        try
        {
            ServerStatus status = await server.StartIfEnabledAsync();

            Assert.False(status.IsRunning);
            Assert.NotNull(status.LastError);
            Assert.Contains("settings could not be read", status.LastError);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task StartIfEnabledAsync_WhenSettingsBecomeUnreadable_LeavesARunningServerRunning()
    {
        SwitchableSettingsStore store = new();
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, settingsStore: store);
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        try
        {
            ServerStatus started = await server.ApplyAsync(
                TestServerFactory.EnabledSettings(FreePort.Reserve()));
            Assert.True(started.IsRunning);

            store.LoadFailure = new IOException("The settings file is locked.");
            ServerStatus status = await server.StartIfEnabledAsync();

            Assert.True(status.IsRunning);
            Assert.NotNull(status.LastError);
            Assert.Contains("settings could not be read", status.LastError);
            Assert.Equal(started.Urls, status.Urls);
            Assert.Equal(Db.DatabasePath, status.DatabasePath);
            Assert.Equal(started.Settings, status.Settings);

            store.Settings = WorkspaceSettings.Empty with { Server = started.Settings! };
            store.LoadFailure = null;
            ServerStatus healthy = await server.StartIfEnabledAsync();

            Assert.True(healthy.IsRunning);
            Assert.Null(healthy.LastError);
            Assert.Equal(started.Settings, healthy.Settings);
            Assert.Equal(started.Urls, healthy.Urls);
        }
        finally
        {
            store.LoadFailure = null;
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WithMatchingHealthySettings_ClearsAStaleWarning()
    {
        SwitchableSettingsStore store = new();
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, settingsStore: store);
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        try
        {
            ServerStatus started = await server.ApplyAsync(
                TestServerFactory.EnabledSettings(FreePort.Reserve()));
            Assert.True(started.IsRunning);
            Assert.NotNull(started.Settings);

            store.LoadFailure = new IOException("The settings file is locked.");
            ServerStatus warning = await server.StartIfEnabledAsync();
            Assert.True(warning.IsRunning);
            Assert.NotNull(warning.LastError);

            ServerStatus healthy = await server.ApplyAsync(started.Settings!);

            Assert.True(healthy.IsRunning);
            Assert.Null(healthy.LastError);
            Assert.Equal(started.Settings, healthy.Settings);
            Assert.Equal(started.Urls, healthy.Urls);
        }
        finally
        {
            store.LoadFailure = null;
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ApplyAsync_WhenTheUserTableCannotBeRead_ReportsAUserReadError()
    {
        string notADatabase = Path.Combine(Db.Directory, "not-an-inventory-db");
        await File.WriteAllBytesAsync(notADatabase, "this is not sqlite"u8.ToArray());
        StubWorkspace workspace = new(notADatabase);
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, workspace: workspace);
        try
        {
            ServerStatus status = await server.ApplyAsync(
                TestServerFactory.EnabledSettings(FreePort.Reserve()));

            Assert.False(status.IsRunning);
            Assert.NotNull(status.LastError);
            Assert.Contains("users could not be read", status.LastError);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task StartIfEnabledAsync_AppliesThePersistedSettings()
    {
        await Db.AppUsers.CreateAsync("alice", "correct horse battery");
        JsonWorkspaceSettingsStore store = new(Db.SettingsPath);
        await store.SaveServerAsync(TestServerFactory.EnabledSettings(FreePort.Reserve()));
        InventoryWebServer server = TestServerFactory.Create(Db, Clock, settingsStore: store);
        try
        {
            ServerStatus started = await server.StartIfEnabledAsync();
            Assert.True(started.IsRunning);

            await store.SaveServerAsync(ServerSettings.Default);
            ServerStatus stopped = await server.StartIfEnabledAsync();
            Assert.False(stopped.IsRunning);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }
}
