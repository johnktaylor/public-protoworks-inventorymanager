using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Services;
using InventoryManager.Data.Settings;
using InventoryManager.Data.Transfer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Tests.Support;

/// <summary>
/// A disposable inventory database in its own temporary directory. Creation goes
/// through <see cref="InventoryWorkspace"/> so migrations run (never
/// <c>EnsureCreated</c>) and the reserved scaffolding and built-in types are
/// seeded by the production seeder. Every instance owns a unique file, so tests
/// never share mutable state or touch the real user database.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly JsonWorkspaceSettingsStore _settingsStore;
    private readonly ImportExportOptions _transferOptions = new("test", ImportLimits.Default);
    private readonly IInventoryProfileCatalog _profileCatalog;

    private TestDatabase(
        string directory,
        string databasePath,
        TestTimeProvider clock,
        IInventoryProfileCatalog profileCatalog)
    {
        Directory = directory;
        DatabasePath = databasePath;
        Clock = clock;
        _profileCatalog = profileCatalog;
        Locator = new InventoryDatabaseLocator();
        Contexts = new InventoryDbContextFactory(Locator);
        _settingsStore = new JsonWorkspaceSettingsStore(Path.Combine(directory, "settings.json"));
        Initializer = new DatabaseInitializer(Contexts, Clock, _profileCatalog);
        Workspace = new InventoryWorkspace(Locator, _settingsStore, Initializer, Contexts);
    }

    public string Directory { get; }

    public string DatabasePath { get; }

    /// <summary>The application settings file that lives beside this test database.</summary>
    public string SettingsPath => Path.Combine(Directory, "settings.json");

    public TestTimeProvider Clock { get; }

    public InventoryDatabaseLocator Locator { get; }

    public IDbContextFactory<InventoryDbContext> Contexts { get; }

    public DatabaseInitializer Initializer { get; }

    public InventoryWorkspace Workspace { get; }

    public TreeQueryService Tree => new(Contexts);

    public InventoryService Inventory => new(Contexts, Clock);

    public InventoryTypeService Types => new(Contexts, _profileCatalog);

    public DatabaseProfileService Profiles => new(Contexts, Clock, _profileCatalog);

    public VirtualGroupingService VirtualGrouping => new(Contexts, Clock);

    public ItemSortService ItemSort => new(Contexts, Clock);

    public AppUserService AppUsers => new(Contexts, Clock);

    public ItemAttachmentService Attachments => new(Contexts, Clock);

    public InventoryReportService ReportService => new(Contexts, Clock);

    public MovementLogService MovementLog => new(Contexts);

    public DatabaseBackupService BackupService => new(Locator);

    public JsonLinesExportService Exporter => new(Contexts, Locator, Clock, _transferOptions);

    public InventoryImportService Importer => new(Contexts, Locator, Clock, _transferOptions, _profileCatalog);

    public InventoryImportService ImporterWithLimits(ImportLimits limits) =>
        new(Contexts, Locator, Clock, _transferOptions with { Limits = limits }, _profileCatalog);

    public static TestDatabase Create(
        TestTimeProvider? clock = null,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "inventorymanager-tests",
            Guid.NewGuid().ToString("N"));

        return new TestDatabase(
            directory,
            Path.Combine(directory, "inventory.db"),
            clock ?? new TestTimeProvider(),
            profileCatalog ?? InventoryProfileCatalog.BuiltIn);
    }

    /// <summary>Creates a database file, applies migrations, and seeds it.</summary>
    public static async Task<TestDatabase> CreateAsync(TestTimeProvider? clock = null)
    {
        TestDatabase database = Create(clock);
        await database.Workspace.CreateAsync(database.DatabasePath);
        return database;
    }

    /// <summary>
    /// Creates a database file with an explicit default profile key and optional
    /// profile catalog, applies migrations, and seeds it.
    /// </summary>
    public static async Task<TestDatabase> CreateWithProfileAsync(
        string? defaultProfileKey,
        TestTimeProvider? clock = null,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        TestDatabase database = Create(clock, profileCatalog);
        await database.Workspace.CreateAsync(database.DatabasePath, defaultProfileKey);
        return database;
    }

    /// <summary>Creates an additional, fully independent inventory database.</summary>
    public static async Task<TestDatabase> CreateSeparateAsync(TestTimeProvider? clock = null) =>
        await CreateAsync(clock);

    public Task<InventoryDbContext> CreateContextAsync() => Contexts.CreateDbContextAsync();

    public Task<Guid> AddContainerAsync(
        string name,
        Guid? parentId = null,
        Guid? typeId = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null) =>
        Inventory.CreateContainerAsync(new CreateContainerRequest(
            name,
            typeId ?? TestInventory.BoxContainerTypeId,
            parentId,
            fieldValues ?? []));

    public Task<Guid> AddItemAsync(
        string name,
        Guid? containerId = null,
        Guid? typeId = null,
        double quantity = 1,
        DateOnly? expiryDate = null,
        DateOnly? maintenanceDate = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        double minimumQuantity = 0) =>
        Inventory.CreateItemAsync(new CreateItemRequest(
            name,
            typeId ?? TestInventory.CannedFoodTypeId,
            containerId,
            quantity,
            expiryDate,
            maintenanceDate,
            fieldValues ?? [],
            MinimumQuantity: minimumQuantity));

    public async Task<int> CountContainersAsync()
    {
        await using InventoryDbContext context = await CreateContextAsync();
        return await context.Containers.CountAsync();
    }

    public async Task<int> CountItemsAsync()
    {
        await using InventoryDbContext context = await CreateContextAsync();
        return await context.Items.CountAsync();
    }

    public async Task<NodeDetails> GetNodeAsync(Guid nodeId) =>
        await Tree.GetNodeAsync(nodeId)
        ?? throw new InvalidOperationException($"The node '{nodeId}' was not found.");

    public async Task<Guid?> GetParentOfContainerAsync(Guid containerId)
    {
        await using InventoryDbContext context = await CreateContextAsync();
        return await context.Containers
            .AsNoTracking()
            .Where(container => container.Id == containerId)
            .Select(container => container.ParentContainerId)
            .SingleAsync();
    }

    public async Task<Guid?> GetContainerOfItemAsync(Guid itemId)
    {
        await using InventoryDbContext context = await CreateContextAsync();
        return await context.Items
            .AsNoTracking()
            .Where(item => item.Id == itemId)
            .Select(item => (Guid?)item.ContainerId)
            .SingleAsync();
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using InventoryDbContext context = await CreateContextAsync();
        await context.Database.ExecuteSqlRawAsync(sql);
    }

    public async Task ExecuteSqlInterpolatedAsync(FormattableString sql)
    {
        await using InventoryDbContext context = await CreateContextAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(sql);
    }

    /// <summary>
    /// Writes an invalid state through a connection that temporarily disables
    /// check constraints. Only tests that verify startup verification of a
    /// legacy/corrupt database should use this.
    /// </summary>
    public async Task ExecuteSqlIgnoringChecksAsync(FormattableString sql)
    {
        await using InventoryDbContext context = await CreateContextAsync();
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;");

        try
        {
            await context.Database.ExecuteSqlInterpolatedAsync(sql);
        }
        finally
        {
            await context.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Workspace.CloseAsync();
        SqliteTestPools.ClearPool(DatabasePath);

        try
        {
            if (System.IO.Directory.Exists(Directory))
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp directory is not a test failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: the database itself is already closed.
        }
    }
}

/// <summary>Ids and field values of the seeded catalogue, plus small helpers.</summary>
public static class TestInventory
{
    public static Guid CannedFoodTypeId { get; } = ItemTypeId("Canned Food");

    public static Guid DryGoodsTypeId { get; } = ItemTypeId("Dry Goods");

    public static Guid LightingTypeId { get; } = ItemTypeId("Lighting");

    public static Guid BoxContainerTypeId { get; } = ContainerTypeId("Box");

    public static Guid ShelfContainerTypeId { get; } = ContainerTypeId("Shelf");

    public static Guid BrandFieldId { get; } = ItemFieldId("Canned Food", "Brand");

    public static Guid NetWeightFieldId { get; } = ItemFieldId("Canned Food", "Net weight (kg)");

    public static Guid NotesFieldId { get; } = ItemFieldId("Canned Food", "Notes");

    public static Guid DryGoodsBrandFieldId { get; } = ItemFieldId("Dry Goods", "Brand");

    public static Guid LightingModelFieldId { get; } = ItemFieldId("Lighting", "Model");

    public static Guid BoxLabelFieldId { get; } = ContainerFieldId("Box", "Label");

    public static Guid BoxVolumeFieldId { get; } = ContainerFieldId("Box", "Internal volume (l)");

    public static Guid ShelfLabelFieldId { get; } = ContainerFieldId("Shelf", "Label");

    public static FieldValueInput Text(Guid definitionId, string value) => new(definitionId, null, value);

    public static FieldValueInput Number(Guid definitionId, double value) => new(definitionId, value, null);

    public static Guid ItemTypeId(string name) =>
        BuiltInTypes.ItemTypes.Single(type => type.Name == name).Id;

    public static Guid ContainerTypeId(string name) =>
        BuiltInTypes.ContainerTypes.Single(type => type.Name == name).Id;

    public static Guid ItemFieldId(string typeName, string fieldName) =>
        BuiltInTypes.ItemTypes
            .Single(type => type.Name == typeName)
            .Fields.Single(field => field.Name == fieldName)
            .Id;

    public static Guid ContainerFieldId(string typeName, string fieldName) =>
        BuiltInTypes.ContainerTypes
            .Single(type => type.Name == typeName)
            .Fields.Single(field => field.Name == fieldName)
            .Id;
}
