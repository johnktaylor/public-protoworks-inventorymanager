using InventoryManager.Core.Domain;
using InventoryManager.Data;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Services;
using InventoryManager.Data.Settings;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// A single smoke test proving that creating a database applies the migration,
/// seeds the reserved scaffolding, and that lazy tree queries see it.
/// The full behavioural suite is owned by the test-manager role.
/// </summary>
public sealed class DatabaseSmokeTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "inventorymanager-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreateAsync_SeedsRootWithMainContainerAndUnallocated()
    {
        InventoryDatabaseLocator locator = new();
        IDbContextFactory<InventoryDbContext> contextFactory = new InventoryDbContextFactory(locator);
        JsonWorkspaceSettingsStore settingsStore =
            new(Path.Combine(_directory, "settings.json"));
        InventoryWorkspace workspace = new(
            locator,
            settingsStore,
            new DatabaseInitializer(contextFactory, TimeProvider.System),
            contextFactory);

        string databasePath = Path.Combine(_directory, "inventory.db");
        await workspace.CreateAsync(databasePath);

        try
        {
            Assert.Equal(databasePath, workspace.CurrentDatabasePath);

            TreeQueryService tree = new(contextFactory);
            IReadOnlyList<Core.Models.NodeSummary> rootChildren =
                await tree.GetChildrenAsync(ReservedContainers.RootId);

            Assert.Equal(2, rootChildren.Count);
            Assert.Contains(rootChildren, child => child.Id == ReservedContainers.MainId);
            Assert.Contains(rootChildren, child => child.Id == ReservedContainers.UnallocatedId);

            await using InventoryDbContext context = await contextFactory.CreateDbContextAsync();
            Assert.Equal(BuiltInTypes.ItemTypes.Count, await context.ItemTypes.CountAsync());
            Assert.Equal(BuiltInTypes.ContainerTypes.Count + 2, await context.ContainerTypes.CountAsync());

            Core.Models.NodeDetails? root = await tree.GetNodeAsync(ReservedContainers.RootId);
            Assert.NotNull(root);
            Assert.Equal(2, root!.ChildCount);
            Assert.True(root.IsSystem);
        }
        finally
        {
            await workspace.CloseAsync();
        }
    }

    public void Dispose()
    {
        SqliteTestPools.ClearPool(Path.Combine(_directory, "inventory.db"));

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
