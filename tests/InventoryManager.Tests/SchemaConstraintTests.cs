using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The migrations are the schema. These tests write through a real context to
/// prove SQLite itself enforces the invariants the service also checks: a node
/// cannot parent itself, a field value must have exactly one shape, and one
/// owner may hold at most one value per field definition.
/// </summary>
public sealed class SchemaConstraintTests : DatabaseTest
{
    [Fact]
    public async Task Database_RejectsASelfParentedContainer()
    {
        Guid containerId = Guid.NewGuid();
        DateTimeOffset now = Clock.GetUtcNow();

        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.Containers.Add(new Container
        {
            Id = containerId,
            Name = "Loop",
            ContainerTypeId = TestInventory.BoxContainerTypeId,
            ParentContainerId = containerId,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsAnUndefinedItemKind()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ItemTypes.Add(new ItemType
        {
            Id = Guid.NewGuid(),
            Name = "Bad kind",
            Kind = (ItemKind)99,
            IsBuiltIn = false,
            DisplayOrder = 99,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsAnUndefinedFieldType()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ItemFieldDefinitions.Add(new ItemFieldDefinition
        {
            Id = Guid.NewGuid(),
            ItemTypeId = TestInventory.CannedFoodTypeId,
            Name = "Bad type",
            FieldType = (FieldType)99,
            DisplayOrder = 99,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsDuplicateItemTypeNamesCaseInsensitively()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ItemTypes.Add(new ItemType
        {
            Id = Guid.NewGuid(),
            Name = "canned food",
            Kind = ItemKind.Food,
            IsBuiltIn = false,
            DisplayOrder = 99,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsDuplicateContainerTypeNamesCaseInsensitively()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ContainerTypes.Add(new ContainerType
        {
            Id = Guid.NewGuid(),
            Name = "box",
            IsBuiltIn = false,
            IsSystem = false,
            DisplayOrder = 99,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsAFieldValueWithBothNumberAndText()
    {
        Guid containerId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ContainerFieldValues.Add(new ContainerFieldValue
        {
            Id = Guid.NewGuid(),
            ContainerId = containerId,
            FieldDefinitionId = TestInventory.BoxLabelFieldId,
            NumberValue = 5,
            TextValue = "five",
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsTwoValuesForTheSameOwnerAndFieldDefinition()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ItemFieldValues.Add(new ItemFieldValue
        {
            Id = Guid.NewGuid(),
            ItemId = itemId,
            FieldDefinitionId = TestInventory.BrandFieldId,
            TextValue = "Other",
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsAParentlessContainerOtherThanRoot()
    {
        DateTimeOffset now = Clock.GetUtcNow();

        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.Containers.Add(new Container
        {
            Id = Guid.NewGuid(),
            Name = "Orphan",
            ContainerTypeId = TestInventory.BoxContainerTypeId,
            ParentContainerId = null,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsRootWithAParent()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        Container root = await context.Containers.SingleAsync(container => container.Id == ReservedContainers.RootId);
        root.ParentContainerId = ReservedContainers.MainId;

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsAnItemStoredInRoot()
    {
        DateTimeOffset now = Clock.GetUtcNow();

        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.Items.Add(new Item
        {
            Id = Guid.NewGuid(),
            Name = "In root",
            ItemTypeId = TestInventory.CannedFoodTypeId,
            ContainerId = ReservedContainers.RootId,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(1_000_000_000_001d)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task Database_RejectsAnImplausibleMinimumQuantity(double minimumQuantity)
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE Items SET MinimumQuantity = {minimumQuantity} WHERE Id = {itemId};"));

        Assert.Contains("CK_Items_MinimumQuantity", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsANaNMinimumQuantity()
    {
        // SQLite has no NaN storage class, so Microsoft.Data.Sqlite refuses to bind
        // NaN and the CHECK constraint never sees the value. Either way a NaN
        // minimum cannot be persisted.
        Guid itemId = await Db.AddItemAsync("Beans");

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE Items SET MinimumQuantity = {double.NaN} WHERE Id = {itemId};"));

        Assert.Contains("Cannot store 'NaN' values", exception.Message);
        Assert.Equal(0, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Fact]
    public async Task Database_RejectsATextMinimumQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE Items SET MinimumQuantity = {"abc"} WHERE Id = {itemId};"));

        Assert.Contains("CK_Items_MinimumQuantity", exception.Message);
    }

    [Fact]
    public async Task Database_AcceptsZeroAndTheMaximumMinimumQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE Items SET MinimumQuantity = 0 WHERE Id = {itemId};");
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE Items SET MinimumQuantity = {NumericRules.MaxQuantity} WHERE Id = {itemId};");

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal(NumericRules.MaxQuantity, details.MinimumQuantity);
    }

    [Fact]
    public async Task Database_DefaultsANewItemsMinimumQuantityToZero()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Item item = await context.Items.SingleAsync(candidate => candidate.Id == itemId);
        Assert.Equal(0, item.MinimumQuantity);
    }

    [Fact]
    public async Task Database_RejectsAttachmentPayloadForAnItemStoredInRoot()
    {
        Guid rootItemId = await InsertRootItemAsync("Root attachment", BuiltInTypes.AttachmentItemTypeId);
        byte[] bytes = [1, 2, 3];

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemAttachments
                    (ItemId, FileName, ContentType, Length, Sha256, Content, CreatedAt)
                VALUES
                    ({rootItemId}, 'root.bin', NULL, {bytes.Length}, {ItemContentRules.ComputeSha256(bytes)},
                     {bytes}, {Clock.GetUtcNow()});
                """));

        Assert.Contains("Root container", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsMovingAnAttachmentPayloadToAnItemStoredInRoot()
    {
        Guid containerId = await Db.AddContainerAsync("Valid attachment box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "valid.bin", null, new MemoryStream([1, 2, 3]));
        Guid rootItemId = await InsertRootItemAsync("Root attachment", BuiltInTypes.AttachmentItemTypeId);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE ItemAttachments SET ItemId = {rootItemId} WHERE ItemId = {added.Id};"));

        Assert.Contains("Root container", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsNotePayloadForAnItemStoredInRoot()
    {
        Guid rootItemId = await InsertRootItemAsync("Root note", BuiltInTypes.NoteItemTypeId);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemNotes (ItemId, Text, CreatedAt, UpdatedAt)
                VALUES ({rootItemId}, 'root note', {Clock.GetUtcNow()}, {Clock.GetUtcNow()});
                """));

        Assert.Contains("Root container", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsMovingANotePayloadToAnItemStoredInRoot()
    {
        Guid containerId = await Db.AddContainerAsync("Valid note box", ReservedContainers.MainId);
        Guid noteItemId = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Valid note",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: "valid note"));
        Guid rootItemId = await InsertRootItemAsync("Root note", BuiltInTypes.NoteItemTypeId);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE ItemNotes SET ItemId = {rootItemId} WHERE ItemId = {noteItemId};"));

        Assert.Contains("Root container", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsListEntryPayloadForAnItemStoredInRoot()
    {
        Guid rootItemId = await InsertRootItemAsync("Root list", BuiltInTypes.ListItemTypeId);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemListEntries
                    (Id, ItemId, Text, IsChecked, DisplayOrder, CreatedAt, UpdatedAt)
                VALUES
                    ({Guid.NewGuid()}, {rootItemId}, 'root entry', 0, 0, {Clock.GetUtcNow()}, {Clock.GetUtcNow()});
                """));

        Assert.Contains("Root container", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsMovingAListEntryPayloadToAnItemStoredInRoot()
    {
        Guid containerId = await Db.AddContainerAsync("Valid list box", ReservedContainers.MainId);
        Guid listItemId = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Valid list",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries: [new ItemListEntryInput(null, "valid entry", false)]));
        Guid rootItemId = await InsertRootItemAsync("Root list", BuiltInTypes.ListItemTypeId);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE ItemListEntries SET ItemId = {rootItemId} WHERE ItemId = {listItemId};"));

        Assert.Contains("Root container", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsMainContainerOutsideRoot()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        Container main = await context.Containers.SingleAsync(
            container => container.Id == ReservedContainers.MainId);
        main.ParentContainerId = ReservedContainers.UnallocatedId;

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsRootUsingANonReservedContainerType()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        Container root = await context.Containers.SingleAsync(
            container => container.Id == ReservedContainers.RootId);
        root.ContainerTypeId = TestInventory.BoxContainerTypeId;

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsUnallocatedUsingANonReservedContainerType()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        Container unallocated = await context.Containers.SingleAsync(
            container => container.Id == ReservedContainers.UnallocatedId);
        unallocated.ContainerTypeId = TestInventory.BoxContainerTypeId;

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsFieldValuesOnSystemContainers()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ContainerFieldValues.Add(new ContainerFieldValue
        {
            Id = Guid.NewGuid(),
            ContainerId = ReservedContainers.UnallocatedId,
            FieldDefinitionId = TestInventory.BoxLabelFieldId,
            TextValue = "illegal",
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsFieldDefinitionsOnReservedSystemTypes()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.ContainerFieldDefinitions.Add(new ContainerFieldDefinition
        {
            Id = Guid.NewGuid(),
            ContainerTypeId = ReservedContainerTypes.RootId,
            Name = "Illegal",
            FieldType = FieldType.String,
            DisplayOrder = 0,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsAnItemWithoutARealContainer()
    {
        DateTimeOffset now = Clock.GetUtcNow();

        await using InventoryDbContext context = await Db.CreateContextAsync();
        context.Items.Add(new Item
        {
            Id = Guid.NewGuid(),
            Name = "Orphan",
            ItemTypeId = TestInventory.CannedFoodTypeId,
            ContainerId = Guid.NewGuid(),
            CreatedAt = now,
            UpdatedAt = now,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_RejectsUpdatingAMovementLogEntry()
    {
        await CreateMovementLogEntryAsync();

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlAsync(
                "UPDATE MovementLogEntries SET NodeName = 'Tampered' WHERE Sequence = 1;"));

        Assert.Contains(
            "The movement log is append-only: entries cannot be updated.",
            exception.Message);
    }

    [Fact]
    public async Task Database_RejectsDeletingAMovementLogEntry()
    {
        await CreateMovementLogEntryAsync();

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlAsync("DELETE FROM MovementLogEntries;"));

        Assert.Contains(
            "The movement log is append-only: entries cannot be deleted.",
            exception.Message);
    }

    [Fact]
    public async Task Database_RejectsReplacingAMovementLogEntry()
    {
        await CreateMovementLogEntryAsync();
        string originalName = await MovementLogNodeNameAsync();

        string nodeId = Guid.NewGuid().ToString().ToUpperInvariant();
        string hash = new('a', MovementLogChain.HashLength);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT OR REPLACE INTO MovementLogEntries
                    (Sequence, NodeId, NodeKind, NodeName, FromContainerId, FromContainerName,
                     ToContainerId, ToContainerName, MovedAt, PreviousHash, Hash)
                VALUES
                    (1, {nodeId}, 'Item', 'replaced', {nodeId}, 'Home',
                     {nodeId}, 'Unallocated', '2026-10-29T12:00:00.0000000+00:00', {hash}, {hash});
                """));

        Assert.Contains(
            "The movement log is append-only: entries cannot be replaced.",
            exception.Message);
        Assert.Equal(originalName, await MovementLogNodeNameAsync());
    }

    /// <summary>Moves one item so the append-only table holds a genuine row.</summary>
    private async Task CreateMovementLogEntryAsync()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await Db.Inventory.MoveItemAsync(item, ReservedContainers.MainId);
    }

    private async Task<string> MovementLogNodeNameAsync()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        return await context.MovementLogEntries
            .AsNoTracking()
            .Where(entry => entry.Sequence == 1)
            .Select(entry => entry.NodeName)
            .SingleAsync();
    }

    /// <summary>
    /// Writes an Items row directly into Root while bypassing the check
    /// constraint. The payload triggers read the owning item's container, so the
    /// tests below need this corrupt state to prove the triggers fire.
    /// </summary>
    private async Task<Guid> InsertRootItemAsync(string name, Guid itemTypeId)
    {
        Guid itemId = Guid.NewGuid();
        DateTimeOffset now = Clock.GetUtcNow();

        await Db.ExecuteSqlIgnoringChecksAsync($"""
            INSERT INTO Items
                (Id, Name, ItemTypeId, ContainerId, Quantity, ExpiryDate, MaintenanceDate, CreatedAt, UpdatedAt)
            VALUES
                ({itemId}, {name}, {itemTypeId}, {ReservedContainers.RootId},
                 1, NULL, NULL, {now}, {now});
            """);

        return itemId;
    }

    [Fact]
    public async Task ConsumptionLogEntries_HasTheExpectedColumnsIndexesAndNoForeignKeys()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();

        string tableSql = await ScalarAsync(
            context,
            "SELECT sql AS \"Value\" FROM sqlite_master " +
            "WHERE type = 'table' AND name = 'ConsumptionLogEntries'");

        foreach (string column in new[]
                 {
                     "Id", "ItemId", "ItemName", "TypeName", "ContainerId",
                     "ContainerName", "Quantity", "ConsumedAt",
                 })
        {
            Assert.Contains($"\"{column}\"", tableSql, StringComparison.Ordinal);
        }

        Assert.Contains("CK_ConsumptionLogEntries_Quantity", tableSql, StringComparison.Ordinal);
        Assert.Contains("typeof(\"Quantity\") IN ('integer', 'real')", tableSql, StringComparison.Ordinal);
        Assert.Contains("\"Quantity\" > 0", tableSql, StringComparison.Ordinal);
        Assert.Contains("\"Quantity\" <= 1000000000000", tableSql, StringComparison.Ordinal);

        // The log snapshots names and must outlive the item and container it
        // describes, so nothing in the row may be a foreign key.
        Assert.DoesNotContain("FOREIGN KEY", tableSql, StringComparison.OrdinalIgnoreCase);

        List<string> indexNames = await context.Database
            .SqlQueryRaw<string>(
                "SELECT name AS \"Value\" FROM sqlite_master " +
                "WHERE type = 'index' AND tbl_name = 'ConsumptionLogEntries'")
            .ToListAsync();

        Assert.Contains("IX_ConsumptionLogEntries_ConsumedAt", indexNames);
        Assert.Contains("IX_ConsumptionLogEntries_ItemId", indexNames);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    public async Task Database_RejectsAConsumptionLogEntryWithANonPositiveQuantity(double quantity)
    {
        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ConsumptionLogEntries
                    (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
                VALUES
                    ({Guid.NewGuid()}, {"Ghost"}, {"Canned Food"}, {Guid.NewGuid()}, {"Nowhere"},
                     {quantity}, {Clock.GetUtcNow()});
                """));

        Assert.Contains("CK_ConsumptionLogEntries_Quantity", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsAConsumptionLogEntryWithAPositiveInfiniteQuantity()
    {
        // A plain "Quantity" > 0 check accepts positive infinity, so the upper
        // bound is what rejects it.
        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ConsumptionLogEntries
                    (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
                VALUES
                    ({Guid.NewGuid()}, {"Ghost"}, {"Canned Food"}, {Guid.NewGuid()}, {"Nowhere"},
                     {double.PositiveInfinity}, {Clock.GetUtcNow()});
                """));

        Assert.Contains("CK_ConsumptionLogEntries_Quantity", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsAConsumptionLogEntryWithATextQuantity()
    {
        // SQLite orders text above every number, so "abc" > 0 is true; the
        // storage-class test is what rejects it. "abc" is not a well-formed
        // number, so REAL affinity leaves it stored as text.
        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ConsumptionLogEntries
                    (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
                VALUES
                    ({Guid.NewGuid()}, {"Ghost"}, {"Canned Food"}, {Guid.NewGuid()}, {"Nowhere"},
                     {"abc"}, {Clock.GetUtcNow()});
                """));

        Assert.Contains("CK_ConsumptionLogEntries_Quantity", exception.Message);
    }

    [Fact]
    public async Task ConsumptionLogEntry_AtTheMaximumQuantity_Inserts()
    {
        // The upper bound is inclusive, so the largest plausible quantity is a
        // legal row and the stronger check does not reject ordinary inserts.
        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ConsumptionLogEntries
                (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
            VALUES
                ({Guid.NewGuid()}, {"Bulk rice"}, {"Dry Goods"}, {Guid.NewGuid()}, {"Pantry"},
                 {NumericRules.MaxQuantity}, {Clock.GetUtcNow()});
            """);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        ConsumptionLogEntry entry = await context.ConsumptionLogEntries.SingleAsync();
        Assert.Equal(NumericRules.MaxQuantity, entry.Quantity);
    }

    [Fact]
    public async Task ConsumptionLogEntry_CanReferenceANonexistentItemAndContainer()
    {
        // No foreign key means the row stays readable after the item and its
        // container are gone; the names are the snapshot that makes it readable.
        Guid ghostItemId = Guid.NewGuid();
        Guid ghostContainerId = Guid.NewGuid();

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ConsumptionLogEntries
                (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
            VALUES
                ({ghostItemId}, {"Ghost beans"}, {"Canned Food"}, {ghostContainerId}, {"Ghost pantry"},
                 {2.5}, {Clock.GetUtcNow()});
            """);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        ConsumptionLogEntry entry = await context.ConsumptionLogEntries.AsNoTracking().SingleAsync();
        Assert.Equal(ghostItemId, entry.ItemId);
        Assert.Equal("Ghost beans", entry.ItemName);
        Assert.Equal(ghostContainerId, entry.ContainerId);
        Assert.Equal("Ghost pantry", entry.ContainerName);
        Assert.Equal(2.5, entry.Quantity);
    }

    [Fact]
    public async Task InitialCreate_InstallsAllNineContentAndMovementLogTriggers()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        List<string> triggers = await context.Database
            .SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'trigger' ORDER BY name;")
            .ToListAsync();

        Assert.Equal(
            [
                "TR_ItemAttachments_MoveNotInRoot",
                "TR_ItemAttachments_NotInRoot",
                "TR_ItemListEntries_MoveNotInRoot",
                "TR_ItemListEntries_NotInRoot",
                "TR_ItemNotes_MoveNotInRoot",
                "TR_ItemNotes_NotInRoot",
                "TR_MovementLogEntries_NoDelete",
                "TR_MovementLogEntries_NoReplace",
                "TR_MovementLogEntries_NoUpdate",
            ],
            triggers);
    }

    [Fact]
    public async Task Database_RejectsDatabaseSettingsRowWithNonSingletonId()
    {
        DateTimeOffset now = Clock.GetUtcNow();

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO DatabaseSettings (Id, DefaultProfileKey, UpdatedAt)
                VALUES ({2}, {"electronics-workshop"}, {now});
                """));

        Assert.Contains("CK_DatabaseSettings_SingleRow", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Electronics-Workshop")]
    [InlineData("abc\ndef")]
    [InlineData("abc_def")]
    [InlineData("-abc")]
    [InlineData("abc-")]
    public async Task Database_RejectsInvalidDefaultProfileKeySlugs(string invalidKey)
    {
        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE DatabaseSettings SET DefaultProfileKey = {invalidKey} WHERE Id = {DatabaseSettings.SingletonId};"));

        Assert.Contains("CK_DatabaseSettings_DefaultProfileKey", exception.Message);
    }

    [Fact]
    public async Task Database_RejectsOverlongDefaultProfileKey()
    {
        string overlongKey = new('a', DatabaseSettings.MaxProfileKeyLength + 1);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync(
                $"UPDATE DatabaseSettings SET DefaultProfileKey = {overlongKey} WHERE Id = {DatabaseSettings.SingletonId};"));

        Assert.Contains("CK_DatabaseSettings_DefaultProfileKey", exception.Message);
    }

    private static async Task<string> ScalarAsync(InventoryDbContext context, string sql)
    {
        string? value = await context.Database
            .SqlQueryRaw<string>(sql)
            .SingleOrDefaultAsync();

        return value ?? string.Empty;
    }
}
