using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Add, edit, move, remove, and duplicate for items and containers, including
/// type-change rules and copy semantics.
/// </summary>
public sealed class InventoryCrudTests : DatabaseTest
{
    [Fact]
    public async Task CreateItem_PersistsCoreAttributesAndFieldValues()
    {
        DateOnly expiry = new(2027, 4, 30);
        Guid container = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);

        Guid itemId = await Db.AddItemAsync(
            "  Beans  ",
            container,
            quantity: 2.5,
            expiryDate: expiry,
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Number(TestInventory.NetWeightFieldId, 0.4),
                TestInventory.Text(TestInventory.NotesFieldId, "Keep dry"),
            ]);

        NodeDetails details = await Db.GetNodeAsync(itemId);

        Assert.Equal(NodeKind.Item, details.Kind);
        Assert.Equal("Beans", details.Name);
        Assert.Equal(container, details.ParentContainerId);
        Assert.Equal(2.5, details.Quantity);
        Assert.Equal(expiry, details.ExpiryDate);
        Assert.Null(details.MaintenanceDate);
        Assert.Equal(3, details.FieldValues.Count);
        Assert.Equal("Acme", details.FieldValues.Single(value => value.FieldDefinitionId == TestInventory.BrandFieldId).TextValue);
        Assert.Equal(0.4, details.FieldValues.Single(value => value.FieldDefinitionId == TestInventory.NetWeightFieldId).NumberValue);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1e300)]
    public async Task CreateItem_WithInvalidQuantity_IsRejected(double quantity)
    {
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.AddItemAsync("Beans", quantity: quantity));
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateItem_WithAnOutOfRangeNumberField_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync(
                "Beans",
                fieldValues: [TestInventory.Number(TestInventory.NetWeightFieldId, 1e300)]));

        Assert.Contains("finite number", exception.Message);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateItem_PersistsTheMinimumQuantity()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        Guid itemId = await Db.AddItemAsync("Beans", box, quantity: 2, minimumQuantity: 7.5);

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal(7.5, details.MinimumQuantity);
        Assert.Equal(2, details.Quantity);
    }

    [Fact]
    public async Task CreateItem_WithoutAMinimumQuantity_DefaultsToZero()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        Assert.Equal(0, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(1e300)]
    public async Task CreateItem_WithAnInvalidMinimumQuantity_IsRejected(double minimumQuantity)
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync("Beans", minimumQuantity: minimumQuantity));
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task CreateItem_AtTheMaximumMinimumQuantity_IsAccepted()
    {
        Guid itemId = await Db.AddItemAsync(
            "Bulk rice",
            quantity: 0,
            minimumQuantity: NumericRules.MaxQuantity);

        Assert.Equal(NumericRules.MaxQuantity, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Theory]
    [InlineData(ItemKind.Note)]
    [InlineData(ItemKind.List)]
    public async Task CreateItem_WithANonZeroMinimumQuantityOnAContentKind_IsRejected(ItemKind kind)
    {
        Guid typeId = kind == ItemKind.Note ? BuiltInTypes.NoteItemTypeId : BuiltInTypes.ListItemTypeId;

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync("Content", typeId: typeId, minimumQuantity: 5));

        Assert.Contains("cannot have a minimum quantity", exception.Message);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task UpdateItem_WithANonZeroMinimumQuantityOnAnAttachmentItem_IsRejected()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            box, "manual.txt", "text/plain", new MemoryStream([1, 2, 3]));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                attachment.Id,
                "manual.txt",
                BuiltInTypes.AttachmentItemTypeId,
                box,
                1,
                null,
                null,
                [],
                MinimumQuantity: 5)));

        Assert.Contains("cannot have a minimum quantity", exception.Message);

        // NodeDetails hides the minimum for content kinds, so read the stored row.
        await using var context = await Db.CreateContextAsync();
        Item stored = await context.Items.SingleAsync(candidate => candidate.Id == attachment.Id);
        Assert.Equal(0, stored.MinimumQuantity);
    }

    [Fact]
    public async Task UpdateItem_WithASuppliedMinimumQuantity_ReplacesIt()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Beans",
            TestInventory.CannedFoodTypeId,
            ReservedContainers.UnallocatedId,
            2,
            null,
            null,
            [],
            MinimumQuantity: 9));

        Assert.Equal(9, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Fact]
    public async Task UpdateItem_WithoutAMinimumQuantity_KeepsTheStoredValue()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Renamed beans",
            TestInventory.CannedFoodTypeId,
            ReservedContainers.UnallocatedId,
            3,
            null,
            null,
            []));

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal("Renamed beans", details.Name);
        Assert.Equal(3, details.Quantity);
        Assert.Equal(7, details.MinimumQuantity);
    }

    [Fact]
    public async Task UpdateItem_WithAZeroMinimumQuantity_ClearsIt()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Beans",
            TestInventory.CannedFoodTypeId,
            ReservedContainers.UnallocatedId,
            2,
            null,
            null,
            [],
            MinimumQuantity: 0));

        Assert.Equal(0, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1e300)]
    public async Task UpdateItem_WithAnInvalidMinimumQuantity_IsRejectedAndKeepsTheStoredValue(double minimumQuantity)
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                itemId,
                "Beans",
                TestInventory.CannedFoodTypeId,
                ReservedContainers.UnallocatedId,
                2,
                null,
                null,
                [],
                MinimumQuantity: minimumQuantity)));

        Assert.Equal(7, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Fact]
    public async Task UpdateItem_ChangesNameParentQuantityAndValues()
    {
        Guid first = await Db.AddContainerAsync("First", ReservedContainers.MainId);
        Guid second = await Db.AddContainerAsync("Second", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            first,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Kidney beans",
            TestInventory.DryGoodsTypeId,
            second,
            7,
            new DateOnly(2028, 1, 31),
            new DateOnly(2028, 2, 1),
            [TestInventory.Text(TestInventory.DryGoodsBrandFieldId, "Other")],
            ConfirmTypeChange: true));

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal("Kidney beans", details.Name);
        Assert.Equal(second, details.ParentContainerId);
        Assert.Equal(7, details.Quantity);
        Assert.Equal(new DateOnly(2028, 1, 31), details.ExpiryDate);
        Assert.Equal(new DateOnly(2028, 2, 1), details.MaintenanceDate);
        Assert.Equal(TestInventory.DryGoodsTypeId, details.TypeId);
        FieldValueView value = Assert.Single(details.FieldValues);
        Assert.Equal("Other", value.TextValue);
    }

    [Fact]
    public async Task UpdateItem_WithAStaleExpectedUpdatedAt_IsRejectedAndKeepsTheStoredRow()
    {
        Guid itemId = await Db.AddItemAsync("Beans");
        NodeDetails asRead = await Db.GetNodeAsync(itemId);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Renamed first",
            TestInventory.CannedFoodTypeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                itemId,
                "Stale overwrite",
                TestInventory.CannedFoodTypeId,
                ReservedContainers.UnallocatedId,
                5,
                null,
                null,
                [],
                ExpectedUpdatedAt: asRead.UpdatedAt)));

        Assert.Contains("changed since it was read", exception.Message);

        NodeDetails unchanged = await Db.GetNodeAsync(itemId);
        Assert.Equal("Renamed first", unchanged.Name);
        Assert.Equal(1, unchanged.Quantity);
    }

    [Fact]
    public async Task UpdateItem_WithTheCurrentExpectedUpdatedAt_IsAccepted()
    {
        Guid itemId = await Db.AddItemAsync("Beans");
        NodeDetails asRead = await Db.GetNodeAsync(itemId);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Fresh edit",
            TestInventory.CannedFoodTypeId,
            ReservedContainers.UnallocatedId,
            2,
            null,
            null,
            [],
            ExpectedUpdatedAt: asRead.UpdatedAt));

        NodeDetails updated = await Db.GetNodeAsync(itemId);
        Assert.Equal("Fresh edit", updated.Name);
        Assert.Equal(2, updated.Quantity);
    }

    [Fact]
    public async Task UpdateContainer_WithAStaleExpectedUpdatedAt_IsRejectedAndKeepsTheStoredRow()
    {
        Guid containerId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        NodeDetails asRead = await Db.GetNodeAsync(containerId);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            containerId,
            "Renamed first",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
                containerId,
                "Stale overwrite",
                TestInventory.BoxContainerTypeId,
                ReservedContainers.MainId,
                [],
                ExpectedUpdatedAt: asRead.UpdatedAt)));

        Assert.Contains("changed since it was read", exception.Message);
        Assert.Equal("Renamed first", (await Db.GetNodeAsync(containerId)).Name);
    }

    [Fact]
    public async Task UpdateItem_ChangingTypeWithValues_RequiresConfirmation()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                itemId,
                "Beans",
                TestInventory.LightingTypeId,
                ReservedContainers.UnallocatedId,
                1,
                null,
                null,
                [TestInventory.Text(TestInventory.LightingModelFieldId, "Lamp")])));

        Assert.Contains("Confirm", exception.Message);

        // The failed update leaves the stored row untouched.
        NodeDetails unchanged = await Db.GetNodeAsync(itemId);
        Assert.Equal(TestInventory.CannedFoodTypeId, unchanged.TypeId);
        Assert.Equal("Acme", Assert.Single(unchanged.FieldValues).TextValue);
    }

    [Fact]
    public async Task UpdateItem_ChangingTypeWithConfirmation_ReplacesIncompatibleValues()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Torch",
            TestInventory.LightingTypeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            [TestInventory.Text(TestInventory.LightingModelFieldId, "Lamp")],
            ConfirmTypeChange: true));

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal(TestInventory.LightingTypeId, details.TypeId);
        FieldValueView value = Assert.Single(details.FieldValues);
        Assert.Equal(TestInventory.LightingModelFieldId, value.FieldDefinitionId);
        Assert.Equal("Lamp", value.TextValue);
    }

    [Fact]
    public async Task UpdateItem_ChangingTypeWithoutValues_DoesNotRequireConfirmation()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Beans",
            TestInventory.DryGoodsTypeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            []));

        Assert.Equal(TestInventory.DryGoodsTypeId, (await Db.GetNodeAsync(itemId)).TypeId);
    }

    [Fact]
    public async Task UpdateItem_MovingUnderRoot_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Inventory.UpdateItemAsync(
            new UpdateItemRequest(
                itemId,
                "Beans",
                TestInventory.CannedFoodTypeId,
                ReservedContainers.RootId,
                1,
                null,
                null,
                [])));

        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetContainerOfItemAsync(itemId));
    }

    [Fact]
    public async Task DeleteItem_RemovesTheItemAndItsFieldValues()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await Db.Inventory.DeleteItemAsync(itemId);

        await using var context = await Db.CreateContextAsync();
        Assert.Equal(0, await context.Items.CountAsync());
        Assert.Equal(0, await context.ItemFieldValues.CountAsync());
        Assert.Null(await Db.Tree.GetNodeAsync(itemId));
    }

    [Fact]
    public async Task DuplicateItem_CreatesNewIdCopiesValuesAndLeavesSourceUntouched()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            quantity: 3,
            expiryDate: new DateOnly(2027, 1, 1),
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Number(TestInventory.NetWeightFieldId, 0.4),
            ]);

        Guid copyId = await Db.Inventory.DuplicateItemAsync(itemId);

        Assert.NotEqual(itemId, copyId);

        NodeDetails source = await Db.GetNodeAsync(itemId);
        NodeDetails copy = await Db.GetNodeAsync(copyId);

        Assert.Equal("Beans (copy)", copy.Name);
        Assert.Equal(source.ParentContainerId, copy.ParentContainerId);
        Assert.Equal(source.TypeId, copy.TypeId);
        Assert.Equal(source.Quantity, copy.Quantity);
        Assert.Equal(source.ExpiryDate, copy.ExpiryDate);
        Assert.Equal(2, copy.FieldValues.Count);

        foreach (FieldValueView sourceValue in source.FieldValues)
        {
            FieldValueView copyValue = Assert.Single(
                copy.FieldValues,
                value => value.FieldDefinitionId == sourceValue.FieldDefinitionId);
            Assert.Equal(sourceValue.NumberValue, copyValue.NumberValue);
            Assert.Equal(sourceValue.TextValue, copyValue.TextValue);
        }

        Assert.Equal("Beans", source.Name);
        Assert.Equal(2, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task DuplicateItem_PreservesTheMinimumQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        Guid copyId = await Db.Inventory.DuplicateItemAsync(itemId);

        Assert.Equal(7, (await Db.GetNodeAsync(copyId)).MinimumQuantity);
        Assert.Equal(7, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Fact]
    public async Task DuplicateContainer_PreservesTheMinimumQuantityInTheSubtree()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", top);
        Guid itemId = await Db.AddItemAsync("Beans", child, quantity: 2, minimumQuantity: 7);

        Guid copyId = await Db.Inventory.DuplicateContainerAsync(top);

        NodeSummary copiedChild = Assert.Single(await Db.Tree.GetChildrenAsync(copyId));
        NodeSummary copiedItem = Assert.Single(await Db.Tree.GetChildrenAsync(copiedChild.Id));
        Assert.Equal(7, (await Db.GetNodeAsync(copiedItem.Id)).MinimumQuantity);
        Assert.Equal(7, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Fact]
    public async Task ConsumeItem_PartialConsume_PreservesTheMinimumQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10, minimumQuantity: 7);

        await Db.Inventory.ConsumeItemAsync(itemId, 2.5);

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal(7.5, details.Quantity);
        Assert.Equal(7, details.MinimumQuantity);
    }

    [Fact]
    public async Task DuplicateItem_WithAnExplicitName_UsesIt()
    {
        Guid itemId = await Db.AddItemAsync("Beans");

        Guid copyId = await Db.Inventory.DuplicateItemAsync(itemId, "Beans for winter");

        Assert.Equal("Beans for winter", (await Db.GetNodeAsync(copyId)).Name);
    }

    [Fact]
    public async Task DuplicateContainer_CopiesTheWholeSubtreeWithNewIdsAndFreshTimestamps()
    {
        Guid top = await Db.AddContainerAsync(
            "Top",
            ReservedContainers.MainId,
            TestInventory.BoxContainerTypeId,
            [TestInventory.Text(TestInventory.BoxLabelFieldId, "T-1")]);
        Guid child = await Db.AddContainerAsync(
            "Child",
            top,
            TestInventory.ShelfContainerTypeId,
            [TestInventory.Text(TestInventory.ShelfLabelFieldId, "S-1")]);
        Guid item = await Db.AddItemAsync(
            "Beans",
            child,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        DateTimeOffset originalUpdatedAt = (await Db.GetNodeAsync(top)).UpdatedAt;
        Clock.Advance(TimeSpan.FromHours(1));

        Guid copyId = await Db.Inventory.DuplicateContainerAsync(top);

        Assert.NotEqual(top, copyId);

        NodeDetails copy = await Db.GetNodeAsync(copyId);
        Assert.Equal("Top (copy)", copy.Name);
        Assert.Equal(ReservedContainers.MainId, copy.ParentContainerId);
        Assert.Equal(TestInventory.BoxContainerTypeId, copy.TypeId);
        Assert.Equal(Clock.GetUtcNow(), copy.UpdatedAt);
        Assert.Equal(Clock.GetUtcNow(), copy.CreatedAt);

        IReadOnlyList<NodeSummary> copyChildren = await Db.Tree.GetChildrenAsync(copyId);
        NodeSummary copiedChild = Assert.Single(copyChildren, row => row.Kind == NodeKind.Container);
        Assert.NotEqual(child, copiedChild.Id);
        Assert.Equal("Child", copiedChild.Name);

        IReadOnlyList<NodeSummary> copyItems = await Db.Tree.GetChildrenAsync(copiedChild.Id);
        NodeSummary copiedItem = Assert.Single(copyItems);
        Assert.NotEqual(item, copiedItem.Id);
        Assert.Equal("Beans", copiedItem.Name);

        // Field values travel with the copies, not with the source rows.
        NodeDetails copiedItemDetails = await Db.GetNodeAsync(copiedItem.Id);
        Assert.Equal("Acme", Assert.Single(copiedItemDetails.FieldValues).TextValue);
        NodeDetails copiedChildDetails = await Db.GetNodeAsync(copiedChild.Id);
        Assert.Equal("S-1", Assert.Single(copiedChildDetails.FieldValues).TextValue);

        // The source subtree is unchanged.
        NodeDetails source = await Db.GetNodeAsync(top);
        Assert.Equal("Top", source.Name);
        Assert.Equal(originalUpdatedAt, source.UpdatedAt);
        Assert.Equal("T-1", Assert.Single(source.FieldValues).TextValue);
        Assert.Equal(7, await Db.CountContainersAsync());
        Assert.Equal(2, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task DuplicateContainer_OfADeepTree_CopiesEveryLevel()
    {
        Guid level1 = await Db.AddContainerAsync("Level 1", ReservedContainers.MainId);
        Guid level2 = await Db.AddContainerAsync("Level 2", level1);
        Guid level3 = await Db.AddContainerAsync("Level 3", level2);
        await Db.AddItemAsync("Deep item", level3);

        Guid copyId = await Db.Inventory.DuplicateContainerAsync(level1);

        NodeDetails copyLevel1 = await Db.GetNodeAsync(copyId);
        NodeSummary copyLevel2 = Assert.Single(await Db.Tree.GetChildrenAsync(copyId));
        NodeSummary copyLevel3 = Assert.Single(await Db.Tree.GetChildrenAsync(copyLevel2.Id));
        NodeSummary copyItem = Assert.Single(await Db.Tree.GetChildrenAsync(copyLevel3.Id));

        Assert.Equal("Level 1 (copy)", copyLevel1.Name);
        Assert.Equal("Level 2", copyLevel2.Name);
        Assert.Equal("Level 3", copyLevel3.Name);
        Assert.Equal("Deep item", copyItem.Name);
        Assert.Equal(9, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task UpdateContainer_ChangesNameParentAndFieldValues()
    {
        Guid source = await Db.AddContainerAsync(
            "Source",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BoxLabelFieldId, "old")]);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.UnallocatedId);

        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            source,
            "Moved box",
            TestInventory.BoxContainerTypeId,
            target,
            [TestInventory.Text(TestInventory.BoxLabelFieldId, "new")]));

        NodeDetails details = await Db.GetNodeAsync(source);
        Assert.Equal("Moved box", details.Name);
        Assert.Equal(target, details.ParentContainerId);
        Assert.Equal("new", Assert.Single(details.FieldValues).TextValue);
    }

    [Fact]
    public async Task UpdateContainer_ChangingTypeWithValues_RequiresConfirmation()
    {
        Guid container = await Db.AddContainerAsync(
            "Box",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BoxLabelFieldId, "old")]);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
                container,
                "Box",
                TestInventory.ShelfContainerTypeId,
                null,
                [TestInventory.Text(TestInventory.ShelfLabelFieldId, "new")])));

        Assert.Contains("Confirm", exception.Message);

        NodeDetails unchanged = await Db.GetNodeAsync(container);
        Assert.Equal(TestInventory.BoxContainerTypeId, unchanged.TypeId);
        Assert.Equal("old", Assert.Single(unchanged.FieldValues).TextValue);
    }

    [Fact]
    public async Task UpdateContainer_WithABlankName_IsRejectedAndKeepsTheOldName()
    {
        Guid container = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
                container,
                "   ",
                TestInventory.BoxContainerTypeId,
                null,
                [])));

        Assert.Equal("Box", (await Db.GetNodeAsync(container)).Name);
    }

    [Fact]
    public async Task ConsumeItemAsync_PartialConsume_LeavesTheRemainderAndOneLogSnapshot()
    {
        Guid containerId = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            containerId,
            quantity: 10,
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Number(TestInventory.NetWeightFieldId, 0.4),
            ]);

        NodeDetails before = await Db.GetNodeAsync(itemId);
        Clock.Advance(TimeSpan.FromMinutes(30));
        DateTimeOffset consumedAt = Clock.GetUtcNow();

        ConsumeItemResult result = await Db.Inventory.ConsumeItemAsync(itemId, 2.5);

        Assert.False(result.ItemDeleted);
        Assert.Equal(7.5, result.RemainingQuantity);

        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(7.5, after.Quantity);
        Assert.Equal(before.CreatedAt, after.CreatedAt);
        Assert.Equal(consumedAt, after.UpdatedAt);
        Assert.Equal(2, after.FieldValues.Count);

        ConsumptionLogEntry entry = Assert.Single(await ReadConsumptionLogAsync());
        Assert.Equal(itemId, entry.ItemId);
        Assert.Equal("Beans", entry.ItemName);
        Assert.Equal("Canned Food", entry.TypeName);
        Assert.Equal(containerId, entry.ContainerId);
        Assert.Equal("Pantry", entry.ContainerName);
        Assert.Equal(2.5, entry.Quantity);
        Assert.Equal(consumedAt, entry.ConsumedAt);
    }

    [Fact]
    public async Task ConsumeItemAsync_PartialConsume_UpdatesTheItemButNotTheContainerTimestamp()
    {
        Guid containerId = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync("Beans", containerId, quantity: 10);
        NodeDetails containerBefore = await Db.GetNodeAsync(containerId);
        NodeDetails itemBefore = await Db.GetNodeAsync(itemId);
        Clock.Advance(TimeSpan.FromHours(1));

        await Db.Inventory.ConsumeItemAsync(itemId, 2.5);

        NodeDetails containerAfter = await Db.GetNodeAsync(containerId);
        NodeDetails itemAfter = await Db.GetNodeAsync(itemId);

        // The item's own quantity changed, so its UpdatedAt moves. The container row
        // is untouched: ordinary item edits and deletes do not bump the parent either.
        Assert.Equal(containerBefore.UpdatedAt, containerAfter.UpdatedAt);
        Assert.NotEqual(itemBefore.UpdatedAt, itemAfter.UpdatedAt);
        Assert.Equal(Clock.GetUtcNow(), itemAfter.UpdatedAt);
    }

    [Fact]
    public async Task ConsumeItemAsync_ExactConsume_DeletesTheItemAndItsFieldValues()
    {
        Guid containerId = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            containerId,
            quantity: 3,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(5));

        ConsumeItemResult result = await Db.Inventory.ConsumeItemAsync(itemId, 3);

        Assert.True(result.ItemDeleted);
        Assert.Equal(0, result.RemainingQuantity);
        Assert.Null(await Db.Tree.GetNodeAsync(itemId));

        await using var context = await Db.CreateContextAsync();
        Assert.Equal(0, await context.Items.CountAsync(item => item.Id == itemId));
        Assert.Equal(0, await context.ItemFieldValues.CountAsync(value => value.ItemId == itemId));
        ConsumptionLogEntry entry = Assert.Single(await context.ConsumptionLogEntries.ToListAsync());
        Assert.Equal(itemId, entry.ItemId);
        Assert.Equal("Beans", entry.ItemName);
        Assert.Equal(3, entry.Quantity);
    }

    [Fact]
    public async Task ConsumeItemAsync_WhenTheRemainderIsAFloatingPointCrumb_DeletesTheItem()
    {
        // 0.1 + 0.2 is not exactly 0.3 in binary floating point. The service treats
        // a remainder at or below its epsilon as consumed so no crumb row survives.
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 0.1 + 0.2);

        ConsumeItemResult result = await Db.Inventory.ConsumeItemAsync(itemId, 0.3);

        Assert.True(result.ItemDeleted);
        Assert.Null(await Db.Tree.GetNodeAsync(itemId));
        Assert.Single(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_WhenTheRemainderRoundsToTheStoredQuantity_IsRejectedAndWritesNoLogEntry()
    {
        // At the maximum quantity one ULP is about 0.000122; a quarter of that is
        // well below half an ULP, so the subtraction rounds back to the stored
        // quantity. The operation must fail instead of writing a no-op log entry.
        double ulp = Math.BitIncrement(NumericRules.MaxQuantity) - NumericRules.MaxQuantity;
        double belowHalfUlp = ulp / 4;
        Assert.Equal(NumericRules.MaxQuantity, NumericRules.MaxQuantity - belowHalfUlp);

        Guid itemId = await Db.AddItemAsync("Beans", quantity: NumericRules.MaxQuantity);
        NodeDetails before = await Db.GetNodeAsync(itemId);
        Clock.Advance(TimeSpan.FromMinutes(30));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.ConsumeItemAsync(itemId, belowHalfUlp));

        Assert.Contains("too small", exception.Message);
        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(before.Quantity, after.Quantity);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_TruncatesAndSanitisesACraftedTypeNameInTheLogSnapshot()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10);
        string craftedName = "bad\u0007" + new string('t', 10_000);
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE ItemTypes SET Name = {craftedName} WHERE Id = {TestInventory.CannedFoodTypeId}");

        await Db.Inventory.ConsumeItemAsync(itemId, 1);

        ConsumptionLogEntry entry = Assert.Single(await ReadConsumptionLogAsync());
        Assert.Equal(NameRules.MaxTypeNameLength, entry.TypeName.Length);
        Assert.StartsWith("bad\uFFFD", entry.TypeName, StringComparison.Ordinal);
        Assert.DoesNotContain('\u0007', entry.TypeName);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task ConsumeItemAsync_WithANonPositiveOrNonFiniteQuantity_IsRejected(double quantity)
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10);
        NodeDetails before = await Db.GetNodeAsync(itemId);
        Clock.Advance(TimeSpan.FromHours(1));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.ConsumeItemAsync(itemId, quantity));

        Assert.Contains("greater than zero", exception.Message);
        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(before.Quantity, after.Quantity);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_WithAQuantityAboveTheStoredQuantity_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2);
        NodeDetails before = await Db.GetNodeAsync(itemId);
        Clock.Advance(TimeSpan.FromHours(1));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.ConsumeItemAsync(itemId, 2.5));

        Assert.Contains("more than the item holds", exception.Message);
        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(2, after.Quantity);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Theory]
    [InlineData(ItemKind.Note)]
    [InlineData(ItemKind.List)]
    [InlineData(ItemKind.Attachment)]
    public async Task ConsumeItemAsync_OnAContentKind_IsRejected(ItemKind kind)
    {
        Guid containerId = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);
        Guid itemId = kind == ItemKind.Attachment
            ? (await Db.Attachments.AddAsync(
                containerId,
                "manual.txt",
                "text/plain",
                new MemoryStream([1, 2, 3]))).Id
            : await Db.AddItemAsync(
                kind == ItemKind.Note ? "Note" : "List",
                containerId,
                BuiltInTypes.ContentItemTypeId(kind));

        NodeDetails before = await Db.GetNodeAsync(itemId);
        Clock.Advance(TimeSpan.FromHours(1));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.ConsumeItemAsync(itemId, 1));

        Assert.Contains("cannot be consumed", exception.Message);
        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(before.Quantity, after.Quantity);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_WithAnUnknownItem_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.ConsumeItemAsync(Guid.NewGuid(), 1));

        Assert.Contains("not found", exception.Message);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_WhenTheDeleteFails_RollsBackTheLogAndTheQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2);
        NodeDetails before = await Db.GetNodeAsync(itemId);

        // A failed write must leave neither a decremented quantity nor a log row.
        await Db.ExecuteSqlAsync("""
            CREATE TRIGGER TR_Test_BlockItemDelete
            BEFORE DELETE ON Items
            BEGIN
                SELECT RAISE(ABORT, 'blocked for the test');
            END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => Db.Inventory.ConsumeItemAsync(itemId, 2));

        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(before.Quantity, after.Quantity);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_WhenThePartialSaveFails_RollsBackTheQuantityAndTheLog()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10);
        NodeDetails before = await Db.GetNodeAsync(itemId);

        // A partial consume keeps the item and updates its quantity, so the
        // delete-path trigger used above never fires. Block the log insert
        // instead: the decrement and the log row share one transaction, so a
        // failed save must leave both the stored quantity and the log untouched.
        await Db.ExecuteSqlAsync("""
            CREATE TRIGGER TR_Test_BlockConsumptionLogInsert
            BEFORE INSERT ON ConsumptionLogEntries
            BEGIN
                SELECT RAISE(ABORT, 'blocked for the test');
            END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => Db.Inventory.ConsumeItemAsync(itemId, 2.5));

        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal(before.Quantity, after.Quantity);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await ReadConsumptionLogAsync());
    }

    [Fact]
    public async Task ConsumeItemAsync_LogEntrySurvivesRenamingAndDeletingTheItemAndContainer()
    {
        Guid containerId = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync("Beans", containerId, quantity: 10);
        await Db.Inventory.ConsumeItemAsync(itemId, 2.5);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Kidney beans",
            TestInventory.CannedFoodTypeId,
            containerId,
            7.5,
            null,
            null,
            []));
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            containerId,
            "Cellar",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

        await Db.Inventory.DeleteItemAsync(itemId);
        await Db.Inventory.DeleteContainerAsync(containerId, ContainerDeleteMode.DeleteContents);

        Assert.Null(await Db.Tree.GetNodeAsync(itemId));
        Assert.Null(await Db.Tree.GetNodeAsync(containerId));

        ConsumptionLogEntry entry = Assert.Single(await ReadConsumptionLogAsync());
        Assert.Equal("Beans", entry.ItemName);
        Assert.Equal("Pantry", entry.ContainerName);
        Assert.Equal(2.5, entry.Quantity);
    }

    private async Task<List<ConsumptionLogEntry>> ReadConsumptionLogAsync()
    {
        await using var context = await Db.CreateContextAsync();
        return await context.ConsumptionLogEntries
            .AsNoTracking()
            .OrderBy(entry => entry.Id)
            .ToListAsync();
    }
}
