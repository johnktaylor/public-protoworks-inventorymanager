using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Pure domain tests for <see cref="ContainerItemSorter"/>: effective sort
/// resolution, name/expiry/maintenance ordering in both directions, undated
/// items always sorting last, and deterministic ascending tie-breakers.
/// </summary>
public sealed class ContainerItemSorterTests
{
    private static readonly Guid TypeAId = TestInventory.CannedFoodTypeId;
    private static readonly Guid ContainerId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [Theory]
    [InlineData(ItemSortField.Name, ContainerItemSortField.Inherit, ItemSortField.Name)]
    [InlineData(ItemSortField.ExpiryDate, ContainerItemSortField.Inherit, ItemSortField.ExpiryDate)]
    [InlineData(ItemSortField.MaintenanceDate, ContainerItemSortField.Inherit, ItemSortField.MaintenanceDate)]
    [InlineData(ItemSortField.ExpiryDate, ContainerItemSortField.Name, ItemSortField.Name)]
    [InlineData(ItemSortField.Name, ContainerItemSortField.ExpiryDate, ItemSortField.ExpiryDate)]
    [InlineData(ItemSortField.Name, ContainerItemSortField.MaintenanceDate, ItemSortField.MaintenanceDate)]
    [InlineData((ItemSortField)999, ContainerItemSortField.Inherit, ItemSortField.Name)]
    public void ResolveEffectiveField_AppliesContainerOverrideAndGlobalFallback(
        ItemSortField globalField,
        ContainerItemSortField containerField,
        ItemSortField expected)
    {
        Assert.Equal(expected, ContainerItemSorter.ResolveEffectiveField(globalField, containerField));
    }

    [Theory]
    [InlineData(SortDirection.Ascending, ContainerSortDirection.Inherit, SortDirection.Ascending)]
    [InlineData(SortDirection.Descending, ContainerSortDirection.Inherit, SortDirection.Descending)]
    [InlineData(SortDirection.Descending, ContainerSortDirection.Ascending, SortDirection.Ascending)]
    [InlineData(SortDirection.Ascending, ContainerSortDirection.Descending, SortDirection.Descending)]
    [InlineData((SortDirection)999, ContainerSortDirection.Inherit, SortDirection.Ascending)]
    public void ResolveEffectiveDirection_AppliesContainerOverrideAndGlobalFallback(
        SortDirection globalDirection,
        ContainerSortDirection containerDirection,
        SortDirection expected)
    {
        Assert.Equal(expected, ContainerItemSorter.ResolveEffectiveDirection(globalDirection, containerDirection));
    }

    [Fact]
    public void SortItems_ByName_SortsCaseInsensitivelyAscendingAndDescending()
    {
        NodeSummary alpha = MakeItem("alpha");
        NodeSummary bravo = MakeItem("Bravo");
        NodeSummary charlie = MakeItem("charlie");

        List<NodeSummary> ascending = ContainerItemSorter.SortItems(
            [charlie, alpha, bravo],
            ItemSortField.Name,
            SortDirection.Ascending);
        Assert.Equal(["alpha", "Bravo", "charlie"], ascending.Select(item => item.Name).ToArray());

        List<NodeSummary> descending = ContainerItemSorter.SortItems(
            [alpha, charlie, bravo],
            ItemSortField.Name,
            SortDirection.Descending);
        Assert.Equal(["charlie", "Bravo", "alpha"], descending.Select(item => item.Name).ToArray());
    }

    [Fact]
    public void SortItems_ByExpiryDate_KeepsUndatedAndContentItemsLastInBothDirections()
    {
        NodeSummary early = MakeItem("Early Beans", expiryDate: new DateOnly(2027, 1, 10));
        NodeSummary late = MakeItem("Late Beans", expiryDate: new DateOnly(2028, 6, 1));
        NodeSummary undated = MakeItem("Undated Torch", expiryDate: null);
        NodeSummary note = MakeItem("AAA Note", itemKind: ItemKind.Note, expiryDate: null);

        List<NodeSummary> ascending = ContainerItemSorter.SortItems(
            [note, late, undated, early],
            ItemSortField.ExpiryDate,
            SortDirection.Ascending);
        Assert.Equal(
            [early.Id, late.Id, note.Id, undated.Id],
            ascending.Select(item => item.Id).ToArray());

        List<NodeSummary> descending = ContainerItemSorter.SortItems(
            [early, undated, note, late],
            ItemSortField.ExpiryDate,
            SortDirection.Descending);
        Assert.Equal(
            [late.Id, early.Id, note.Id, undated.Id],
            descending.Select(item => item.Id).ToArray());
    }

    [Fact]
    public void SortItems_ByMaintenanceDate_KeepsUndatedAndContentItemsLastInBothDirections()
    {
        NodeSummary early = MakeItem("Early Pump", maintenanceDate: new DateOnly(2026, 11, 1));
        NodeSummary late = MakeItem("Late Generator", maintenanceDate: new DateOnly(2027, 8, 15));
        NodeSummary undated = MakeItem("Undated Rope", maintenanceDate: null);
        NodeSummary attachment = MakeItem("AAA Manual", itemKind: ItemKind.Attachment, maintenanceDate: null);

        List<NodeSummary> ascending = ContainerItemSorter.SortItems(
            [attachment, late, undated, early],
            ItemSortField.MaintenanceDate,
            SortDirection.Ascending);
        Assert.Equal(
            [early.Id, late.Id, attachment.Id, undated.Id],
            ascending.Select(item => item.Id).ToArray());

        List<NodeSummary> descending = ContainerItemSorter.SortItems(
            [early, undated, attachment, late],
            ItemSortField.MaintenanceDate,
            SortDirection.Descending);
        Assert.Equal(
            [late.Id, early.Id, attachment.Id, undated.Id],
            descending.Select(item => item.Id).ToArray());
    }

    [Fact]
    public void Compare_AppliesDeterministicAscendingTieBreakersIncludingWhenPrimaryIsDescending()
    {
        DateOnly sharedExpiry = new(2027, 5, 1);
        Guid lowerId = Guid.Parse("00000000-0000-4000-8000-000000000001");
        Guid higherId = Guid.Parse("00000000-0000-4000-8000-000000000002");

        SortableItemKey itemLowerType = new(
            "Same",
            "Alpha Type",
            sharedExpiry,
            null,
            IsGroup: false,
            higherId,
            string.Empty);
        SortableItemKey itemBetaLowerId = new(
            "Same",
            "Beta Type",
            sharedExpiry,
            null,
            IsGroup: false,
            lowerId,
            string.Empty);
        SortableItemKey itemBetaHigherId = new(
            "Same",
            "Beta Type",
            sharedExpiry,
            null,
            IsGroup: false,
            higherId,
            string.Empty);
        SortableItemKey groupBetaA = new(
            "Same",
            "Beta Type",
            sharedExpiry,
            null,
            IsGroup: true,
            Guid.Empty,
            "aaaa");
        SortableItemKey groupBetaB = new(
            "Same",
            "Beta Type",
            sharedExpiry,
            null,
            IsGroup: true,
            Guid.Empty,
            "bbbb");
        SortableItemKey itemDifferentName = new(
            "Zeta",
            "Alpha Type",
            sharedExpiry,
            null,
            IsGroup: false,
            lowerId,
            string.Empty);

        List<SortableItemKey> keys =
        [
            groupBetaB,
            itemDifferentName,
            itemBetaHigherId,
            groupBetaA,
            itemBetaLowerId,
            itemLowerType,
        ];

        keys.Sort((left, right) => ContainerItemSorter.Compare(
            left,
            right,
            ItemSortField.ExpiryDate,
            SortDirection.Descending));

        Assert.Equal(
            [
                itemLowerType,
                itemBetaLowerId,
                itemBetaHigherId,
                groupBetaA,
                groupBetaB,
                itemDifferentName,
            ],
            keys);
    }

    [Fact]
    public void SortGroups_OrdersVirtualGroupsByPrimaryFieldWithNullDatesLast()
    {
        VirtualItemGroup undatedGroup = MakeGroup("Alpha Group", "k1", expiryDate: null);
        VirtualItemGroup earlyGroup = MakeGroup("Zeta Group", "k2", expiryDate: new DateOnly(2027, 2, 1));
        VirtualItemGroup lateGroup = MakeGroup("Middle Group", "k3", expiryDate: new DateOnly(2028, 3, 1));

        List<VirtualItemGroup> sorted = ContainerItemSorter.SortGroups(
            [undatedGroup, earlyGroup, lateGroup],
            ItemSortField.ExpiryDate,
            SortDirection.Descending);

        Assert.Equal(["k3", "k2", "k1"], sorted.Select(group => group.GroupKey).ToArray());
    }

    private static NodeSummary MakeItem(
        string name,
        ItemKind itemKind = ItemKind.Food,
        DateOnly? expiryDate = null,
        DateOnly? maintenanceDate = null) =>
        new(
            Guid.NewGuid(),
            NodeKind.Item,
            name,
            TypeAId,
            "Canned Food",
            0,
            false,
            Quantity: itemKind is ItemKind.Food or ItemKind.Equipment ? 1 : null,
            ExpiryDate: expiryDate,
            MaintenanceDate: maintenanceDate,
            ParentContainerId: ContainerId,
            ItemKind: itemKind);

    private static VirtualItemGroup MakeGroup(
        string name,
        string groupKey,
        DateOnly? expiryDate = null,
        DateOnly? maintenanceDate = null) =>
        new(
            groupKey,
            ContainerId,
            name,
            TypeAId,
            "Canned Food",
            null,
            ItemKind.Food,
            2,
            0,
            expiryDate,
            maintenanceDate,
            [],
            []);
}

/// <summary>
/// SQLite integration tests for <see cref="InventoryManager.Data.Services.ItemSortService"/>,
/// container sort persistence, <see cref="InventoryManager.Data.Services.TreeQueryService.GetContainerChildrenViewAsync"/>
/// sorting, and the <c>20261215212536_AddItemSorting</c> migration.
/// </summary>
public sealed class ItemSortTests : DatabaseTest
{
    [Fact]
    public async Task GlobalSort_DefaultsToNameAscendingAndPersistsAcrossReopen()
    {
        GlobalItemSortSettings initial = await Db.ItemSort.GetGlobalSortAsync();
        Assert.Equal(ItemSortField.Name, initial.Field);
        Assert.Equal(SortDirection.Ascending, initial.Direction);

        Clock.Advance(TimeSpan.FromMinutes(3));
        await Db.ItemSort.SetGlobalSortAsync(ItemSortField.ExpiryDate, SortDirection.Descending);

        GlobalItemSortSettings updated = await Db.ItemSort.GetGlobalSortAsync();
        Assert.Equal(ItemSortField.ExpiryDate, updated.Field);
        Assert.Equal(SortDirection.Descending, updated.Direction);

        await Db.Workspace.CloseAsync();
        await Db.Workspace.OpenAsync(Db.DatabasePath);

        GlobalItemSortSettings reopened = await Db.ItemSort.GetGlobalSortAsync();
        Assert.Equal(ItemSortField.ExpiryDate, reopened.Field);
        Assert.Equal(SortDirection.Descending, reopened.Direction);
    }

    [Fact]
    public async Task SetGlobalSortAsync_RejectsInvalidEnumValuesWithoutMutatingDatabase()
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.ItemSort.SetGlobalSortAsync((ItemSortField)999, SortDirection.Ascending));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.ItemSort.SetGlobalSortAsync(ItemSortField.Name, (SortDirection)999));

        Assert.Equal(before, await DatabaseSnapshot.CaptureAsync(Db));
    }

    [Fact]
    public async Task SetContainerSortAsync_AllowsMainUnallocatedOrdinaryAndRejectsRootUnknownAndInvalidEnums()
    {
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        string beforeInvalid = await DatabaseSnapshot.CaptureAsync(Db);

        InventoryRuleException rootEx = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.ItemSort.SetContainerSortAsync(
                ReservedContainers.RootId,
                ContainerItemSortField.Name,
                ContainerSortDirection.Descending));
        Assert.Equal("Root cannot hold items.", rootEx.Message);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.ItemSort.SetContainerSortAsync(
                Guid.NewGuid(),
                ContainerItemSortField.Name,
                ContainerSortDirection.Ascending));

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.ItemSort.SetContainerSortAsync(
                boxId,
                (ContainerItemSortField)999,
                ContainerSortDirection.Ascending));

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.ItemSort.SetContainerSortAsync(
                boxId,
                ContainerItemSortField.Name,
                (ContainerSortDirection)999));

        Assert.Equal(beforeInvalid, await DatabaseSnapshot.CaptureAsync(Db));

        await Db.ItemSort.SetContainerSortAsync(
            ReservedContainers.MainId,
            ContainerItemSortField.ExpiryDate,
            ContainerSortDirection.Descending);
        await Db.ItemSort.SetContainerSortAsync(
            ReservedContainers.UnallocatedId,
            ContainerItemSortField.MaintenanceDate,
            ContainerSortDirection.Ascending);
        await Db.ItemSort.SetContainerSortAsync(
            boxId,
            ContainerItemSortField.Name,
            ContainerSortDirection.Descending);

        NodeDetails main = await Db.GetNodeAsync(ReservedContainers.MainId);
        NodeDetails unallocated = await Db.GetNodeAsync(ReservedContainers.UnallocatedId);
        NodeDetails box = await Db.GetNodeAsync(boxId);

        Assert.Equal(ContainerItemSortField.ExpiryDate, main.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, main.ItemSortDirection);
        Assert.Equal(ContainerItemSortField.MaintenanceDate, unallocated.ItemSortField);
        Assert.Equal(ContainerSortDirection.Ascending, unallocated.ItemSortDirection);
        Assert.Equal(ContainerItemSortField.Name, box.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, box.ItemSortDirection);
    }

    [Fact]
    public async Task ContainerCreateUpdateAndDuplicate_PersistAndPreserveSortSettings()
    {
        Guid boxId = await Db.Inventory.CreateContainerAsync(new CreateContainerRequest(
            "Sorted Box",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            [TestInventory.Text(TestInventory.BoxLabelFieldId, "SB-1")],
            VirtualGroupingMode.Inherit,
            ContainerItemSortField.ExpiryDate,
            ContainerSortDirection.Descending));

        NodeDetails created = await Db.GetNodeAsync(boxId);
        Assert.Equal(ContainerItemSortField.ExpiryDate, created.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, created.ItemSortDirection);

        // Omitting sort properties (null) preserves existing values.
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            boxId,
            "Sorted Box Renamed",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            [TestInventory.Text(TestInventory.BoxLabelFieldId, "SB-1")],
            ExpectedUpdatedAt: created.UpdatedAt));

        NodeDetails preserved = await Db.GetNodeAsync(boxId);
        Assert.Equal(ContainerItemSortField.ExpiryDate, preserved.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, preserved.ItemSortDirection);

        // Duplicate preserves ItemSortField and ItemSortDirection.
        Guid duplicateId = await Db.Inventory.DuplicateContainerAsync(boxId);
        NodeDetails duplicated = await Db.GetNodeAsync(duplicateId);
        Assert.Equal(ContainerItemSortField.ExpiryDate, duplicated.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, duplicated.ItemSortDirection);

        // Explicit update overwrites sort properties.
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            boxId,
            "Sorted Box Renamed",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            [TestInventory.Text(TestInventory.BoxLabelFieldId, "SB-1")],
            ExpectedUpdatedAt: preserved.UpdatedAt,
            ItemSortField: ContainerItemSortField.MaintenanceDate,
            ItemSortDirection: ContainerSortDirection.Ascending));

        NodeDetails updated = await Db.GetNodeAsync(boxId);
        Assert.Equal(ContainerItemSortField.MaintenanceDate, updated.ItemSortField);
        Assert.Equal(ContainerSortDirection.Ascending, updated.ItemSortDirection);

        // Invalid enums on create/update are rejected.
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.CreateContainerAsync(
            new CreateContainerRequest(
                "Bad Box",
                TestInventory.BoxContainerTypeId,
                ReservedContainers.MainId,
                [],
                ItemSortField: (ContainerItemSortField)999)));

        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.UpdateContainerAsync(
            new UpdateContainerRequest(
                boxId,
                "Bad",
                TestInventory.BoxContainerTypeId,
                ReservedContainers.MainId,
                [],
                ExpectedUpdatedAt: updated.UpdatedAt,
                ItemSortDirection: (ContainerSortDirection)999)));
    }

    [Fact]
    public async Task GetContainerChildrenViewAsync_SortsItemsUngroupedAndGroupsByEffectiveSort_WhileGetChildrenStaysAlphabetical()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Sorted Supply", ReservedContainers.MainId);

        // Group "Water" expires 2029-01-01; singleton "Beans" expires 2027-01-01; Note has null expiry.
        await Db.AddItemAsync("Water", boxId, quantity: 2, expiryDate: new DateOnly(2029, 1, 1));
        await Db.AddItemAsync("Water", boxId, quantity: 3, expiryDate: new DateOnly(2029, 1, 1));
        Guid beansId = await Db.AddItemAsync("Beans", boxId, quantity: 1, expiryDate: new DateOnly(2027, 1, 1));
        Guid noteId = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "AAA Note",
            BuiltInTypes.NoteItemTypeId,
            boxId,
            1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            NoteText: "keep last when sorting by date"));

        await Db.ItemSort.SetGlobalSortAsync(ItemSortField.ExpiryDate, SortDirection.Descending);

        // Inherit field & direction -> ExpiryDate Descending; Water (2029) before Beans (2027), Note (null) last.
        ContainerChildrenView inheritedDesc = await Db.Tree.GetContainerChildrenViewAsync(boxId);
        Assert.Equal(ItemSortField.ExpiryDate, inheritedDesc.GlobalItemSortField);
        Assert.Equal(SortDirection.Descending, inheritedDesc.GlobalItemSortDirection);
        Assert.Equal(ContainerItemSortField.Inherit, inheritedDesc.ContainerItemSortField);
        Assert.Equal(ContainerSortDirection.Inherit, inheritedDesc.ContainerItemSortDirection);
        Assert.Equal(ItemSortField.ExpiryDate, inheritedDesc.EffectiveItemSortField);
        Assert.Equal(SortDirection.Descending, inheritedDesc.EffectiveItemSortDirection);

        Assert.Equal(["Water", "Water", "Beans", "AAA Note"], inheritedDesc.Items.Select(i => i.Name).ToArray());
        Assert.Equal([beansId, noteId], inheritedDesc.UngroupedItems.Select(i => i.Id).ToArray());
        Assert.Equal("Water", Assert.Single(inheritedDesc.VirtualGroups).Name);

        // Override container direction to Ascending while inheriting ExpiryDate -> Beans (2027), Water (2029), Note (null).
        await Db.ItemSort.SetContainerSortAsync(boxId, ContainerItemSortField.Inherit, ContainerSortDirection.Ascending);
        ContainerChildrenView inheritedFieldAsc = await Db.Tree.GetContainerChildrenViewAsync(boxId);
        Assert.Equal(ItemSortField.ExpiryDate, inheritedFieldAsc.EffectiveItemSortField);
        Assert.Equal(SortDirection.Ascending, inheritedFieldAsc.EffectiveItemSortDirection);
        Assert.Equal(["Beans", "Water", "Water", "AAA Note"], inheritedFieldAsc.Items.Select(i => i.Name).ToArray());

        // GetChildrenAsync remains alphabetical regardless of sort settings.
        IReadOnlyList<NodeSummary> plainChildren = await Db.Tree.GetChildrenAsync(boxId);
        Assert.Equal(["AAA Note", "Beans", "Water", "Water"], plainChildren.Select(c => c.Name).ToArray());
    }

    [Fact]
    public async Task MigrateAsync_FromAddVirtualGrouping_ToAddItemSorting_PreservesDataAndInstallsCheckConstraints()
    {
        await using TestDatabase legacyDb = TestDatabase.Create(Clock);
        Directory.CreateDirectory(legacyDb.Directory);
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = legacyDb.DatabasePath,
            Pooling = true,
            ForeignKeys = true,
        }.ConnectionString;

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(connectionString)
            .Options;

        Guid pantryBoxId = Guid.NewGuid();
        DateTimeOffset now = Clock.GetUtcNow();

        await using (InventoryDbContext legacyContext = new(options))
        {
            IMigrator migrator = legacyContext.GetService<IMigrator>();
            await migrator.MigrateAsync("20261214002040_AddVirtualGrouping");

            Assert.Equal(
                ["20261122134332_InitialCreate", "20261214002040_AddVirtualGrouping"],
                (await legacyContext.Database.GetAppliedMigrationsAsync()).ToArray());

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ContainerTypes (Id, Name, IconKey, IsBuiltIn, IsSystem, DisplayOrder)
                VALUES
                    ({ReservedContainerTypes.RootId}, {ReservedContainerTypes.RootName}, {null}, {true}, {true}, {0}),
                    ({ReservedContainerTypes.UnallocatedId}, {ReservedContainerTypes.UnallocatedName}, {null}, {true}, {true}, {1}),
                    ({BuiltInTypes.HouseholdContainerTypeId}, {"Household"}, {null}, {true}, {false}, {2}),
                    ({TestInventory.BoxContainerTypeId}, {"Box"}, {null}, {true}, {false}, {3});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO DatabaseSettings (Id, DefaultProfileKey, VirtualGroupingEnabled, UpdatedAt)
                VALUES ({DatabaseSettings.SingletonId}, {BuiltInTypes.DefaultProfileKey}, {true}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, VirtualGroupingMode, CreatedAt, UpdatedAt)
                VALUES
                    ({ReservedContainers.RootId}, {ReservedContainers.RootName}, {ReservedContainerTypes.RootId}, {null}, {"Inherit"}, {now}, {now}),
                    ({ReservedContainers.MainId}, {ReservedContainers.MainName}, {BuiltInTypes.HouseholdContainerTypeId}, {ReservedContainers.RootId}, {"Inherit"}, {now}, {now}),
                    ({ReservedContainers.UnallocatedId}, {ReservedContainers.UnallocatedName}, {ReservedContainerTypes.UnallocatedId}, {ReservedContainers.RootId}, {"Inherit"}, {now}, {now}),
                    ({pantryBoxId}, {"Pantry box"}, {TestInventory.BoxContainerTypeId}, {ReservedContainers.MainId}, {"Enabled"}, {now}, {now});
                """);
        }

        SqliteTestPools.ClearPool(legacyDb.DatabasePath);

        await legacyDb.Workspace.OpenAsync(legacyDb.DatabasePath);

        IReadOnlyList<string> applied = await legacyDb.Workspace.GetAppliedMigrationsAsync();
        Assert.Equal(
            [
                "20261122134332_InitialCreate",
                "20261214002040_AddVirtualGrouping",
                "20261215212536_AddItemSorting",
            ],
            applied);

        GlobalItemSortSettings globalSort = await legacyDb.ItemSort.GetGlobalSortAsync();
        Assert.Equal(ItemSortField.Name, globalSort.Field);
        Assert.Equal(SortDirection.Ascending, globalSort.Direction);
        Assert.True(await legacyDb.VirtualGrouping.GetGlobalEnabledAsync());

        NodeDetails pantryBox = await legacyDb.GetNodeAsync(pantryBoxId);
        Assert.Equal(VirtualGroupingMode.Enabled, pantryBox.VirtualGroupingMode);
        Assert.Equal(ContainerItemSortField.Inherit, pantryBox.ItemSortField);
        Assert.Equal(ContainerSortDirection.Inherit, pantryBox.ItemSortDirection);

        // Verify all 4 CHECK constraints added by AddItemSorting reject invalid raw SQL values.
        SqliteException settingsFieldEx = await Assert.ThrowsAsync<SqliteException>(
            () => legacyDb.ExecuteSqlInterpolatedAsync(
                $"UPDATE DatabaseSettings SET ItemSortField = {"InvalidField"} WHERE Id = {DatabaseSettings.SingletonId};"));
        Assert.Contains("CK_DatabaseSettings_ItemSortField", settingsFieldEx.Message);

        SqliteException settingsDirectionEx = await Assert.ThrowsAsync<SqliteException>(
            () => legacyDb.ExecuteSqlInterpolatedAsync(
                $"UPDATE DatabaseSettings SET ItemSortDirection = {"Inherit"} WHERE Id = {DatabaseSettings.SingletonId};"));
        Assert.Contains("CK_DatabaseSettings_ItemSortDirection", settingsDirectionEx.Message);

        SqliteException containerFieldEx = await Assert.ThrowsAsync<SqliteException>(
            () => legacyDb.ExecuteSqlInterpolatedAsync(
                $"UPDATE Containers SET ItemSortField = {"InvalidField"} WHERE Id = {pantryBoxId};"));
        Assert.Contains("CK_Containers_ItemSortField", containerFieldEx.Message);

        SqliteException containerDirectionEx = await Assert.ThrowsAsync<SqliteException>(
            () => legacyDb.ExecuteSqlInterpolatedAsync(
                $"UPDATE Containers SET ItemSortDirection = {"InvalidDirection"} WHERE Id = {pantryBoxId};"));
        Assert.Contains("CK_Containers_ItemSortDirection", containerDirectionEx.Message);
    }
}
