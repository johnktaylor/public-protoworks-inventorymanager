using InventoryManager.Core.Models;
using InventoryManager.Data.Settings;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The server block in application settings: an older file without it loads the
/// documented defaults, and saving it never discards the database, theme, or
/// zoom settings next to it.
/// </summary>
public sealed class ServerSettingsPersistenceTests : DatabaseTest
{
    [Fact]
    public async Task Load_WhenTheSettingsFileHasNoServerBlock_UsesTheDocumentedDefaults()
    {
        string path = Path.Combine(Db.Directory, "no-server-settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "lastDatabasePath": "C:/data/inventory.db",
              "recentDatabases": ["C:/data/inventory.db"],
              "theme": "Dark",
              "treeZoom": 1.2,
              "detailZoom": 0.8
            }
            """);

        WorkspaceSettings settings = await new JsonWorkspaceSettingsStore(path).LoadAsync();

        Assert.Equal(ServerSettings.Default, settings.Server);
        Assert.False(settings.Server.Enabled);
        Assert.Equal(ServerSettings.LoopbackAddress, settings.Server.BindAddress);
        Assert.Equal(ServerSettings.DefaultPort, settings.Server.Port);
        Assert.False(settings.Server.UseHttps);
        Assert.Null(settings.Server.CertificatePath);
        Assert.Equal(ThemePreference.Dark, settings.Theme);
        Assert.Equal("C:/data/inventory.db", settings.LastDatabasePath);
    }

    [Fact]
    public async Task SaveServerAsync_PreservesTheLastDatabaseRecentThemeAndZoom()
    {
        string path = Path.Combine(Db.Directory, "preserve-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        WorkspaceSettings initial = new(
            "C:/data/inventory.db",
            ["C:/data/inventory.db", "C:/data/archive.db"],
            ThemePreference.Light,
            1.4,
            0.7);
        await store.SaveAsync(initial);

        await store.SaveServerAsync(new ServerSettings(
            Enabled: true,
            BindAddress: ServerSettings.AnyAddress,
            Port: 5190,
            UseHttps: true,
            CertificatePath: "C:/certs/server.pfx"));
        WorkspaceSettings loaded = await store.LoadAsync();

        Assert.Equal(initial.LastDatabasePath, loaded.LastDatabasePath);
        Assert.Equal(initial.RecentDatabases, loaded.RecentDatabases);
        Assert.Equal(initial.Theme, loaded.Theme);
        Assert.Equal(initial.TreeZoom, loaded.TreeZoom);
        Assert.Equal(initial.DetailZoom, loaded.DetailZoom);
        Assert.Equal(
            new ServerSettings(true, ServerSettings.AnyAddress, 5190, true, "C:/certs/server.pfx"),
            loaded.Server);
    }

    [Fact]
    public async Task SaveServerAsync_NormalizesInvalidValuesBeforeWriting()
    {
        string path = Path.Combine(Db.Directory, "normalize-settings.json");
        JsonWorkspaceSettingsStore store = new(path);

        await store.SaveServerAsync(new ServerSettings(true, "10.0.0.5", 0, false, "   "));
        WorkspaceSettings loaded = await store.LoadAsync();

        Assert.False(loaded.Server.UseHttps);
        Assert.Equal(ServerSettings.LoopbackAddress, loaded.Server.BindAddress);
        Assert.Equal(ServerSettings.DefaultPort, loaded.Server.Port);
        Assert.Null(loaded.Server.CertificatePath);
        Assert.True(loaded.Server.Enabled);
    }

    [Fact]
    public async Task SaveServerAsync_LeavesNoTemporaryFileBehind()
    {
        string path = Path.Combine(Db.Directory, "atomic-server-settings.json");
        JsonWorkspaceSettingsStore store = new(path);

        await store.SaveServerAsync(TestServerFactory.EnabledSettings(5191));

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public async Task SaveServerAsync_WhenTheTemporaryWriteFails_LeavesTheOriginalFileIntact()
    {
        string path = Path.Combine(Db.Directory, "atomic-failure-settings.json");
        JsonWorkspaceSettingsStore store = new(path);
        ServerSettings original = new(true, ServerSettings.AnyAddress, 5192, false, null);
        await store.SaveServerAsync(original);

        // A directory at the temporary path makes the write fail before the real
        // settings file is replaced.
        string temporaryPath = path + ".tmp";
        Directory.CreateDirectory(temporaryPath);

        await Assert.ThrowsAnyAsync<SystemException>(
            () => store.SaveServerAsync(ServerSettings.Default));

        WorkspaceSettings loaded = await store.LoadAsync();
        Assert.Equal(original, loaded.Server);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task RememberAsync_AfterSaveServer_KeepsTheServerBlock()
    {
        ServerSettings server = new(
            Enabled: true,
            BindAddress: ServerSettings.AnyAddress,
            Port: 5200,
            UseHttps: false,
            CertificatePath: null);
        await Db.Workspace.SaveServerAsync(server);

        // Opening a database runs the same read-modify-write path used when a
        // user switches databases.
        await Db.Workspace.OpenAsync(Db.DatabasePath);
        WorkspaceSettings loaded = await Db.Workspace.GetSettingsAsync();

        Assert.Equal(server, loaded.Server);
        Assert.Equal(Db.DatabasePath, loaded.LastDatabasePath);
        Assert.Contains(Db.DatabasePath, loaded.RecentDatabases);
    }

    [Fact]
    public async Task Load_WithAPartialServerBlock_UsesDefaultsForMissingMembers()
    {
        string path = Path.Combine(Db.Directory, "partial-server-settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "lastDatabasePath": "C:/data/inventory.db",
              "server": { "enabled": true, "port": 5200 }
            }
            """);

        WorkspaceSettings settings = await new JsonWorkspaceSettingsStore(path).LoadAsync();

        Assert.True(settings.Server.Enabled);
        Assert.Equal(5200, settings.Server.Port);
        Assert.Equal(ServerSettings.LoopbackAddress, settings.Server.BindAddress);
        Assert.False(settings.Server.UseHttps);
        Assert.Null(settings.Server.CertificatePath);
        Assert.Equal("C:/data/inventory.db", settings.LastDatabasePath);
    }

    [Fact]
    public async Task Load_WithAMalformedServerBlock_DoesNotDiscardTheRestOfTheFile()
    {
        string path = Path.Combine(Db.Directory, "malformed-server-settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "lastDatabasePath": "C:/data/inventory.db",
              "theme": "Dark",
              "server": "not-an-object"
            }
            """);

        WorkspaceSettings settings = await new JsonWorkspaceSettingsStore(path).LoadAsync();

        Assert.Equal(ServerSettings.Default, settings.Server);
        Assert.Equal("C:/data/inventory.db", settings.LastDatabasePath);
        Assert.Equal(ThemePreference.Dark, settings.Theme);
    }
}
