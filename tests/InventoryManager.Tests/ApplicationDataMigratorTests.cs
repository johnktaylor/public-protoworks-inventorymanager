using InventoryManager.Core.Models;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Settings;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// One-time legacy Pantry Manager copy: path mapping, sidecars, settings, and
/// collision/no-op behavior.
/// </summary>
public sealed class ApplicationDataMigratorTests : DatabaseTest
{
    [Fact]
    public async Task LegacyOnly_MigratesTreeAndRenamesDefaultDatabaseAndSidecars()
    {
        string externalPath = Path.Combine(Db.Directory, "external.db");
        await CreateLegacyDataAsync(externalPath);

        await new ApplicationDataMigrator(LegacyRoot, NewRoot).MigrateAsync();

        Assert.True(File.Exists(Path.Combine(NewRoot, "inventory.db")));
        Assert.True(File.Exists(Path.Combine(NewRoot, "inventory.db-wal")));
        Assert.True(File.Exists(Path.Combine(NewRoot, "inventory.db-shm")));
        Assert.True(File.Exists(Path.Combine(NewRoot, "inventory.db-journal")));
        Assert.True(File.Exists(Path.Combine(NewRoot, "notes", "legacy.txt")));
        Assert.True(File.Exists(Path.Combine(LegacyRoot, "pantry.db")));
        Assert.True(File.Exists(Path.Combine(LegacyRoot, "settings.json")));

        JsonWorkspaceSettingsStore newStore = new(Path.Combine(NewRoot, "settings.json"));
        WorkspaceSettings settings = await newStore.LoadAsync();
        Assert.Equal(Path.Combine(NewRoot, "inventory.db"), settings.LastDatabasePath);
        Assert.Equal(
            [Path.Combine(NewRoot, "inventory.db"), externalPath],
            settings.RecentDatabases);
        Assert.Equal(ThemePreference.Dark, settings.Theme);
    }

    [Fact]
    public async Task EmptyNewRoot_IsFilled()
    {
        Directory.CreateDirectory(NewRoot);
        Directory.CreateDirectory(LegacyRoot);
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db"), "database");

        await new ApplicationDataMigrator(LegacyRoot, NewRoot).MigrateAsync();

        Assert.True(File.Exists(Path.Combine(NewRoot, "inventory.db")));
    }

    [Fact]
    public async Task NonEmptyNewRoot_IsNotTouched()
    {
        Directory.CreateDirectory(NewRoot);
        Directory.CreateDirectory(LegacyRoot);
        string marker = Path.Combine(NewRoot, "marker.txt");
        await File.WriteAllTextAsync(marker, "keep");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db"), "database");

        await new ApplicationDataMigrator(LegacyRoot, NewRoot).MigrateAsync();

        Assert.Equal("keep", await File.ReadAllTextAsync(marker));
        Assert.False(File.Exists(Path.Combine(NewRoot, "inventory.db")));
    }

    [Fact]
    public async Task MissingLegacyRoot_IsANoOp()
    {
        await new ApplicationDataMigrator(LegacyRoot, NewRoot).MigrateAsync();

        Assert.False(Directory.Exists(NewRoot));
    }

    [Fact]
    public async Task CorruptLegacySettings_AreCopiedWithoutCrashing()
    {
        Directory.CreateDirectory(LegacyRoot);
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db"), "database");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "settings.json"), "not json");

        await new ApplicationDataMigrator(LegacyRoot, NewRoot).MigrateAsync();

        Assert.Equal(
            "not json",
            await File.ReadAllTextAsync(Path.Combine(NewRoot, "settings.json")));
    }

    [Fact]
    public async Task ExistingDestinationFile_IsNotOverwritten()
    {
        Directory.CreateDirectory(NewRoot);
        Directory.CreateDirectory(LegacyRoot);
        string destination = Path.Combine(NewRoot, "inventory.db");
        await File.WriteAllTextAsync(destination, "target");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db"), "legacy");

        await new ApplicationDataMigrator(LegacyRoot, NewRoot).MigrateAsync();

        Assert.Equal("target", await File.ReadAllTextAsync(destination));
    }

    private string LegacyRoot => Path.Combine(Db.Directory, "legacy");

    private string NewRoot => Path.Combine(Db.Directory, "new");

    private async Task CreateLegacyDataAsync(string externalPath)
    {
        Directory.CreateDirectory(Path.Combine(LegacyRoot, "notes"));
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db"), "database");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db-wal"), "wal");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db-shm"), "shm");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "pantry.db-journal"), "journal");
        await File.WriteAllTextAsync(Path.Combine(LegacyRoot, "notes", "legacy.txt"), "notes");

        JsonWorkspaceSettingsStore legacyStore = new(Path.Combine(LegacyRoot, "settings.json"));
        await legacyStore.SaveAsync(new WorkspaceSettings(
            Path.Combine(LegacyRoot, "pantry.db"),
            [Path.Combine(LegacyRoot, "pantry.db"), externalPath],
            ThemePreference.Dark));
    }
}
