using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Type catalogues and configurable fields: seeding, user types, field rules,
/// value ownership, and deletion protection.
/// </summary>
public sealed class InventoryTypeTests : DatabaseTest
{
    [Fact]
    public async Task SeededItemTypes_MatchTheBuiltInCatalogue_AndAreNeverSelectableAsContainers()
    {
        IReadOnlyList<ItemTypeDetails> itemTypes = await Db.Types.GetItemTypesAsync();

        Assert.Equal(BuiltInTypes.ItemTypes.Count, itemTypes.Count);
        Assert.All(itemTypes, type => Assert.True(type.IsBuiltIn));
        Assert.Equal(
            BuiltInTypes.ItemTypes.Select(type => type.Kind).OrderBy(kind => kind),
            itemTypes.Select(type => type.Kind).OrderBy(kind => kind));
        Assert.Contains(itemTypes, type => type.Name == "Canned Food" && type.Kind == ItemKind.Food);
        Assert.Contains(itemTypes, type => type.Name == "Fire Safety" && type.Kind == ItemKind.Equipment);

        IReadOnlyList<ContainerTypeDetails> containerTypes = await Db.Types.GetContainerTypesAsync();
        Assert.Equal(BuiltInTypes.ContainerTypes.Count, containerTypes.Count);
        Assert.All(containerTypes, type => Assert.False(type.IsSystem));
        Assert.DoesNotContain(containerTypes, type => type.Name == ReservedContainerTypes.RootName);
        Assert.DoesNotContain(containerTypes, type => type.Name == ReservedContainerTypes.UnallocatedName);
    }

    [Fact]
    public async Task SeededCannedFood_HasItsDocumentedDefaultFields()
    {
        IReadOnlyList<ItemTypeDetails> types = await Db.Types.GetItemTypesAsync();
        ItemTypeDetails cannedFood = Assert.Single(types, type => type.Name == "Canned Food");

        Assert.Equal(3, cannedFood.Fields.Count);
        Assert.Equal(
            ["Brand", "Net weight (kg)", "Notes"],
            cannedFood.Fields.Select(field => field.Name).ToArray());
        Assert.Equal(
            [FieldType.String, FieldType.Number, FieldType.Text],
            cannedFood.Fields.Select(field => field.FieldType).ToArray());
        Assert.Equal([0, 1, 2], cannedFood.Fields.Select(field => field.DisplayOrder).ToArray());
        Assert.All(cannedFood.Fields, field => Assert.False(field.IsRequired));
    }

    [Fact]
    public async Task SaveItemType_CreatesAUserTypeWithOrderedFields_ThatCanBeUsedImmediately()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(null, "Style", FieldType.String, false, 1, "IPA, stout"),
                new FieldDefinitionRequest(null, "ABV", FieldType.Number, true, 0, null),
                new FieldDefinitionRequest(null, "Tasting notes", FieldType.Text, false, 2, null),
            ]));

        ItemTypeDetails type = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            row => row.Id == typeId);

        Assert.Equal("Homebrew", type.Name);
        Assert.False(type.IsBuiltIn);
        Assert.Equal(ItemKind.Food, type.Kind);
        Assert.Equal(["ABV", "Style", "Tasting notes"], type.Fields.Select(field => field.Name).ToArray());
        Assert.Equal([0, 1, 2], type.Fields.Select(field => field.DisplayOrder).ToArray());

        Guid itemId = await Db.AddItemAsync(
            "Stout",
            typeId: typeId,
            fieldValues:
            [
                TestInventory.Number(type.Fields[0].Id, 6.2),
                TestInventory.Text(type.Fields[1].Id, "Stout"),
                TestInventory.Text(type.Fields[2].Id, "Coffee and chocolate"),
            ]);

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal(typeId, details.TypeId);
        Assert.Equal(3, details.FieldValues.Count);
        Assert.Equal(6.2, details.FieldValues.Single(value => value.Name == "ABV").NumberValue);
        Assert.Equal("Coffee and chocolate", details.FieldValues.Single(value => value.Name == "Tasting notes").TextValue);
    }

    [Fact]
    public async Task SaveTypes_DefaultIconKeysByKind_AndPreserveOrReplaceThemOnUpdate()
    {
        Guid foodId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Food stores",
            ItemKind.Food,
            []));
        Guid equipmentId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear stores",
            ItemKind.Equipment,
            []));
        Guid containerId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Vault",
            []));

        ItemTypeDetails food = Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == foodId);
        ItemTypeDetails equipment = Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == equipmentId);
        ContainerTypeDetails container = Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Id == containerId);

        Assert.Equal("can", food.IconKey);
        Assert.Equal("package", equipment.IconKey);
        Assert.Equal("box", container.IconKey);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            foodId,
            "Food stores",
            ItemKind.Food,
            [],
            IconKey: "tent"));
        Assert.Equal(
            "tent",
            Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == foodId).IconKey);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            foodId,
            "Food stores",
            ItemKind.Food,
            []));
        Assert.Equal(
            "tent",
            Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == foodId).IconKey);

        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            containerId,
            "Vault",
            [],
            IconKey: "shelf"));
        Assert.Equal(
            "shelf",
            Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Id == containerId).IconKey);

        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            containerId,
            "Vault",
            []));
        Assert.Equal(
            "shelf",
            Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Id == containerId).IconKey);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            foodId,
            "Food stores",
            ItemKind.Food,
            [],
            UseAutomaticIcon: true));
        Assert.Null(
            Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == foodId).IconKey);

        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            containerId,
            "Vault",
            [],
            UseAutomaticIcon: true));
        Assert.Null(
            Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Id == containerId).IconKey);
    }

    [Fact]
    public async Task SaveTypes_RejectsUnknownIconKeys_ForItemsAndContainers()
    {
        InventoryRuleException itemException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                null,
                "Bad icon item",
                ItemKind.Food,
                [],
                IconKey: "not-an-icon")));
        Assert.Contains("not a known type icon", itemException.Message);
        Assert.DoesNotContain(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Bad icon item");

        InventoryRuleException emptyItemException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                null,
                "Empty icon item",
                ItemKind.Food,
                [],
                IconKey: "")));
        Assert.Contains("Choose an icon", emptyItemException.Message);

        InventoryRuleException containerException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
                null,
                "Bad icon container",
                [],
                IconKey: "not-an-icon")));
        Assert.Contains("not a known type icon", containerException.Message);
        Assert.DoesNotContain(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Name == "Bad icon container");
    }

    [Fact]
    public async Task SaveBuiltInType_CanChangeItsIcon()
    {
        ItemTypeDetails cannedFood = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            cannedFood.Id,
            cannedFood.Name,
            cannedFood.Kind,
            cannedFood.Fields
                .Select(field => new FieldDefinitionRequest(
                    field.Id,
                    field.Name,
                    field.FieldType,
                    field.IsRequired,
                    field.DisplayOrder,
                    field.HelpText))
                .ToList(),
            IconKey: "tent"));

        Assert.Equal(
            "tent",
            Assert.Single(
                await Db.Types.GetItemTypesAsync(),
                type => type.Id == cannedFood.Id).IconKey);
    }

    [Fact]
    public async Task SaveItemType_WithADuplicateFieldNameIgnoringCase_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                null,
                "Duplicates",
                ItemKind.Equipment,
                [
                    new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null),
                    new FieldDefinitionRequest(null, "model", FieldType.String, false, 1, null),
                ])));

        Assert.Contains("more than once", exception.Message);
        Assert.DoesNotContain(await Db.Types.GetItemTypesAsync(), type => type.Name == "Duplicates");
    }

    [Fact]
    public async Task SaveItemType_WithANonAsciiCaseVariantName_IsRejected()
    {
        // SQLite's NOCASE index folds ASCII only, so "Äpfel" and "äpfel" both fit
        // the unique index. The service must reject the duplicate with managed
        // OrdinalIgnoreCase semantics before the database does.
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(null, "Äpfel", ItemKind.Food, []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(null, "äpfel", ItemKind.Food, [])));

        Assert.Contains("already exists", exception.Message);
        Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Name == "Äpfel");
    }

    [Fact]
    public async Task SaveContainerType_WithANonAsciiCaseVariantName_IsRejected()
    {
        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(null, "Kiste Ä", []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(null, "Kiste ä", [])));

        Assert.Contains("already exists", exception.Message);
        Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Name == "Kiste Ä");
    }

    [Fact]
    public async Task SaveContainerType_CreatesAUserTypeWithFields_ThatCanBeUsedImmediately()
    {
        Guid typeId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Cave",
            [
                new FieldDefinitionRequest(null, "Temperature", FieldType.Number, true, 0, null),
                new FieldDefinitionRequest(null, "Notes", FieldType.Text, false, 1, null),
            ]));

        ContainerTypeDetails type = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            row => row.Id == typeId);

        Assert.Equal("Cave", type.Name);
        Assert.False(type.IsBuiltIn);
        Assert.Equal(2, type.Fields.Count);

        Guid containerId = await Db.AddContainerAsync(
            "Root cellar",
            ReservedContainers.MainId,
            typeId,
            [
                TestInventory.Number(type.Fields[0].Id, 12),
                TestInventory.Text(type.Fields[1].Id, "Dirt floor"),
            ]);

        NodeDetails details = await Db.GetNodeAsync(containerId);
        Assert.Equal(typeId, details.TypeId);
        Assert.Equal(2, details.FieldValues.Count);

        // The new type is now selectable but cannot be deleted while in use.
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.DeleteContainerTypeAsync(typeId));
        Assert.Contains("still used", exception.Message);
    }

    [Fact]
    public async Task RenameField_KeepsExistingValues()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Guid fieldId = type.Fields[0].Id;

        Guid itemId = await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(fieldId, "TRX-1")]);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(fieldId, "Model number", FieldType.String, false, 0, null)]));

        NodeDetails details = await Db.GetNodeAsync(itemId);
        FieldValueView value = Assert.Single(details.FieldValues);
        Assert.Equal("Model number", value.Name);
        Assert.Equal("TRX-1", value.TextValue);
    }

    [Fact]
    public async Task RenameType_KeepsValuesAndUpdatesTheDisplayedTypeName()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Guid itemId = await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(type.Fields[0].Id, "TRX-1")]);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Field gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(type.Fields[0].Id, "Model", FieldType.String, false, 0, null)]));

        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Equal("Field gear", details.TypeName);
        Assert.Equal("TRX-1", Assert.Single(details.FieldValues).TextValue);
    }

    [Fact]
    public async Task ChangeFieldType_WithValues_IsRejected_AndAllowedOnceTheValuesAreGone()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Guid fieldId = type.Fields[0].Id;
        Guid itemId = await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(fieldId, "TRX-1")]);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                typeId,
                "Gear",
                ItemKind.Equipment,
                [new FieldDefinitionRequest(fieldId, "Model", FieldType.Text, false, 0, null)])));

        Assert.Contains("cannot change type", exception.Message);
        ItemTypeDetails unchanged = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Assert.Equal(FieldType.String, unchanged.Fields[0].FieldType);

        await Db.Inventory.DeleteItemAsync(itemId);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(fieldId, "Model", FieldType.Text, false, 0, null)]));

        ItemTypeDetails changed = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Assert.Equal(FieldType.Text, changed.Fields[0].FieldType);
    }

    [Fact]
    public async Task RemoveField_RequiresConfirmation_AndThenDeletesItsValues()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Guid fieldId = type.Fields[0].Id;
        Guid itemId = await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(fieldId, "TRX-1")]);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                typeId,
                "Gear",
                ItemKind.Equipment,
                [])));

        Assert.Contains("Confirm", exception.Message);
        Assert.Equal("TRX-1", Assert.Single((await Db.GetNodeAsync(itemId)).FieldValues).TextValue);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Gear",
            ItemKind.Equipment,
            [],
            ConfirmRemoveFields: true));

        ItemTypeDetails updated = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Assert.Empty(updated.Fields);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Equal(0, await context.ItemFieldValues.CountAsync());
        Assert.Equal(0, await context.ItemFieldDefinitions.CountAsync(definition => definition.Id == fieldId));
    }

    [Fact]
    public async Task RequiredField_MustBeSuppliedWhenCreatingARecord()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Serial", FieldType.String, true, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync("Radio", typeId: typeId));
        Assert.Contains("Serial", exception.Message);
        Assert.Contains("required", exception.Message);

        Guid itemId = await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(type.Fields[0].Id, "SN-1")]);
        Assert.Equal("SN-1", Assert.Single((await Db.GetNodeAsync(itemId)).FieldValues).TextValue);
    }

    [Fact]
    public async Task NewlyRequiredField_OnAnExistingRecord_SurfacesValidationWithoutInventingData()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Serial", FieldType.String, false, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Guid itemId = await Db.AddItemAsync("Radio", typeId: typeId);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(type.Fields[0].Id, "Serial", FieldType.String, true, 0, null)]));

        // Reading never invents a value and never fails.
        NodeDetails details = await Db.GetNodeAsync(itemId);
        Assert.Empty(details.FieldValues);

        // Editing the record now fails validation until the field is supplied.
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
                itemId,
                "Radio",
                typeId,
                ReservedContainers.UnallocatedId,
                1,
                null,
                null,
                [])));
        Assert.Contains("Serial", exception.Message);

        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Radio",
            typeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            [TestInventory.Text(type.Fields[0].Id, "SN-2")]));

        Assert.Equal("SN-2", Assert.Single((await Db.GetNodeAsync(itemId)).FieldValues).TextValue);
    }

    [Fact]
    public async Task DeleteItemType_IsBlockedWhileUsed_AndRemovesDefinitionsOnceEmpty()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        Guid itemId = await Db.AddItemAsync("Radio", typeId: typeId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.DeleteItemTypeAsync(typeId));
        Assert.Contains("still used", exception.Message);

        await Db.Inventory.DeleteItemAsync(itemId);
        await Db.Types.DeleteItemTypeAsync(typeId);

        Assert.DoesNotContain(await Db.Types.GetItemTypesAsync(), type => type.Id == typeId);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Equal(0, await context.ItemFieldDefinitions.CountAsync(definition => definition.ItemTypeId == typeId));
    }

    [Fact]
    public async Task SaveItemType_WhenAFieldWasAddedSinceTheRemovalSetWasApproved_IsRejectedAndRemovesNothing()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(null, "ABV", FieldType.Number, false, 0, null),
                new FieldDefinitionRequest(null, "Notes", FieldType.Text, false, 1, null),
            ]));

        ItemTypeDetails stored = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        FieldDefinitionDetails abv = Assert.Single(stored.Fields, field => field.Name == "ABV");
        FieldDefinitionDetails notes = Assert.Single(stored.Fields, field => field.Name == "Notes");

        Guid itemId = await Db.AddItemAsync(
            "Stout",
            typeId: typeId,
            fieldValues: [TestInventory.Text(notes.Id, "Coffee and chocolate")]);

        // Another writer adds a field after the caller read the type and approved
        // removing "Notes" only.
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(abv.Id, "ABV", FieldType.Number, false, 0, null),
                new FieldDefinitionRequest(notes.Id, "Notes", FieldType.Text, false, 1, null),
                new FieldDefinitionRequest(null, "Batch", FieldType.String, false, 2, null),
            ]));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                typeId,
                "Homebrew",
                ItemKind.Food,
                [new FieldDefinitionRequest(abv.Id, "ABV", FieldType.Number, false, 0, null)],
                ConfirmRemoveFields: true,
                ExpectedRemovedFieldIds: [notes.Id])));

        Assert.Contains("approved", exception.Message);

        ItemTypeDetails after = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Assert.Equal(3, after.Fields.Count);
        Assert.Contains(after.Fields, field => field.Id == notes.Id);
        Assert.Contains(after.Fields, field => field.Name == "Batch");

        // Nothing was removed, so the value the refused removal would have taken
        // with it is still there.
        Assert.Equal("Coffee and chocolate", Assert.Single((await Db.GetNodeAsync(itemId)).FieldValues).TextValue);
    }

    [Fact]
    public async Task SaveContainerType_WithTheApprovedRemovalSet_RemovesExactlyThoseFields()
    {
        Guid typeId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Sample tray",
            [
                new FieldDefinitionRequest(null, "Label", FieldType.String, false, 0, null),
                new FieldDefinitionRequest(null, "Notes", FieldType.Text, false, 1, null),
            ]));

        ContainerTypeDetails stored = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            row => row.Id == typeId);
        FieldDefinitionDetails label = Assert.Single(stored.Fields, field => field.Name == "Label");
        Guid notesId = Assert.Single(stored.Fields, field => field.Name == "Notes").Id;

        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            typeId,
            "Sample tray",
            [new FieldDefinitionRequest(label.Id, "Label", FieldType.String, false, 0, null)],
            ConfirmRemoveFields: true,
            ExpectedRemovedFieldIds: [notesId]));

        ContainerTypeDetails after = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            row => row.Id == typeId);
        Assert.Equal(label.Id, Assert.Single(after.Fields).Id);
    }

    [Fact]
    public async Task BuiltInTypes_CannotBeDeleted_ButCanGainFields()
    {
        ItemTypeDetails cannedFood = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");

        InventoryRuleException itemException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.DeleteItemTypeAsync(cannedFood.Id));
        Assert.Contains("Built-in", itemException.Message);

        ContainerTypeDetails box = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Name == "Box");

        InventoryRuleException containerException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.DeleteContainerTypeAsync(box.Id));
        Assert.Contains("Built-in", containerException.Message);

        List<FieldDefinitionRequest> fields = box.Fields
            .Select(field => new FieldDefinitionRequest(
                field.Id,
                field.Name,
                field.FieldType,
                field.IsRequired,
                field.DisplayOrder,
                field.HelpText))
            .ToList();
        fields.Add(new FieldDefinitionRequest(null, "Shelf code", FieldType.String, false, 3, null));

        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(box.Id, box.Name, fields));

        ContainerTypeDetails updated = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Id == box.Id);
        Assert.Contains(updated.Fields, field => field.Name == "Shelf code");
        Assert.True(updated.IsBuiltIn);
    }

    [Fact]
    public async Task ReservedContainerTypes_CannotBeEditedOrDeleted()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(() =>
            Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
                ReservedContainerTypes.RootId,
                "Renamed root type",
                [])));

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.DeleteContainerTypeAsync(ReservedContainerTypes.RootId));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.DeleteContainerTypeAsync(ReservedContainerTypes.UnallocatedId));
    }

    [Fact]
    public async Task ContainerType_CannotBeUsedForAnItem_AndItemTypeCannotBeUsedForAContainer()
    {
        InventoryRuleException itemException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync("Boxed", typeId: TestInventory.BoxContainerTypeId));
        Assert.Contains("item type", itemException.Message);

        InventoryRuleException containerException = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddContainerAsync("Canned", typeId: TestInventory.CannedFoodTypeId));
        Assert.Contains("container type", containerException.Message);
    }

    [Fact]
    public async Task FieldValue_FromAnotherType_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync(
                "Rice",
                typeId: TestInventory.DryGoodsTypeId,
                fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]));

        Assert.Contains("does not belong", exception.Message);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task DuplicateFieldValueForTheSameOwner_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync(
                "Beans",
                fieldValues:
                [
                    TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                    TestInventory.Text(TestInventory.BrandFieldId, "Other"),
                ]));

        Assert.Contains("more than once", exception.Message);
    }

    [Fact]
    public async Task FieldValueShape_MustMatchTheDefinitionType()
    {
        InventoryRuleException numberError = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync(
                "Beans",
                fieldValues: [TestInventory.Text(TestInventory.NetWeightFieldId, "heavy")]));
        Assert.Contains("expects a number", numberError.Message);

        InventoryRuleException textError = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.AddItemAsync(
                "Beans",
                fieldValues: [TestInventory.Number(TestInventory.BrandFieldId, 5)]));
        Assert.Contains("expects text", textError.Message);

        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task HasValues_TracksWhetherAFieldMayStillChangeType()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        ItemTypeDetails before = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Assert.False(before.Fields[0].HasValues);

        await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(before.Fields[0].Id, "TRX-1")]);

        ItemTypeDetails after = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        Assert.True(after.Fields[0].HasValues);
    }

    [Theory]
    [InlineData(ItemKind.Note)]
    [InlineData(ItemKind.List)]
    [InlineData(ItemKind.Attachment)]
    public async Task SaveItemType_UserCreatedTypeWithAContentKind_IsRejected(ItemKind kind)
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                null,
                "Reserved kind type",
                kind,
                [])));

        Assert.Contains("reserved kinds", exception.Message);
        Assert.DoesNotContain(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Reserved kind type");
    }

    [Fact]
    public async Task SaveItemType_BuiltInContentKindCannotChangeToFood()
    {
        ItemTypeDetails note = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == BuiltInTypes.NoteItemTypeId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                note.Id,
                note.Name,
                ItemKind.Food,
                [])));

        Assert.Contains("built-in type", exception.Message);
        Assert.Equal(
            ItemKind.Note,
            Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == note.Id).Kind);
    }

    [Fact]
    public async Task SaveItemType_UserTypeCannotChangeToAContentKind()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                typeId,
                "Gear",
                ItemKind.List,
                [])));

        Assert.Contains("content kind", exception.Message);
        Assert.Equal(
            ItemKind.Equipment,
            Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == typeId).Kind);
    }

    [Fact]
    public async Task SaveItemType_BuiltInFoodCannotChangeToEquipment()
    {
        ItemTypeDetails food = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == TestInventory.CannedFoodTypeId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
                food.Id,
                food.Name,
                ItemKind.Equipment,
                [])));

        Assert.Contains("built-in type", exception.Message);
        Assert.Equal(
            ItemKind.Food,
            Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == food.Id).Kind);
    }
}
