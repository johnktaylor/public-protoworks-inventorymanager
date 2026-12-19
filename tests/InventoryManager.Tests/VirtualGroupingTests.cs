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
/// Pure domain tests for <see cref="VirtualItemGrouper"/>: effective mode
/// precedence, deterministic group-key hashing, exact grouping rules, and
/// non-grouping of singletons, mismatched metadata/fields, and content items.
/// </summary>
public sealed class VirtualItemGrouperTests
{
    private static readonly Guid ContainerId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid FoodTypeId = TestInventory.CannedFoodTypeId;
    private static readonly Guid EquipmentTypeId = TestInventory.LightingTypeId;
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(false, VirtualGroupingMode.Inherit, false)]
    [InlineData(true, VirtualGroupingMode.Inherit, true)]
    [InlineData(false, VirtualGroupingMode.Enabled, true)]
    [InlineData(true, VirtualGroupingMode.Enabled, true)]
    [InlineData(false, VirtualGroupingMode.Disabled, false)]
    [InlineData(true, VirtualGroupingMode.Disabled, false)]
    public void IsEffectiveEnabled_AppliesContainerModePrecedence(
        bool globalEnabled,
        VirtualGroupingMode mode,
        bool expected)
    {
        Assert.Equal(expected, VirtualItemGrouper.IsEffectiveEnabled(globalEnabled, mode));
    }

    [Fact]
    public void Group_IdenticalOrdinaryItemsInSameContainer_GroupsSumsQuantityAndSortsMembersByCreatedAtThenId()
    {
        FieldValueView brandField = new(
            TestInventory.BrandFieldId,
            "Brand",
            FieldType.String,
            false,
            null,
            "Acme");
        FieldValueView weightField = new(
            TestInventory.NetWeightFieldId,
            "Net weight (kg)",
            FieldType.Number,
            false,
            0.4,
            null);

        Guid idEarlier = Guid.Parse("00000000-0000-4000-8000-000000000010");
        Guid idTieLower = Guid.Parse("00000000-0000-4000-8000-000000000020");
        Guid idTieHigher = Guid.Parse("00000000-0000-4000-8000-000000000030");
        DateOnly expiry = new(2028, 5, 1);
        DateOnly maintenance = new(2027, 6, 15);

        // Provide tie-timestamp items out of order and custom fields in reversed order.
        VirtualGroupingItemInput tieHigher = MakeInput(
            idTieHigher,
            "Beans",
            FoodTypeId,
            "Canned Food",
            ItemKind.Food,
            quantity: 3.5,
            minimumQuantity: -0.0,
            expiryDate: expiry,
            maintenanceDate: maintenance,
            createdAt: BaseTime.AddMinutes(5),
            fieldValues: [weightField, brandField]);
        VirtualGroupingItemInput earlier = MakeInput(
            idEarlier,
            "Beans",
            FoodTypeId,
            "Canned Food",
            ItemKind.Food,
            quantity: 2.0,
            minimumQuantity: +0.0,
            expiryDate: expiry,
            maintenanceDate: maintenance,
            createdAt: BaseTime,
            fieldValues: [brandField, weightField]);
        VirtualGroupingItemInput tieLower = MakeInput(
            idTieLower,
            "Beans",
            FoodTypeId,
            "Canned Food",
            ItemKind.Food,
            quantity: 1.5,
            minimumQuantity: 0.0,
            expiryDate: expiry,
            maintenanceDate: maintenance,
            createdAt: BaseTime.AddMinutes(5),
            fieldValues: [brandField, weightField]);

        VirtualGroupingResult result = VirtualItemGrouper.Group(
            ContainerId,
            [tieHigher, earlier, tieLower]);

        Assert.Empty(result.UngroupedItems);
        VirtualItemGroup group = Assert.Single(result.VirtualGroups);
        Assert.Equal("Beans", group.Name);
        Assert.Equal(FoodTypeId, group.ItemTypeId);
        Assert.Equal(ItemKind.Food, group.ItemKind);
        Assert.Equal(7.0, group.TotalQuantity);
        Assert.Equal(0.0, group.MinimumQuantity);
        Assert.Equal(expiry, group.ExpiryDate);
        Assert.Equal(maintenance, group.MaintenanceDate);
        Assert.Equal(
            [idEarlier, idTieLower, idTieHigher],
            group.Members.Select(member => member.Id).ToArray());
    }

    [Fact]
    public void Group_IdenticalEquipmentItems_GroupsAndRespectsCaseSensitiveName()
    {
        Guid upper1 = Guid.NewGuid();
        Guid upper2 = Guid.NewGuid();
        Guid lower = Guid.NewGuid();
        DateOnly maintenance = new(2027, 8, 1);

        VirtualGroupingResult result = VirtualItemGrouper.Group(
            ContainerId,
            [
                MakeInput(
                    upper1,
                    "Bolt",
                    EquipmentTypeId,
                    "Lighting",
                    ItemKind.Equipment,
                    quantity: 4,
                    minimumQuantity: 2,
                    maintenanceDate: maintenance,
                    createdAt: BaseTime),
                MakeInput(
                    upper2,
                    "Bolt",
                    EquipmentTypeId,
                    "Lighting",
                    ItemKind.Equipment,
                    quantity: 6,
                    minimumQuantity: 2,
                    maintenanceDate: maintenance,
                    createdAt: BaseTime.AddMinutes(1)),
                MakeInput(
                    lower,
                    "bolt",
                    EquipmentTypeId,
                    "Lighting",
                    ItemKind.Equipment,
                    quantity: 5,
                    minimumQuantity: 2,
                    maintenanceDate: maintenance,
                    createdAt: BaseTime.AddMinutes(2)),
            ]);

        VirtualItemGroup group = Assert.Single(result.VirtualGroups);
        Assert.Equal("Bolt", group.Name);
        Assert.Equal(10, group.TotalQuantity);
        Assert.Equal([upper1, upper2], group.Members.Select(member => member.Id).ToArray());

        NodeSummary ungrouped = Assert.Single(result.UngroupedItems);
        Assert.Equal(lower, ungrouped.Id);
        Assert.Equal("bolt", ungrouped.Name);
    }

    [Fact]
    public void Group_MismatchingAttributesOrFieldValues_RemainUngrouped()
    {
        FieldValueView brandAcme = new(TestInventory.BrandFieldId, "Brand", FieldType.String, false, null, "Acme");
        FieldValueView brandOther = new(TestInventory.BrandFieldId, "Brand", FieldType.String, false, null, "Other");
        FieldValueView weight = new(TestInventory.NetWeightFieldId, "Net weight (kg)", FieldType.Number, false, 0.5, null);

        List<VirtualGroupingItemInput> items =
        [
            // Baseline
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: [brandAcme]),
            // Different expiry
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 2),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: [brandAcme]),
            // Different maintenance
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: null,
                createdAt: BaseTime,
                fieldValues: [brandAcme]),
            // Different minimum quantity
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 2,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: [brandAcme]),
            // Different item type
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                TestInventory.DryGoodsTypeId,
                "Dry Goods",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: [brandAcme]),
            // Different field value
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: [brandOther]),
            // Extra field
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: [brandAcme, weight]),
            // Missing field
            MakeInput(
                Guid.NewGuid(),
                "Beans",
                FoodTypeId,
                "Canned Food",
                ItemKind.Food,
                quantity: 1,
                minimumQuantity: 1,
                expiryDate: new DateOnly(2027, 1, 1),
                maintenanceDate: new DateOnly(2027, 2, 1),
                createdAt: BaseTime,
                fieldValues: []),
        ];

        VirtualGroupingResult result = VirtualItemGrouper.Group(ContainerId, items);

        Assert.Empty(result.VirtualGroups);
        Assert.Equal(items.Count, result.UngroupedItems.Count);
    }

    [Fact]
    public void Group_ContentItems_NeverGroupEvenWithIdenticalNameAndType()
    {
        List<VirtualGroupingItemInput> contentItems =
        [
            MakeInput(Guid.NewGuid(), "Shared Note", BuiltInTypes.NoteItemTypeId, "Note", ItemKind.Note, 1, 0, createdAt: BaseTime),
            MakeInput(Guid.NewGuid(), "Shared Note", BuiltInTypes.NoteItemTypeId, "Note", ItemKind.Note, 1, 0, createdAt: BaseTime.AddMinutes(1)),
            MakeInput(Guid.NewGuid(), "Checklist", BuiltInTypes.ListItemTypeId, "List", ItemKind.List, 1, 0, createdAt: BaseTime),
            MakeInput(Guid.NewGuid(), "Checklist", BuiltInTypes.ListItemTypeId, "List", ItemKind.List, 1, 0, createdAt: BaseTime.AddMinutes(1)),
            MakeInput(Guid.NewGuid(), "Manual.pdf", BuiltInTypes.AttachmentItemTypeId, "Attachment", ItemKind.Attachment, 1, 0, createdAt: BaseTime),
            MakeInput(Guid.NewGuid(), "Manual.pdf", BuiltInTypes.AttachmentItemTypeId, "Attachment", ItemKind.Attachment, 1, 0, createdAt: BaseTime.AddMinutes(1)),
        ];

        VirtualGroupingResult result = VirtualItemGrouper.Group(ContainerId, contentItems);

        Assert.Empty(result.VirtualGroups);
        Assert.Equal(6, result.UngroupedItems.Count);
    }

    [Fact]
    public void Group_Singletons_RemainInUngroupedItems()
    {
        Guid g1 = Guid.NewGuid();
        Guid g2 = Guid.NewGuid();
        Guid singleton = Guid.NewGuid();

        VirtualGroupingResult result = VirtualItemGrouper.Group(
            ContainerId,
            [
                MakeInput(g1, "Beans", FoodTypeId, "Canned Food", ItemKind.Food, 2, 0, createdAt: BaseTime),
                MakeInput(g2, "Beans", FoodTypeId, "Canned Food", ItemKind.Food, 3, 0, createdAt: BaseTime.AddMinutes(1)),
                MakeInput(singleton, "Rice", TestInventory.DryGoodsTypeId, "Dry Goods", ItemKind.Food, 1, 0, createdAt: BaseTime),
            ]);

        VirtualItemGroup group = Assert.Single(result.VirtualGroups);
        Assert.Equal("Beans", group.Name);
        Assert.Equal(5, group.TotalQuantity);

        NodeSummary ungrouped = Assert.Single(result.UngroupedItems);
        Assert.Equal(singleton, ungrouped.Id);
    }

    [Fact]
    public void ComputeGroupKey_IsDeterministicAcrossFieldOrderingAndSignedZero()
    {
        FieldValueView fieldA = new(TestInventory.BrandFieldId, "Brand", FieldType.String, false, null, "Acme");
        FieldValueView fieldBNegZero = new(TestInventory.NetWeightFieldId, "Net weight (kg)", FieldType.Number, false, -0.0, null);
        FieldValueView fieldBPosZero = new(TestInventory.NetWeightFieldId, "Net weight (kg)", FieldType.Number, false, +0.0, null);
        DateOnly expiry = new(2027, 12, 31);

        string key1 = VirtualItemGrouper.ComputeGroupKey(
            ContainerId,
            "Soup",
            FoodTypeId,
            expiry,
            null,
            -0.0,
            [fieldA, fieldBNegZero]);
        string key2 = VirtualItemGrouper.ComputeGroupKey(
            ContainerId,
            "Soup",
            FoodTypeId,
            expiry,
            null,
            +0.0,
            [fieldBPosZero, fieldA]);
        string otherContainerKey = VirtualItemGrouper.ComputeGroupKey(
            Guid.NewGuid(),
            "Soup",
            FoodTypeId,
            expiry,
            null,
            +0.0,
            [fieldA, fieldBPosZero]);

        Assert.Equal(64, key1.Length);
        Assert.Equal(key1, key2);
        Assert.NotEqual(key1, otherContainerKey);
    }

    private static VirtualGroupingItemInput MakeInput(
        Guid id,
        string name,
        Guid typeId,
        string typeName,
        ItemKind itemKind,
        double quantity,
        double minimumQuantity,
        DateOnly? expiryDate = null,
        DateOnly? maintenanceDate = null,
        DateTimeOffset? createdAt = null,
        IReadOnlyList<FieldValueView>? fieldValues = null) =>
        new(
            new NodeSummary(
                id,
                NodeKind.Item,
                name,
                typeId,
                typeName,
                ChildCount: 0,
                IsSystem: false,
                Quantity: quantity,
                ExpiryDate: expiryDate,
                MaintenanceDate: maintenanceDate,
                ParentContainerId: ContainerId,
                ItemKind: itemKind,
                MinimumQuantity: minimumQuantity),
            createdAt ?? BaseTime,
            fieldValues ?? []);
}

/// <summary>
/// SQLite integration tests for <see cref="VirtualGroupingService"/>,
/// <see cref="TreeQueryService.GetContainerChildrenViewAsync"/>, container CRUD
/// mode persistence, and migration upgrade from <c>InitialCreate</c> to
/// <c>AddVirtualGrouping</c>.
/// </summary>
public sealed class VirtualGroupingTests : DatabaseTest
{
    [Fact]
    public async Task GlobalEnabled_DefaultsToFalseAndPersistsAcrossReopen()
    {
        Assert.False(await Db.VirtualGrouping.GetGlobalEnabledAsync());

        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Assert.True(await Db.VirtualGrouping.GetGlobalEnabledAsync());

        await Db.Workspace.CloseAsync();
        await Db.Workspace.OpenAsync(Db.DatabasePath);

        Assert.True(await Db.VirtualGrouping.GetGlobalEnabledAsync());

        await Db.VirtualGrouping.SetGlobalEnabledAsync(false);
        Assert.False(await Db.VirtualGrouping.GetGlobalEnabledAsync());
    }

    [Fact]
    public async Task GetContainerChildrenViewAsync_RespectsPerContainerModePrecedenceAgainstGlobalSetting()
    {
        Guid inheritBox = await Db.AddContainerAsync("Inherit Box", ReservedContainers.MainId);
        Guid enabledBox = await Db.AddContainerAsync("Enabled Box", ReservedContainers.MainId);
        Guid disabledBox = await Db.AddContainerAsync("Disabled Box", ReservedContainers.MainId);

        await Db.VirtualGrouping.SetContainerModeAsync(enabledBox, VirtualGroupingMode.Enabled);
        await Db.VirtualGrouping.SetContainerModeAsync(disabledBox, VirtualGroupingMode.Disabled);

        foreach (Guid boxId in new[] { inheritBox, enabledBox, disabledBox })
        {
            await Db.AddItemAsync("Bolt", boxId, quantity: 2, fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
            Clock.Advance(TimeSpan.FromMinutes(1));
            await Db.AddItemAsync("Bolt", boxId, quantity: 3, fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
            await Db.AddItemAsync("Nut", boxId, quantity: 1);
            await Db.Inventory.CreateItemAsync(new CreateItemRequest(
                "Note",
                BuiltInTypes.NoteItemTypeId,
                boxId,
                1,
                null,
                null,
                [],
                NoteText: "A"));
            await Db.Inventory.CreateItemAsync(new CreateItemRequest(
                "Note",
                BuiltInTypes.NoteItemTypeId,
                boxId,
                1,
                null,
                null,
                [],
                NoteText: "B"));
        }

        // Global = false
        ContainerChildrenView inheritWhenOff = await Db.Tree.GetContainerChildrenViewAsync(inheritBox);
        Assert.False(inheritWhenOff.GlobalVirtualGroupingEnabled);
        Assert.Equal(VirtualGroupingMode.Inherit, inheritWhenOff.ContainerVirtualGroupingMode);
        Assert.False(inheritWhenOff.EffectiveVirtualGroupingEnabled);
        Assert.Empty(inheritWhenOff.VirtualGroups);
        Assert.Equal(5, inheritWhenOff.Items.Count);
        Assert.Equal(5, inheritWhenOff.UngroupedItems.Count);

        ContainerChildrenView enabledWhenOff = await Db.Tree.GetContainerChildrenViewAsync(enabledBox);
        Assert.False(enabledWhenOff.GlobalVirtualGroupingEnabled);
        Assert.Equal(VirtualGroupingMode.Enabled, enabledWhenOff.ContainerVirtualGroupingMode);
        Assert.True(enabledWhenOff.EffectiveVirtualGroupingEnabled);
        VirtualItemGroup enabledGroup = Assert.Single(enabledWhenOff.VirtualGroups);
        Assert.Equal("Bolt", enabledGroup.Name);
        Assert.Equal(5, enabledGroup.TotalQuantity);
        Assert.Equal(2, enabledGroup.Members.Count);
        Assert.Equal(5, enabledWhenOff.Items.Count);
        Assert.Equal(3, enabledWhenOff.UngroupedItems.Count);

        ContainerChildrenView disabledWhenOff = await Db.Tree.GetContainerChildrenViewAsync(disabledBox);
        Assert.False(disabledWhenOff.EffectiveVirtualGroupingEnabled);
        Assert.Empty(disabledWhenOff.VirtualGroups);
        Assert.Equal(5, disabledWhenOff.UngroupedItems.Count);

        // Global = true
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);

        ContainerChildrenView inheritWhenOn = await Db.Tree.GetContainerChildrenViewAsync(inheritBox);
        Assert.True(inheritWhenOn.GlobalVirtualGroupingEnabled);
        Assert.Equal(VirtualGroupingMode.Inherit, inheritWhenOn.ContainerVirtualGroupingMode);
        Assert.True(inheritWhenOn.EffectiveVirtualGroupingEnabled);
        Assert.Single(inheritWhenOn.VirtualGroups);
        Assert.Equal(3, inheritWhenOn.UngroupedItems.Count);

        ContainerChildrenView enabledWhenOn = await Db.Tree.GetContainerChildrenViewAsync(enabledBox);
        Assert.True(enabledWhenOn.EffectiveVirtualGroupingEnabled);
        Assert.Single(enabledWhenOn.VirtualGroups);

        ContainerChildrenView disabledWhenOn = await Db.Tree.GetContainerChildrenViewAsync(disabledBox);
        Assert.True(disabledWhenOn.GlobalVirtualGroupingEnabled);
        Assert.Equal(VirtualGroupingMode.Disabled, disabledWhenOn.ContainerVirtualGroupingMode);
        Assert.False(disabledWhenOn.EffectiveVirtualGroupingEnabled);
        Assert.Empty(disabledWhenOn.VirtualGroups);
        Assert.Equal(5, disabledWhenOn.UngroupedItems.Count);
    }

    [Fact]
    public async Task SetContainerModeAsync_ValidatesTargetsAndEnumAndAllowsMainOrdinaryAndUnallocated()
    {
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.VirtualGrouping.SetContainerModeAsync(ReservedContainers.RootId, VirtualGroupingMode.Enabled));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.VirtualGrouping.SetContainerModeAsync(Guid.NewGuid(), VirtualGroupingMode.Enabled));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.VirtualGrouping.SetContainerModeAsync(boxId, (VirtualGroupingMode)99));

        await Db.VirtualGrouping.SetContainerModeAsync(ReservedContainers.MainId, VirtualGroupingMode.Enabled);
        await Db.VirtualGrouping.SetContainerModeAsync(boxId, VirtualGroupingMode.Disabled);
        await Db.VirtualGrouping.SetContainerModeAsync(ReservedContainers.UnallocatedId, VirtualGroupingMode.Enabled);

        Assert.Equal(VirtualGroupingMode.Enabled, (await Db.GetNodeAsync(ReservedContainers.MainId)).VirtualGroupingMode);
        Assert.Equal(VirtualGroupingMode.Disabled, (await Db.GetNodeAsync(boxId)).VirtualGroupingMode);
        Assert.Equal(VirtualGroupingMode.Enabled, (await Db.GetNodeAsync(ReservedContainers.UnallocatedId)).VirtualGroupingMode);
    }

    [Fact]
    public async Task InventoryService_CreateUpdateAndDuplicateContainer_PersistAndPreserveVirtualGroupingMode()
    {
        Guid createdId = await Db.Inventory.CreateContainerAsync(new CreateContainerRequest(
            "Grouped Box",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            [],
            VirtualGroupingMode.Enabled));

        Assert.Equal(VirtualGroupingMode.Enabled, (await Db.GetNodeAsync(createdId)).VirtualGroupingMode);

        // Passing null on update preserves the existing mode.
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            createdId,
            "Grouped Box Renamed",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            [],
            VirtualGroupingMode: null));

        Assert.Equal(VirtualGroupingMode.Enabled, (await Db.GetNodeAsync(createdId)).VirtualGroupingMode);

        // Passing an explicit mode updates it.
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            createdId,
            "Grouped Box Renamed",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            [],
            VirtualGroupingMode: VirtualGroupingMode.Disabled));

        Assert.Equal(VirtualGroupingMode.Disabled, (await Db.GetNodeAsync(createdId)).VirtualGroupingMode);

        // Duplicate copies the container's VirtualGroupingMode.
        Guid duplicateId = await Db.Inventory.DuplicateContainerAsync(createdId);
        Assert.Equal(VirtualGroupingMode.Disabled, (await Db.GetNodeAsync(duplicateId)).VirtualGroupingMode);

        // Unallocated still rejects changes through UpdateContainerAsync.
        NodeDetails unallocated = await Db.GetNodeAsync(ReservedContainers.UnallocatedId);
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.UpdateContainerAsync(
            new UpdateContainerRequest(
                ReservedContainers.UnallocatedId,
                unallocated.Name,
                unallocated.TypeId,
                unallocated.ParentContainerId,
                [],
                VirtualGroupingMode: VirtualGroupingMode.Enabled)));

        // Invalid enum values are rejected on Create and Update.
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.CreateContainerAsync(
            new CreateContainerRequest(
                "Bad",
                TestInventory.BoxContainerTypeId,
                ReservedContainers.MainId,
                [],
                (VirtualGroupingMode)77)));
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.UpdateContainerAsync(
            new UpdateContainerRequest(
                createdId,
                "Bad",
                TestInventory.BoxContainerTypeId,
                ReservedContainers.MainId,
                [],
                VirtualGroupingMode: (VirtualGroupingMode)77)));
    }

    [Fact]
    public async Task DuplicateItem_InGroupedContainer_ImmediatelyGroupsOriginalAndCopyWithCombinedQuantity()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Pantry Box", ReservedContainers.MainId);
        Guid originalId = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 2.5,
            minimumQuantity: 1,
            expiryDate: new DateOnly(2028, 6, 1),
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(1));

        Guid copyId = await Db.Inventory.DuplicateItemAsync(originalId);

        ContainerChildrenView view = await Db.Tree.GetContainerChildrenViewAsync(boxId);
        Assert.True(view.EffectiveVirtualGroupingEnabled);
        Assert.Empty(view.UngroupedItems);
        VirtualItemGroup group = Assert.Single(view.VirtualGroups);
        Assert.Equal("Beans", group.Name);
        Assert.Equal(5.0, group.TotalQuantity);
        Assert.Equal([originalId, copyId], group.Members.Select(member => member.Id).ToArray());
    }

    [Fact]
    public async Task MigrationUpgrade_FromInitialCreateToAddVirtualGrouping_PreservesDataAndInstallsConstraintsAndTriggers()
    {
        await using TestDatabase legacyDb = TestDatabase.Create(Clock);
        Directory.CreateDirectory(legacyDb.Directory);

        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = legacyDb.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(connectionString)
            .Options;

        Guid pantryBoxId = Guid.NewGuid();
        Guid beans1Id = Guid.NewGuid();
        Guid beans2Id = Guid.NewGuid();
        Guid noteId = Guid.NewGuid();
        Guid listId = Guid.NewGuid();
        Guid attachmentId = Guid.NewGuid();
        byte[] attachmentBytes = "legacy attachment payload"u8.ToArray();
        string attachmentSha = ItemContentRules.ComputeSha256(attachmentBytes);
        DateTimeOffset now = Clock.GetUtcNow();
        DateOnly expiry = new(2027, 9, 1);

        MovementLogEntry movementEntry = new()
        {
            Sequence = 1,
            NodeId = beans1Id,
            NodeKind = NodeKind.Item,
            NodeName = "Beans",
            FromContainerId = ReservedContainers.UnallocatedId,
            FromContainerName = ReservedContainers.UnallocatedName,
            ToContainerId = pantryBoxId,
            ToContainerName = "Pantry box",
            MovedAt = now,
            PreviousHash = MovementLogChain.GenesisHash,
        };
        string movementHash = MovementLogChain.ComputeHash(movementEntry);

        await using (InventoryDbContext legacyContext = new(options))
        {
            IMigrator migrator = legacyContext.GetService<IMigrator>();
            await migrator.MigrateAsync("20261122134332_InitialCreate");

            Assert.Equal(
                ["20261122134332_InitialCreate"],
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
                INSERT INTO ItemTypes (Id, Name, IconKey, Kind, IsBuiltIn, DisplayOrder)
                VALUES
                    ({TestInventory.CannedFoodTypeId}, {"Canned Food"}, {null}, {"Food"}, {true}, {1}),
                    ({BuiltInTypes.NoteItemTypeId}, {"Note"}, {null}, {"Note"}, {true}, {2}),
                    ({BuiltInTypes.ListItemTypeId}, {"List"}, {null}, {"List"}, {true}, {3}),
                    ({BuiltInTypes.AttachmentItemTypeId}, {"Attachment"}, {null}, {"Attachment"}, {true}, {4});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemFieldDefinitions (Id, ItemTypeId, Name, FieldType, IsRequired, DisplayOrder, HelpText)
                VALUES ({TestInventory.BrandFieldId}, {TestInventory.CannedFoodTypeId}, {"Brand"}, {"String"}, {false}, {0}, {null});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO DatabaseSettings (Id, DefaultProfileKey, UpdatedAt)
                VALUES ({DatabaseSettings.SingletonId}, {BuiltInTypes.DefaultProfileKey}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt)
                VALUES
                    ({ReservedContainers.RootId}, {ReservedContainers.RootName}, {ReservedContainerTypes.RootId}, {null}, {now}, {now}),
                    ({ReservedContainers.MainId}, {ReservedContainers.MainName}, {BuiltInTypes.HouseholdContainerTypeId}, {ReservedContainers.RootId}, {now}, {now}),
                    ({ReservedContainers.UnallocatedId}, {ReservedContainers.UnallocatedName}, {ReservedContainerTypes.UnallocatedId}, {ReservedContainers.RootId}, {now}, {now}),
                    ({pantryBoxId}, {"Pantry box"}, {TestInventory.BoxContainerTypeId}, {ReservedContainers.MainId}, {now}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Items (Id, Name, ItemTypeId, ContainerId, Quantity, MinimumQuantity, ExpiryDate, MaintenanceDate, CreatedAt, UpdatedAt)
                VALUES
                    ({beans1Id}, {"Beans"}, {TestInventory.CannedFoodTypeId}, {pantryBoxId}, {2.0}, {1.0}, {expiry}, {null}, {now}, {now}),
                    ({beans2Id}, {"Beans"}, {TestInventory.CannedFoodTypeId}, {pantryBoxId}, {3.0}, {1.0}, {expiry}, {null}, {now.AddMinutes(1)}, {now.AddMinutes(1)}),
                    ({noteId}, {"Legacy Note"}, {BuiltInTypes.NoteItemTypeId}, {pantryBoxId}, {1.0}, {0.0}, {null}, {null}, {now}, {now}),
                    ({listId}, {"Legacy List"}, {BuiltInTypes.ListItemTypeId}, {pantryBoxId}, {1.0}, {0.0}, {null}, {null}, {now}, {now}),
                    ({attachmentId}, {"Legacy File"}, {BuiltInTypes.AttachmentItemTypeId}, {pantryBoxId}, {1.0}, {0.0}, {null}, {null}, {now}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemFieldValues (Id, ItemId, FieldDefinitionId, NumberValue, TextValue)
                VALUES
                    ({Guid.NewGuid()}, {beans1Id}, {TestInventory.BrandFieldId}, {null}, {"Acme"}),
                    ({Guid.NewGuid()}, {beans2Id}, {TestInventory.BrandFieldId}, {null}, {"Acme"});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemNotes (ItemId, Text, CreatedAt, UpdatedAt)
                VALUES ({noteId}, {"Preserved note body"}, {now}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemListEntries (Id, ItemId, Text, IsChecked, DisplayOrder, CreatedAt, UpdatedAt)
                VALUES ({Guid.NewGuid()}, {listId}, {"Check batteries"}, {false}, {0}, {now}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemAttachments (ItemId, FileName, ContentType, Length, Sha256, Content, CreatedAt)
                VALUES ({attachmentId}, {"legacy.txt"}, {"text/plain"}, {attachmentBytes.LongLength}, {attachmentSha}, {attachmentBytes}, {now});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MovementLogEntries
                    (Sequence, NodeId, NodeKind, NodeName, FromContainerId, FromContainerName, ToContainerId, ToContainerName, MovedAt, PreviousHash, Hash)
                VALUES
                    ({movementEntry.Sequence}, {movementEntry.NodeId}, {"Item"}, {movementEntry.NodeName},
                     {movementEntry.FromContainerId}, {movementEntry.FromContainerName},
                     {movementEntry.ToContainerId}, {movementEntry.ToContainerName},
                     {movementEntry.MovedAt}, {movementEntry.PreviousHash}, {movementHash});
                """);

            await legacyContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ConsumptionLogEntries
                    (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
                VALUES
                    ({beans1Id}, {"Beans"}, {"Canned Food"}, {pantryBoxId}, {"Pantry box"}, {1.5}, {now});
                """);
        }

        SqliteTestPools.ClearPool(legacyDb.DatabasePath);

        // Reopen through the real workspace so AddVirtualGrouping runs automatically.
        await legacyDb.Workspace.OpenAsync(legacyDb.DatabasePath);

        IReadOnlyList<string> applied = await legacyDb.Workspace.GetAppliedMigrationsAsync();
        Assert.Equal(
            [
                "20261122134332_InitialCreate",
                "20261214002040_AddVirtualGrouping",
                "20261215212536_AddItemSorting",
            ],
            applied);

        Assert.False(await legacyDb.VirtualGrouping.GetGlobalEnabledAsync());
        Assert.Equal(VirtualGroupingMode.Inherit, (await legacyDb.GetNodeAsync(ReservedContainers.MainId)).VirtualGroupingMode);
        Assert.Equal(VirtualGroupingMode.Inherit, (await legacyDb.GetNodeAsync(ReservedContainers.UnallocatedId)).VirtualGroupingMode);
        Assert.Equal(VirtualGroupingMode.Inherit, (await legacyDb.GetNodeAsync(pantryBoxId)).VirtualGroupingMode);

        // Existing content items and logs survived upgrade.
        Assert.Equal("Preserved note body", (await legacyDb.GetNodeAsync(noteId)).NoteText);
        Assert.Equal("Check batteries", Assert.Single((await legacyDb.GetNodeAsync(listId)).ListEntries!).Text);
        using ItemAttachmentContent attachmentContent = await legacyDb.Attachments.OpenReadAsync(attachmentId);
        using MemoryStream copy = new();
        await attachmentContent.Content.CopyToAsync(copy);
        Assert.Equal(attachmentBytes, copy.ToArray());

        MovementLogVerification movementVerification = await legacyDb.MovementLog.VerifyAsync();
        Assert.True(movementVerification.IsIntact);

        await using InventoryDbContext upgradedContext = await legacyDb.CreateContextAsync();
        Assert.Equal(1, await upgradedContext.ConsumptionLogEntries.CountAsync());

        // Check constraints reject invalid raw SQL values.
        SqliteException settingsEx = await Assert.ThrowsAsync<SqliteException>(
            () => legacyDb.ExecuteSqlInterpolatedAsync(
                $"UPDATE DatabaseSettings SET VirtualGroupingEnabled = {2} WHERE Id = {DatabaseSettings.SingletonId};"));
        Assert.Contains("CK_DatabaseSettings_VirtualGroupingEnabled", settingsEx.Message);

        SqliteException containerEx = await Assert.ThrowsAsync<SqliteException>(
            () => legacyDb.ExecuteSqlInterpolatedAsync(
                $"UPDATE Containers SET VirtualGroupingMode = {"InvalidMode"} WHERE Id = {pantryBoxId};"));
        Assert.Contains("CK_Containers_VirtualGroupingMode", containerEx.Message);

        // All 9 existing triggers remain installed.
        List<string> triggers = await upgradedContext.Database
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

        // Foreign keys remain intact.
        await upgradedContext.Database.OpenConnectionAsync();
        await using var fkCommand = upgradedContext.Database.GetDbConnection().CreateCommand();
        fkCommand.CommandText = "PRAGMA foreign_key_check;";
        await using var reader = await fkCommand.ExecuteReaderAsync();
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task MoveVirtualGroupAsync_MovesMembersAtomicallyLogsInCreatedAtIdOrderAndComputesDestinationKey()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid sourceBox = await Db.AddContainerAsync("Source Box", ReservedContainers.MainId);
        Guid targetBox = await Db.AddContainerAsync("Target Box", ReservedContainers.MainId);

        // Create 3 identical items with deterministic CreatedAt/Id tie-breaking.
        Guid first = await Db.AddItemAsync(
            "Beans",
            sourceBox,
            quantity: 2,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid tieA = Guid.Parse("00000000-0000-4000-8000-000000000010");
        Guid tieB = Guid.Parse("00000000-0000-4000-8000-000000000020");
        await using (InventoryDbContext seedContext = await Db.CreateContextAsync())
        {
            DateTimeOffset tieTime = Clock.GetUtcNow();
            seedContext.Items.AddRange(
                new Item
                {
                    Id = tieB,
                    Name = "Beans",
                    ItemTypeId = TestInventory.CannedFoodTypeId,
                    ContainerId = sourceBox,
                    Quantity = 3,
                    MinimumQuantity = 0,
                    CreatedAt = tieTime,
                    UpdatedAt = tieTime,
                },
                new Item
                {
                    Id = tieA,
                    Name = "Beans",
                    ItemTypeId = TestInventory.CannedFoodTypeId,
                    ContainerId = sourceBox,
                    Quantity = 4,
                    MinimumQuantity = 0,
                    CreatedAt = tieTime,
                    UpdatedAt = tieTime,
                });
            seedContext.ItemFieldValues.AddRange(
                new ItemFieldValue
                {
                    Id = Guid.NewGuid(),
                    ItemId = tieB,
                    FieldDefinitionId = TestInventory.BrandFieldId,
                    TextValue = "Acme",
                },
                new ItemFieldValue
                {
                    Id = Guid.NewGuid(),
                    ItemId = tieA,
                    FieldDefinitionId = TestInventory.BrandFieldId,
                    TextValue = "Acme",
                });
            await seedContext.SaveChangesAsync();
        }

        ContainerChildrenView sourceBefore = await Db.Tree.GetContainerChildrenViewAsync(sourceBox);
        VirtualItemGroup group = Assert.Single(sourceBefore.VirtualGroups);
        Assert.Equal([first, tieA, tieB], group.Members.Select(member => member.Id).ToArray());

        Clock.Advance(TimeSpan.FromMinutes(5));
        MoveVirtualGroupResult result = await Db.Inventory.MoveVirtualGroupAsync(
            sourceBox,
            group.GroupKey,
            targetBox);

        Assert.Equal(3, result.MovedItemCount);
        Assert.Equal(first, result.FirstMovedItemId);
        Assert.NotNull(result.DestinationGroupKey);
        Assert.NotEqual(group.GroupKey, result.DestinationGroupKey);

        ContainerChildrenView sourceAfter = await Db.Tree.GetContainerChildrenViewAsync(sourceBox);
        Assert.Empty(sourceAfter.Items);
        Assert.Empty(sourceAfter.VirtualGroups);

        ContainerChildrenView targetAfter = await Db.Tree.GetContainerChildrenViewAsync(targetBox);
        VirtualItemGroup movedGroup = Assert.Single(targetAfter.VirtualGroups);
        Assert.Equal(result.DestinationGroupKey, movedGroup.GroupKey);
        Assert.Equal(9, movedGroup.TotalQuantity);
        Assert.Equal([first, tieA, tieB], movedGroup.Members.Select(member => member.Id).ToArray());

        // One MovementLogEntry per moved item in CreatedAt/Id order with an intact hash chain.
        MovementLogVerification verification = await Db.MovementLog.VerifyAsync();
        Assert.True(verification.IsIntact);

        MovementLogPage page = await Db.MovementLog.GetEntriesAsync(new MovementLogQuery(Limit: 10));
        // GetEntriesAsync returns newest sequence first; sort ascending by Sequence to assert append order.
        List<MovementLogEntryView> entries = page.Entries.OrderBy(entry => entry.Sequence).ToList();
        Assert.Equal(3, entries.Count);
        Assert.Equal([first, tieA, tieB], entries.Select(entry => entry.NodeId).ToArray());
        Assert.All(entries, entry =>
        {
            Assert.Equal(NodeKind.Item, entry.NodeKind);
            Assert.Equal("Beans", entry.NodeName);
            Assert.Equal(sourceBox, entry.FromContainerId);
            Assert.Equal("Source Box", entry.FromContainerName);
            Assert.Equal(targetBox, entry.ToContainerId);
            Assert.Equal("Target Box", entry.ToContainerName);
        });
    }

    [Fact]
    public async Task MoveVirtualGroupAsync_SameContainerIsNoOp_AndInvalidRequestsAreRejectedWithoutChanges()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid disabledBoxId = await Db.AddContainerAsync("Disabled Box", ReservedContainers.MainId);
        await Db.VirtualGrouping.SetContainerModeAsync(disabledBoxId, VirtualGroupingMode.Disabled);
        Guid targetBoxId = await Db.AddContainerAsync("Target Box", ReservedContainers.MainId);

        Guid item1 = await Db.AddItemAsync("Beans", boxId, quantity: 2);
        Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.AddItemAsync("Beans", boxId, quantity: 3);
        await Db.AddItemAsync("Beans", disabledBoxId, quantity: 2);
        await Db.AddItemAsync("Beans", disabledBoxId, quantity: 3);

        VirtualItemGroup group = Assert.Single((await Db.Tree.GetContainerChildrenViewAsync(boxId)).VirtualGroups);
        string fakeKey = new string('a', 64);

        // Same-container move is a no-op with zero log entries.
        string beforeNoOp = await DatabaseSnapshot.CaptureAsync(Db);
        Clock.Advance(TimeSpan.FromMinutes(2));
        MoveVirtualGroupResult noOp = await Db.Inventory.MoveVirtualGroupAsync(boxId, group.GroupKey, boxId);
        Assert.Equal(0, noOp.MovedItemCount);
        Assert.Equal(item1, noOp.FirstMovedItemId);
        Assert.Equal(group.GroupKey, noOp.DestinationGroupKey);
        Assert.Equal(beforeNoOp, await DatabaseSnapshot.CaptureAsync(Db));

        // Invalid group key shapes
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(boxId, "", targetBoxId));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(boxId, "not-a-key", targetBoxId));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(boxId, new string('A', 64), targetBoxId));

        // Root source and Root target
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(ReservedContainers.RootId, group.GroupKey, targetBoxId));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(boxId, group.GroupKey, ReservedContainers.RootId));

        // Unknown source or target container
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(Guid.NewGuid(), group.GroupKey, targetBoxId));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(boxId, group.GroupKey, Guid.NewGuid()));

        // Disabled virtual grouping
        InventoryRuleException disabledEx = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(disabledBoxId, group.GroupKey, targetBoxId));
        Assert.Contains("Virtual grouping is not enabled", disabledEx.Message);

        // Missing group key
        InventoryRuleException missingEx = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.MoveVirtualGroupAsync(boxId, fakeKey, targetBoxId));
        Assert.Contains("not found", missingEx.Message);

        Assert.Equal(beforeNoOp, await DatabaseSnapshot.CaptureAsync(Db));
    }

    [Fact]
    public async Task MoveVirtualGroupAsync_IntoGroupingDisabledTarget_MovesItemsAndReturnsNullDestinationGroupKey()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid sourceBox = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid disabledTarget = await Db.AddContainerAsync("Disabled Target", ReservedContainers.MainId);
        await Db.VirtualGrouping.SetContainerModeAsync(disabledTarget, VirtualGroupingMode.Disabled);

        Guid item1 = await Db.AddItemAsync("Beans", sourceBox, quantity: 2);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid item2 = await Db.AddItemAsync("Beans", sourceBox, quantity: 3);

        VirtualItemGroup group = Assert.Single((await Db.Tree.GetContainerChildrenViewAsync(sourceBox)).VirtualGroups);

        MoveVirtualGroupResult result = await Db.Inventory.MoveVirtualGroupAsync(
            sourceBox,
            group.GroupKey,
            disabledTarget);

        Assert.Equal(2, result.MovedItemCount);
        Assert.Equal(item1, result.FirstMovedItemId);
        Assert.Null(result.DestinationGroupKey);

        ContainerChildrenView targetView = await Db.Tree.GetContainerChildrenViewAsync(disabledTarget);
        Assert.False(targetView.EffectiveVirtualGroupingEnabled);
        Assert.Empty(targetView.VirtualGroups);
        Assert.Equal(
            new[] { item1, item2 }.OrderBy(id => id).ToArray(),
            targetView.Items.Select(item => item.Id).OrderBy(id => id).ToArray());
    }
}
