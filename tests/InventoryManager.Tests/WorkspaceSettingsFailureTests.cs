using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data.Settings;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// A missing settings file is a normal first run, but an existing corrupt or
/// unreadable file is reported and never silently overwritten.
/// </summary>
public sealed class WorkspaceSettingsFailureTests : DatabaseTest
{
    private const string CorruptJson = "{ not json";

    [Fact]
    public async Task Load_WhenTheFileIsMissing_ReturnsDefaultsAndStillAllowsWrites()
    {
        string path = Path.Combine(Db.Directory, "missing-settings.json");
        JsonWorkspaceSettingsStore store = new(path);

        Assert.Equal(WorkspaceSettings.Empty, await store.LoadAsync());

        await store.SaveThemeAsync(ThemePreference.Dark);

        Assert.Equal(ThemePreference.Dark, (await store.LoadAsync()).Theme);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Load_WhenTheFileIsCorrupt_ThrowsAndLeavesTheFileIntact()
    {
        string path = Path.Combine(Db.Directory, "corrupt-settings.json");
        await File.WriteAllTextAsync(path, CorruptJson);
        JsonWorkspaceSettingsStore store = new(path);

        await Assert.ThrowsAsync<WorkspaceSettingsException>(() => store.LoadAsync());

        Assert.Equal(CorruptJson, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task OpeningADatabase_WithCorruptSettings_DoesNotRewriteTheRecentList()
    {
        await File.WriteAllTextAsync(Db.SettingsPath, CorruptJson);

        // The database still opens; remembering it is refused because the file
        // must not be replaced while it is unreadable.
        await Db.Workspace.OpenAsync(Db.DatabasePath);

        Assert.Equal(CorruptJson, await File.ReadAllTextAsync(Db.SettingsPath));
        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => Db.Workspace.GetSettingsAsync());
    }

    [Fact]
    public async Task CorruptFile_RefusesEveryWriteUntilTheFileIsRemoved()
    {
        string path = Path.Combine(Db.Directory, "refuse-writes.json");
        await File.WriteAllTextAsync(path, CorruptJson);
        JsonWorkspaceSettingsStore store = new(path);
        await Assert.ThrowsAsync<WorkspaceSettingsException>(() => store.LoadAsync());

        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => store.SaveAsync(WorkspaceSettings.Empty));
        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => store.SaveThemeAsync(ThemePreference.Dark));
        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => store.SaveZoomAsync(1.2, 0.8));
        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => store.SaveServerAsync(new ServerSettings(Enabled: true)));
        Assert.Equal(CorruptJson, await File.ReadAllTextAsync(path));

        File.Delete(path);
        Assert.Equal(WorkspaceSettings.Empty, await store.LoadAsync());
        await store.SaveThemeAsync(ThemePreference.Light);
        Assert.Equal(ThemePreference.Light, (await store.LoadAsync()).Theme);
    }

    [Fact]
    public async Task CorruptFile_RefusesWritesUntilAFixedFileLoadsSuccessfully()
    {
        string path = Path.Combine(Db.Directory, "fixed-settings.json");
        await File.WriteAllTextAsync(path, CorruptJson);
        JsonWorkspaceSettingsStore store = new(path);
        await Assert.ThrowsAsync<WorkspaceSettingsException>(() => store.LoadAsync());
        await Assert.ThrowsAsync<WorkspaceSettingsException>(
            () => store.SaveThemeAsync(ThemePreference.Dark));

        await File.WriteAllTextAsync(path, """{"theme":"Dark"}""");
        Assert.Equal(ThemePreference.Dark, (await store.LoadAsync()).Theme);

        await store.SaveThemeAsync(ThemePreference.Light);
        Assert.Equal(ThemePreference.Light, (await store.LoadAsync()).Theme);
    }

    [Fact]
    public async Task UnreadableFile_ThrowsAndRefusesWritesUntilItCanBeRead()
    {
        if (!OperatingSystem.IsWindows())
        {
            // FileShare.None is enforced reliably by the Windows provider.
            return;
        }

        string path = Path.Combine(Db.Directory, "locked-settings.json");
        await File.WriteAllTextAsync(path, """{"theme":"Dark"}""");
        JsonWorkspaceSettingsStore store = new(path);

        await using (FileStream held = new(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None))
        {
            await Assert.ThrowsAsync<WorkspaceSettingsException>(() => store.LoadAsync());
            await Assert.ThrowsAsync<WorkspaceSettingsException>(
                () => store.SaveThemeAsync(ThemePreference.Light));
        }

        Assert.Equal(ThemePreference.Dark, (await store.LoadAsync()).Theme);
        await store.SaveThemeAsync(ThemePreference.Light);
        Assert.Equal(ThemePreference.Light, (await store.LoadAsync()).Theme);
    }
}
