using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The item and container editors behind the dialogs: dynamic field rows,
/// kind filtering, validation, type switching, save/cancel, and error handling.
/// No Avalonia control is created.
/// </summary>
public sealed class EditorViewModelTests : DatabaseTest
{
    [Fact]
    public async Task ItemEditor_RendersOneRowPerFieldWithTheDefinitionType()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();

        Assert.Equal(["Brand", "Net weight (kg)", "Notes"], editor.FieldRows.Select(row => row.Name).ToArray());
        Assert.True(editor.FieldRows[0].IsString);
        Assert.True(editor.FieldRows[1].IsNumber);
        Assert.True(editor.FieldRows[2].IsMultiline);
        Assert.All(editor.FieldRows, row => Assert.False(row.IsRequired));
        Assert.Equal("Add item", editor.Title);
        Assert.False(editor.IsEdit);
    }

    [Fact]
    public async Task ItemEditor_KindsFilterTheAvailableTypes()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);

        Assert.NotEmpty(editor.ItemTypes);
        Assert.All(editor.ItemTypes, type => Assert.Equal(ItemKind.Equipment, type.Kind));
        Assert.NotNull(editor.SelectedItemType);
        Assert.Equal(ItemKind.Equipment, editor.SelectedItemType!.Kind);
        Assert.Equal(["Model", "Notes"], editor.FieldRows.Select(row => row.Name).ToArray());

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Food);

        Assert.All(editor.ItemTypes, type => Assert.Equal(ItemKind.Food, type.Kind));
    }

    [Fact]
    public async Task ItemEditor_ValidatesNameTypeParentAndQuantity()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        editor.Name = string.Empty;
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("Name is required", editor.ValidationMessage);
        Assert.True(editor.HasValidationMessage);
        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.Equal(0, await Db.CountItemsAsync());

        editor.Name = "Beans";
        editor.Quantity = null;
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.Contains("Quantity", editor.ValidationMessage);
        Assert.Null(closed);
    }

    [Fact]
    public async Task ItemEditor_Save_CreatesTheItemAndClosesWithASaveResult()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync(fieldValues:
            [
                ("Brand", "Acme", (double?)null),
                ("Net weight (kg)", null, 0.4),
                ("Notes", "Keep dry", null),
            ]);
        editor.Quantity = 2.5m;
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.NotNull(editor.Result);
        Assert.True(editor.Result!.IsNew);
        Assert.Equal(ReservedContainers.UnallocatedId, editor.Result.ParentContainerId);

        NodeDetails details = await Db.GetNodeAsync(editor.Result.NodeId);
        Assert.Equal("Beans", details.Name);
        Assert.Equal(2.5, details.Quantity);
        Assert.Equal(3, details.FieldValues.Count);
        Assert.Equal("Acme", details.FieldValues.Single(value => value.Name == "Brand").TextValue);
    }

    [Fact]
    public async Task ItemEditor_Save_RequestsCloseOnlyAfterSavingStops()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        bool? savingWhenClosed = null;
        editor.CloseRequested += saved =>
        {
            savingWhenClosed = editor.IsSaving;
            Assert.True(saved);
        };

        await editor.SaveCommand.ExecuteAsync(null);

        // The window cancels a close while IsSaving is true, so the request must
        // be raised after the finally block resets it or the dialog never closes.
        Assert.False(savingWhenClosed);
        Assert.NotNull(editor.Result);
    }

    [Fact]
    public async Task ItemEditor_WhenTheServiceRejectsTheSave_StaysOpenWithTheMessage()
    {
        IReadOnlyList<ParentOption> parents = [.. await GetParentOptionsAsync(), new ParentOption(Guid.NewGuid(), "Missing", null, false)];
        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            parents,
            existing: null,
            parents[^1].Id)
        {
            Name = "Beans",
        };
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.Contains("parent container was not found", editor.ValidationMessage);
        Assert.False(editor.IsSaving);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task ItemEditor_TypeSwitch_KeepsValuesThatStillExistAndWarnsBeforeDiscarding()
    {
        FakeConfirmationService confirmations = new();
        ItemEditorViewModel editor = await CreateItemEditorAsync(confirmations: confirmations);
        FieldValueRowViewModel brandRow = Assert.Single(editor.FieldRows, row => row.Name == "Brand");
        brandRow.TextValue = "Acme";

        ItemTypeDetails dryGoods = editor.ItemTypes.Single(type => type.Name == "Dry Goods");
        ItemTypeDetails cannedFood = editor.ItemTypes.Single(type => type.Name == "Canned Food");

        editor.SelectedItemType = dryGoods;

        Assert.True(editor.HasDiscardWarning);
        Assert.Contains("Brand", editor.DiscardWarning);
        Assert.Equal(["Brand", "Net weight (kg)", "Notes"], editor.FieldRows.Select(row => row.Name).ToArray());
        Assert.DoesNotContain(editor.FieldRows, row => row.TextValue == "Acme");

        editor.SelectedItemType = cannedFood;

        Assert.False(editor.HasDiscardWarning);
        Assert.Equal("Acme", editor.FieldRows.Single(row => row.Name == "Brand").TextValue);

        // Switching away again and cancelling the discard prompt saves nothing.
        editor.SelectedItemType = dryGoods;
        confirmations.Answers.Enqueue(false);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Equal(0, await Db.CountItemsAsync());
        Assert.Single(confirmations.Confirmations);

        // Confirming saves the item as Dry Goods without the discarded value.
        confirmations.Answers.Enqueue(true);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        NodeDetails details = await Db.GetNodeAsync(editor.Result!.NodeId);
        Assert.Equal(TestInventory.DryGoodsTypeId, details.TypeId);
        Assert.Empty(details.FieldValues);
    }

    [Fact]
    public async Task ItemEditor_OffersUserTypesAndRendersTheirFieldsImmediately()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Homebrew",
            ItemKind.Equipment,
            [
                new FieldDefinitionRequest(null, "ABV", FieldType.Number, true, 0, null),
                new FieldDefinitionRequest(null, "Style", FieldType.String, false, 1, null),
                new FieldDefinitionRequest(null, "Tasting", FieldType.Text, false, 2, null),
            ]));

        ItemEditorViewModel editor = await CreateItemEditorAsync();
        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);

        ItemTypeDetails userType = Assert.Single(editor.ItemTypes, type => type.Id == typeId);
        editor.SelectedItemType = userType;

        Assert.Equal(["ABV", "Style", "Tasting"], editor.FieldRows.Select(row => row.Name).ToArray());
        Assert.True(editor.FieldRows[0].IsNumber);
        Assert.True(editor.FieldRows[0].IsRequired);
        Assert.True(editor.FieldRows[1].IsString);
        Assert.True(editor.FieldRows[2].IsMultiline);

        editor.Name = "Stout";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Complete the required fields.", editor.ValidationMessage);
        Assert.Contains(
            "ABV is required.",
            editor.FieldRows.Single(row => row.Name == "ABV").ValidationError);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task ItemEditor_Cancel_ClosesWithoutSaving()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        editor.Name = "Beans";
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        editor.CancelCommand.Execute(null);

        Assert.False(closed);
        Assert.Null(editor.Result);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task ItemEditor_EditingAnExistingItem_LoadsAllValuesAndDates()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            quantity: 4,
            expiryDate: new DateOnly(2027, 5, 1),
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        NodeDetails details = await Db.GetNodeAsync(itemId);
        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value);

        Assert.True(editor.IsEdit);
        Assert.Equal("Edit item", editor.Title);
        Assert.Equal("Beans", editor.Name);
        Assert.Equal(4m, editor.Quantity);
        Assert.Equal(new DateOnly(2027, 5, 1), DateOnly.FromDateTime(editor.ExpiryDate!.Value.DateTime));
        Assert.Equal("Acme", editor.FieldRows.Single(row => row.Name == "Brand").TextValue);
        Assert.Equal(ReservedContainers.MainId, editor.SelectedParent!.Id);
    }

    [Fact]
    public async Task ItemEditor_EditingAnItemWithBothDates_EnablesBothClearCommands()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            quantity: 4,
            expiryDate: new DateOnly(2027, 5, 1),
            maintenanceDate: new DateOnly(2026, 12, 1));

        ItemEditorViewModel editor = await CreateExistingItemEditorAsync(itemId);

        Assert.True(editor.HasExpiryDate);
        Assert.True(editor.HasMaintenanceDate);
        Assert.True(editor.CanClearExpiryDate);
        Assert.True(editor.CanClearMaintenanceDate);
    }

    [Fact]
    public async Task ItemEditor_ClearExpiryDate_LeavesTheMaintenanceDateUntouched()
    {
        DateOnly maintenanceDate = new(2026, 12, 1);
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            expiryDate: new DateOnly(2027, 5, 1),
            maintenanceDate: maintenanceDate);
        ItemEditorViewModel editor = await CreateExistingItemEditorAsync(itemId);

        editor.ClearExpiryDateCommand.Execute(null);

        Assert.Null(editor.ExpiryDate);
        Assert.False(editor.HasExpiryDate);
        Assert.False(editor.CanClearExpiryDate);
        Assert.Equal(maintenanceDate, DateOnly.FromDateTime(editor.MaintenanceDate!.Value.DateTime));
        Assert.True(editor.HasMaintenanceDate);
        Assert.True(editor.CanClearMaintenanceDate);
    }

    [Fact]
    public async Task ItemEditor_ClearMaintenanceDate_LeavesTheExpiryDateUntouched()
    {
        DateOnly expiryDate = new(2027, 5, 1);
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            expiryDate: expiryDate,
            maintenanceDate: new DateOnly(2026, 12, 1));
        ItemEditorViewModel editor = await CreateExistingItemEditorAsync(itemId);

        editor.ClearMaintenanceDateCommand.Execute(null);

        Assert.Null(editor.MaintenanceDate);
        Assert.False(editor.HasMaintenanceDate);
        Assert.False(editor.CanClearMaintenanceDate);
        Assert.Equal(expiryDate, DateOnly.FromDateTime(editor.ExpiryDate!.Value.DateTime));
        Assert.True(editor.HasExpiryDate);
        Assert.True(editor.CanClearExpiryDate);
    }

    [Fact]
    public async Task ItemEditor_SaveAfterClearingBothDates_PersistsNullsAndKeepsTheRest()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            quantity: 4,
            expiryDate: new DateOnly(2027, 5, 1),
            maintenanceDate: new DateOnly(2026, 12, 1));
        ItemEditorViewModel editor = await CreateExistingItemEditorAsync(itemId);
        editor.ClearExpiryDateCommand.Execute(null);
        editor.ClearMaintenanceDateCommand.Execute(null);

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(itemId);
        Assert.Null(saved.ExpiryDate);
        Assert.Null(saved.MaintenanceDate);
        Assert.Equal("Beans", saved.Name);
        Assert.Equal(4, saved.Quantity);
        Assert.Equal(TestInventory.CannedFoodTypeId, saved.TypeId);
    }

    [Fact]
    public async Task ItemEditor_ExistingItem_ShowsTheStoredMinimumQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        ItemEditorViewModel editor = await CreateExistingItemEditorAsync(itemId);

        Assert.Equal(7m, editor.MinimumQuantity);
    }

    [Fact]
    public async Task ItemEditor_Save_PersistsTheMinimumQuantity()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);
        ItemEditorViewModel editor = await CreateExistingItemEditorAsync(itemId);
        editor.MinimumQuantity = 9m;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        Assert.Equal(9, (await Db.GetNodeAsync(itemId)).MinimumQuantity);
    }

    [Fact]
    public async Task ItemEditor_ValidatesANegativeMinimumQuantity()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        editor.MinimumQuantity = -1m;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("Minimum quantity", editor.ValidationMessage);
        Assert.Null(editor.Result);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task ItemEditor_ValidatesAMissingMinimumQuantity()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        editor.MinimumQuantity = null;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("Minimum quantity", editor.ValidationMessage);
        Assert.Null(editor.Result);
        Assert.Equal(0, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task ItemEditor_ChangingAnExpiryDate_RaisesTheHasAndCanClearNotifications()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        List<string> changed = [];
        editor.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName is not null)
            {
                changed.Add(eventArgs.PropertyName);
            }
        };

        editor.ExpiryDate = new DateTimeOffset(2027, 5, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Contains(nameof(ItemEditorViewModel.HasExpiryDate), changed);
        Assert.Contains(nameof(ItemEditorViewModel.CanClearExpiryDate), changed);
        Assert.DoesNotContain(nameof(ItemEditorViewModel.HasMaintenanceDate), changed);

        changed.Clear();
        editor.ClearExpiryDateCommand.Execute(null);

        Assert.Contains(nameof(ItemEditorViewModel.HasExpiryDate), changed);
        Assert.Contains(nameof(ItemEditorViewModel.CanClearExpiryDate), changed);
        Assert.DoesNotContain(nameof(ItemEditorViewModel.HasMaintenanceDate), changed);
    }

    [Fact]
    public async Task ItemEditor_ChangingAMaintenanceDate_RaisesTheHasAndCanClearNotifications()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        List<string> changed = [];
        editor.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName is not null)
            {
                changed.Add(eventArgs.PropertyName);
            }
        };

        editor.MaintenanceDate = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Contains(nameof(ItemEditorViewModel.HasMaintenanceDate), changed);
        Assert.Contains(nameof(ItemEditorViewModel.CanClearMaintenanceDate), changed);
        Assert.DoesNotContain(nameof(ItemEditorViewModel.HasExpiryDate), changed);

        changed.Clear();
        editor.ClearMaintenanceDateCommand.Execute(null);

        Assert.Contains(nameof(ItemEditorViewModel.HasMaintenanceDate), changed);
        Assert.Contains(nameof(ItemEditorViewModel.CanClearMaintenanceDate), changed);
        Assert.DoesNotContain(nameof(ItemEditorViewModel.HasExpiryDate), changed);
    }

    [Fact]
    public async Task ItemEditor_WhileSaving_DisablesBothClearCommands()
    {
        ItemEditorViewModel editor = await CreateItemEditorAsync();
        editor.ExpiryDate = new DateTimeOffset(2027, 5, 1, 0, 0, 0, TimeSpan.Zero);
        editor.MaintenanceDate = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.True(editor.CanClearExpiryDate);
        Assert.True(editor.CanClearMaintenanceDate);

        editor.IsSaving = true;

        Assert.False(editor.CanClearExpiryDate);
        Assert.False(editor.CanClearMaintenanceDate);

        editor.IsSaving = false;

        Assert.True(editor.CanClearExpiryDate);
        Assert.True(editor.CanClearMaintenanceDate);
    }

    [Fact]
    public async Task ItemEditor_EditingWithAnIncompatibleTypeChange_RequiresConfirmationBeforeUpdating()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        NodeDetails details = await Db.GetNodeAsync(itemId);

        FakeConfirmationService confirmations = new();
        ItemEditorViewModel editor = new(
            Db.Inventory,
            confirmations,
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);
        editor.SelectedItemType = editor.ItemTypes.Single(type => type.Name == "Lighting");
        editor.FieldRows.Single(row => row.Name == "Model").TextValue = "Lamp";

        confirmations.Answers.Enqueue(false);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Equal(TestInventory.CannedFoodTypeId, (await Db.GetNodeAsync(itemId)).TypeId);

        confirmations.Answers.Enqueue(true);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        NodeDetails updated = await Db.GetNodeAsync(itemId);
        Assert.Equal(TestInventory.LightingTypeId, updated.TypeId);
        Assert.Equal("Lamp", Assert.Single(updated.FieldValues).TextValue);
    }

    [Fact]
    public async Task ItemEditor_WithAnUnrepresentableStoredNumber_ShowsAnErrorInsteadOfThrowing()
    {
        Guid itemId = Guid.NewGuid();
        DateTimeOffset now = Clock.GetUtcNow();

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Items (Id, Name, ItemTypeId, ContainerId, Quantity, ExpiryDate, MaintenanceDate, CreatedAt, UpdatedAt)
            VALUES ({itemId}, 'Legacy', {TestInventory.CannedFoodTypeId},
                    {ReservedContainers.UnallocatedId}, {1e300}, NULL, NULL, {now}, {now});
            """);

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ItemFieldValues (Id, ItemId, FieldDefinitionId, NumberValue, TextValue)
            VALUES ({Guid.NewGuid()}, {itemId}, {TestInventory.NetWeightFieldId}, {1e300}, NULL);
            """);

        NodeDetails details = await Db.GetNodeAsync(itemId);
        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value);

        Assert.Null(editor.Quantity);
        Assert.Contains("editable range", editor.ValidationMessage);

        FieldValueRowViewModel row = editor.FieldRows.Single(row => row.Name == "Net weight (kg)");
        Assert.Null(row.NumberValue);
        Assert.True(row.HasUnrepresentableValue);
        Assert.Contains("editable range", row.ValidationError);
    }

    [Fact]
    public async Task ItemEditor_WhenAnUnexpectedSaveFailureOccurs_ShowsAStableMessage()
    {
        ItemEditorViewModel editor = new(
            new ExplodingInventoryService(Db.Inventory),
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            existing: null,
            ReservedContainers.UnallocatedId)
        {
            Name = "Beans",
            Quantity = 1m,
        };

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Equal("The item could not be saved. Try again.", editor.ValidationMessage);
        Assert.DoesNotContain("secret", editor.ValidationMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ItemEditor_WithAnUnrepresentableOptionalValue_RefusesToSaveUntilItIsReplaced()
    {
        Guid itemId = Guid.NewGuid();
        DateTimeOffset now = Clock.GetUtcNow();

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Items (Id, Name, ItemTypeId, ContainerId, Quantity, ExpiryDate, MaintenanceDate, CreatedAt, UpdatedAt)
            VALUES ({itemId}, 'Legacy', {TestInventory.CannedFoodTypeId},
                    {ReservedContainers.UnallocatedId}, {1e300}, NULL, NULL, {now}, {now});
            """);

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ItemFieldValues (Id, ItemId, FieldDefinitionId, NumberValue, TextValue)
            VALUES ({Guid.NewGuid()}, {itemId}, {TestInventory.NetWeightFieldId}, {1e300}, NULL);
            """);

        NodeDetails details = await Db.GetNodeAsync(itemId);
        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value);

        editor.Quantity = 1m;
        FieldValueRowViewModel row = editor.FieldRows.Single(row => row.Name == "Net weight (kg)");

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Contains("editable range", row.ValidationError);
        Assert.Equal(
            1e300,
            (await Db.GetNodeAsync(itemId)).FieldValues.Single(value => value.Name == "Net weight (kg)").NumberValue);

        row.NumberValue = 2.5m;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        Assert.Equal(
            2.5,
            (await Db.GetNodeAsync(itemId)).FieldValues.Single(value => value.Name == "Net weight (kg)").NumberValue);
    }

    [Fact]
    public void ContainerEditor_WithALockedParentButNoExistingContainer_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new ContainerEditorViewModel(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            [],
            [],
            existing: null,
            Guid.NewGuid(),
            lockParent: true));
    }

    [Fact]
    public async Task ContainerEditor_RendersFieldRowsAndSavesANewContainer()
    {
        ContainerEditorViewModel editor = await CreateContainerEditorAsync();
        editor.SelectedContainerType = editor.ContainerTypes.Single(type => type.Name == "Box");
        Assert.Equal("Box", editor.SelectedContainerType!.Name);
        Assert.Equal(["Label", "Internal volume (l)", "Notes"], editor.FieldRows.Select(row => row.Name).ToArray());

        editor.Name = "Winter box";
        editor.FieldRows.Single(row => row.Name == "Label").TextValue = "W-1";
        editor.FieldRows.Single(row => row.Name == "Internal volume (l)").NumberValue = 40;
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.NotNull(editor.Result);
        NodeDetails details = await Db.GetNodeAsync(editor.Result!.NodeId);
        Assert.Equal("Winter box", details.Name);
        Assert.Equal(ReservedContainers.UnallocatedId, details.ParentContainerId);
        Assert.Equal(2, details.FieldValues.Count);
    }

    [Fact]
    public async Task ContainerEditor_ForTheMainContainer_LocksTheParentAndRenamesInPlace()
    {
        NodeDetails main = await Db.GetNodeAsync(ReservedContainers.MainId);
        ContainerEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            await GetParentOptionsAsync(),
            main,
            main.ParentContainerId!.Value,
            lockParent: true);

        Assert.True(editor.IsParentLocked);
        Assert.False(editor.CanChooseParent);

        editor.Name = "Our home";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        NodeDetails renamed = await Db.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Our home", renamed.Name);
        Assert.Equal(ReservedContainers.RootId, renamed.ParentContainerId);
    }

    [Fact]
    public async Task ContainerEditor_WhenTheServiceRejectsTheSave_StaysOpenWithTheMessage()
    {
        IReadOnlyList<ParentOption> parents = [.. await GetParentOptionsAsync(), new ParentOption(Guid.NewGuid(), "Missing", null, false)];
        ContainerEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            parents,
            existing: null,
            parents[^1].Id,
            lockParent: false)
        {
            Name = "Box",
        };
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.Contains("parent container was not found", editor.ValidationMessage);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task ContainerEditor_ValidatesTheName()
    {
        ContainerEditorViewModel editor = await CreateContainerEditorAsync();

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("Name is required", editor.ValidationMessage);
        Assert.Null(editor.Result);
    }

    [Fact]
    public async Task ItemEditor_ShowsTheStoredIdOnlyForAnExistingItem()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);

        ItemEditorViewModel existing = await CreateExistingItemEditorAsync(itemId);
        ItemEditorViewModel added = await CreateItemEditorAsync();

        Assert.True(existing.HasNodeId);
        Assert.Equal(itemId.ToString("D"), existing.NodeIdText);
        Assert.False(added.HasNodeId);
        Assert.Null(added.NodeIdText);
    }

    [Fact]
    public async Task ContainerEditor_ShowsTheStoredIdOnlyForAnExistingContainer()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        NodeDetails details = await Db.GetNodeAsync(box);

        ContainerEditorViewModel existing = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value,
            lockParent: false);
        ContainerEditorViewModel added = await CreateContainerEditorAsync();

        Assert.True(existing.HasNodeId);
        Assert.Equal(box.ToString("D"), existing.NodeIdText);
        Assert.False(added.HasNodeId);
        Assert.Null(added.NodeIdText);
    }

    [Fact]
    public async Task ParentOptionFactory_ExcludesRootAndTheEditedSubtree_AndLabelsPaths()
    {
        Guid top = await Db.AddContainerAsync("Top", ReservedContainers.MainId);
        Guid nested = await Db.AddContainerAsync("Nested", top);

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();

        IReadOnlyList<ParentOption> all = ParentOptionFactory.Build(choices);
        Assert.DoesNotContain(all, option => option.Id == ReservedContainers.RootId);
        Assert.Contains(all, option => option.Id == ReservedContainers.MainId && option.Label == "Storage");
        Assert.Contains(
            all,
            option => option.Id == ReservedContainers.UnallocatedId &&
                      option.Label == "Unallocated (system)");
        Assert.Contains(all, option => option.Id == nested && option.Label == "Storage / Top / Nested");

        IReadOnlyList<ParentOption> excluding = ParentOptionFactory.Build(choices, excludeSubtreeOf: top);
        Assert.DoesNotContain(excluding, option => option.Id == top);
        Assert.DoesNotContain(excluding, option => option.Id == nested);
        Assert.Contains(excluding, option => option.Id == ReservedContainers.MainId);
    }

    [Fact]
    public async Task ItemEditor_DefaultsProfileFilterAndKindForWorkshopAndEmergencyProfiles()
    {
        IReadOnlyList<ItemTypeDetails> itemTypes = await Db.Types.GetItemTypesAsync();
        IReadOnlyList<ParentOption> parents = await GetParentOptionsAsync();
        IReadOnlyList<InventoryProfileSummary> profiles = Db.Profiles.GetProfiles();

        ItemEditorViewModel workshopEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            itemTypes,
            parents,
            existing: null,
            ReservedContainers.UnallocatedId,
            profiles: profiles,
            defaultProfileKey: "electronics-workshop");

        Assert.True(workshopEditor.ShowProfileFilter);
        Assert.Equal("electronics-workshop", workshopEditor.SelectedProfileFilter?.Key);
        Assert.Equal(ItemKind.Equipment, workshopEditor.SelectedKind?.Value);
        Assert.Contains(workshopEditor.ItemTypes, type => type.Name == "Resistors");
        Assert.DoesNotContain(workshopEditor.ItemTypes, type => type.Name == "Canned Food");
        Assert.DoesNotContain(workshopEditor.ItemTypes, type => type.Name == "Pipes and Tubing");

        ItemEditorViewModel emergencyEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            itemTypes,
            parents,
            existing: null,
            ReservedContainers.UnallocatedId,
            profiles: profiles,
            defaultProfileKey: BuiltInTypes.DefaultProfileKey);

        Assert.True(emergencyEditor.ShowProfileFilter);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, emergencyEditor.SelectedProfileFilter?.Key);
        Assert.Equal(ItemKind.Food, emergencyEditor.SelectedKind?.Value);
        Assert.Contains(emergencyEditor.ItemTypes, type => type.Name == "Canned Food");
        Assert.DoesNotContain(emergencyEditor.ItemTypes, type => type.Name == "Resistors");
    }

    [Fact]
    public async Task ItemEditor_SwitchingProfileFilterAllowsPickAndMixAutoSwitchesKindAndKeepsCustomTypes()
    {
        Guid customEquipmentId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Custom Bench Jig",
            ItemKind.Equipment,
            []));

        IReadOnlyList<ItemTypeDetails> itemTypes = await Db.Types.GetItemTypesAsync();
        IReadOnlyList<ParentOption> parents = await GetParentOptionsAsync();
        IReadOnlyList<InventoryProfileSummary> profiles = Db.Profiles.GetProfiles();

        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            itemTypes,
            parents,
            existing: null,
            ReservedContainers.UnallocatedId,
            profiles: profiles,
            defaultProfileKey: BuiltInTypes.DefaultProfileKey);

        Assert.Equal(ItemKind.Food, editor.SelectedKind?.Value);

        // Switching to a workshop profile with no Food types auto-switches Kind to Equipment.
        editor.SelectedProfileFilter = editor.ProfileFilterOptions
            .Single(option => option.Key == "electronics-workshop");

        Assert.Equal(ItemKind.Equipment, editor.SelectedKind?.Value);
        Assert.Contains(editor.ItemTypes, type => type.Name == "Resistors");
        Assert.Contains(editor.ItemTypes, type => type.Id == customEquipmentId);
        Assert.DoesNotContain(editor.ItemTypes, type => type.Name == "Lumber and Timber");

        // Switching to All profiles exposes Equipment types from every profile.
        editor.SelectedProfileFilter = ProfileFilterOption.AllProfiles;

        Assert.Contains(editor.ItemTypes, type => type.Name == "Resistors");
        Assert.Contains(editor.ItemTypes, type => type.Name == "Lumber and Timber");
        Assert.Contains(editor.ItemTypes, type => type.Name == "Lighting");
        Assert.Contains(editor.ItemTypes, type => type.Id == customEquipmentId);
    }

    [Fact]
    public async Task ItemEditor_EditingItemFromNonDefaultProfile_KeepsItsTypeVisibleAndSelected()
    {
        Guid resistorItemId = await Db.AddItemAsync(
            "10k Resistor",
            ReservedContainers.MainId,
            TestInventory.ItemTypeId("Resistors"));
        NodeDetails details = await Db.GetNodeAsync(resistorItemId);

        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value,
            profiles: Db.Profiles.GetProfiles(),
            defaultProfileKey: BuiltInTypes.DefaultProfileKey);

        Assert.Equal("electronics-workshop", editor.SelectedProfileFilter?.Key);
        Assert.Equal("Resistors", editor.SelectedItemType?.Name);
        Assert.Contains(editor.ItemTypes, type => type.Name == "Resistors");
    }

    [Fact]
    public async Task ItemEditor_ContentKindsHideAndBypassProfileFilter()
    {
        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            existing: null,
            ReservedContainers.UnallocatedId,
            profiles: Db.Profiles.GetProfiles(),
            defaultProfileKey: "electronics-workshop");

        Assert.True(editor.ShowProfileFilter);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Note);

        Assert.False(editor.ShowProfileFilter);
        Assert.Equal("Note", editor.SelectedItemType?.Name);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.List);

        Assert.False(editor.ShowProfileFilter);
        Assert.Equal("List", editor.SelectedItemType?.Name);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Attachment);

        Assert.False(editor.ShowProfileFilter);
        Assert.Equal("Attachment", editor.SelectedItemType?.Name);
    }

    [Fact]
    public async Task ContainerEditor_DefaultsProfileFilterSupportsPickAndMixAndKeepsCustomTypes()
    {
        Guid customContainerId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Custom Wall Rack",
            []));

        ContainerEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            await GetParentOptionsAsync(),
            existing: null,
            ReservedContainers.UnallocatedId,
            lockParent: false,
            profiles: Db.Profiles.GetProfiles(),
            defaultProfileKey: "plumbers-storeroom");

        Assert.True(editor.ShowProfileFilter);
        Assert.Equal("plumbers-storeroom", editor.SelectedProfileFilter?.Key);
        Assert.Contains(editor.ContainerTypes, type => type.Name == "Pipe Rack");
        Assert.Contains(editor.ContainerTypes, type => type.Name == "Box");
        Assert.Contains(editor.ContainerTypes, type => type.Id == customContainerId);
        Assert.DoesNotContain(editor.ContainerTypes, type => type.Name == "Electrostatic Bag (ESD)");

        editor.SelectedProfileFilter = editor.ProfileFilterOptions
            .Single(option => option.Key == "electronics-workshop");

        Assert.Contains(editor.ContainerTypes, type => type.Name == "Electrostatic Bag (ESD)");
        Assert.Contains(editor.ContainerTypes, type => type.Id == customContainerId);
        Assert.DoesNotContain(editor.ContainerTypes, type => type.Name == "Pipe Rack");

        editor.SelectedProfileFilter = ProfileFilterOption.AllProfiles;

        Assert.Contains(editor.ContainerTypes, type => type.Name == "Pipe Rack");
        Assert.Contains(editor.ContainerTypes, type => type.Name == "Electrostatic Bag (ESD)");
        Assert.Contains(editor.ContainerTypes, type => type.Id == customContainerId);
    }

    [Fact]
    public async Task ContainerEditor_EditingContainerFromNonDefaultProfile_KeepsItsTypeVisibleAndSelected()
    {
        Guid bagId = await Db.AddContainerAsync(
            "IC Tray",
            ReservedContainers.MainId,
            TestInventory.ContainerTypeId("Electrostatic Bag (ESD)"));
        NodeDetails details = await Db.GetNodeAsync(bagId);

        ContainerEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value,
            lockParent: false,
            profiles: Db.Profiles.GetProfiles(),
            defaultProfileKey: BuiltInTypes.DefaultProfileKey);

        Assert.Equal("electronics-workshop", editor.SelectedProfileFilter?.Key);
        Assert.Equal("Electrostatic Bag (ESD)", editor.SelectedContainerType?.Name);
        Assert.Contains(editor.ContainerTypes, type => type.Name == "Electrostatic Bag (ESD)");
    }

    [Fact]
    public async Task RemovedExternalProfile_FallsBackToAllProfilesInItemAndContainerEditors()
    {
        IReadOnlyList<InventoryProfileSummary> profiles = Db.Profiles.GetProfiles();
        IReadOnlyList<ParentOption> parents = await GetParentOptionsAsync();

        ItemEditorViewModel itemEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            parents,
            existing: null,
            ReservedContainers.UnallocatedId,
            profiles: profiles,
            defaultProfileKey: "removed-lab");

        Assert.Equal(ProfileFilterOption.AllProfiles, itemEditor.SelectedProfileFilter);
        Assert.NotEmpty(itemEditor.ItemTypes);
        Assert.NotNull(itemEditor.SelectedItemType);

        ContainerEditorViewModel containerEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            parents,
            existing: null,
            ReservedContainers.UnallocatedId,
            lockParent: false,
            profiles: profiles,
            defaultProfileKey: "removed-lab");

        Assert.Equal(ProfileFilterOption.AllProfiles, containerEditor.SelectedProfileFilter);
        Assert.NotEmpty(containerEditor.ContainerTypes);
        Assert.NotNull(containerEditor.SelectedContainerType);
    }

    private async Task<ItemEditorViewModel> CreateItemEditorAsync(
        FakeConfirmationService? confirmations = null,
        IReadOnlyList<(string Name, string? Text, double? Number)>? fieldValues = null)
    {
        IReadOnlyList<ParentOption> parents = await GetParentOptionsAsync();
        ItemEditorViewModel editor = new(
            Db.Inventory,
            confirmations ?? new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            parents,
            existing: null,
            ReservedContainers.UnallocatedId)
        {
            Name = "Beans",
        };

        foreach ((string name, string? text, double? number) in fieldValues ?? [])
        {
            FieldValueRowViewModel row = editor.FieldRows.Single(row => row.Name == name);
            row.TextValue = text;
            row.NumberValue = number is double value ? (decimal)value : null;
        }

        return editor;
    }

    private async Task<ItemEditorViewModel> CreateExistingItemEditorAsync(Guid itemId)
    {
        NodeDetails details = await Db.GetNodeAsync(itemId);
        return new ItemEditorViewModel(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            await GetParentOptionsAsync(),
            details,
            details.ParentContainerId!.Value);
    }

    private async Task<ContainerEditorViewModel> CreateContainerEditorAsync()
    {
        IReadOnlyList<ParentOption> parents = await GetParentOptionsAsync();
        return new ContainerEditorViewModel(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetContainerTypesAsync(),
            parents,
            existing: null,
            ReservedContainers.UnallocatedId,
            lockParent: false);
    }

    private async Task<IReadOnlyList<ParentOption>> GetParentOptionsAsync() =>
        ParentOptionFactory.Build(await Db.Tree.GetContainerChoicesAsync());

    private sealed class ExplodingInventoryService(IInventoryService inner) : IInventoryService
    {
        public Task<Guid> CreateContainerAsync(
            CreateContainerRequest request,
            CancellationToken cancellationToken = default) =>
            inner.CreateContainerAsync(request, cancellationToken);

        public Task<Guid> CreateItemAsync(
            CreateItemRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromException<Guid>(
                new InvalidOperationException("C:\\secret\\inventory.db could not be written."));

        public Task UpdateContainerAsync(
            UpdateContainerRequest request,
            CancellationToken cancellationToken = default) =>
            inner.UpdateContainerAsync(request, cancellationToken);

        public Task UpdateItemAsync(
            UpdateItemRequest request,
            CancellationToken cancellationToken = default) =>
            inner.UpdateItemAsync(request, cancellationToken);

        public Task MoveContainerAsync(
            Guid containerId,
            Guid newParentContainerId,
            CancellationToken cancellationToken = default) =>
            inner.MoveContainerAsync(containerId, newParentContainerId, cancellationToken);

        public Task MoveItemAsync(
            Guid itemId,
            Guid newContainerId,
            CancellationToken cancellationToken = default) =>
            inner.MoveItemAsync(itemId, newContainerId, cancellationToken);

        public Task<DeleteContainerResult> DeleteContainerAsync(
            Guid containerId,
            ContainerDeleteMode mode,
            CancellationToken cancellationToken = default) =>
            inner.DeleteContainerAsync(containerId, mode, cancellationToken);

        public Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default) =>
            inner.DeleteItemAsync(itemId, cancellationToken);

        public Task<ConsumeItemResult> ConsumeItemAsync(
            Guid itemId,
            double quantityConsumed,
            CancellationToken cancellationToken = default) =>
            inner.ConsumeItemAsync(itemId, quantityConsumed, cancellationToken);

        public Task<Guid> DuplicateContainerAsync(
            Guid containerId,
            string? newName = null,
            CancellationToken cancellationToken = default) =>
            inner.DuplicateContainerAsync(containerId, newName, cancellationToken);

        public Task<Guid> DuplicateItemAsync(
            Guid itemId,
            string? newName = null,
            CancellationToken cancellationToken = default) =>
            inner.DuplicateItemAsync(itemId, newName, cancellationToken);
    }
}
