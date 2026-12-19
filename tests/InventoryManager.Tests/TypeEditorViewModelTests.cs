using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The type editor: creating and editing both type kinds, field add/rename/
/// reorder/required/remove, retype locking, and delete protection.
/// </summary>
public sealed class TypeEditorViewModelTests : DatabaseTest
{
    [Fact]
    public async Task Initialize_ListsBothTypeKinds_AndLoadsTheFirstType()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);

        int expectedCount =
            (await Db.Types.GetItemTypesAsync()).Count +
            (await Db.Types.GetContainerTypesAsync()).Count;

        Assert.Equal(expectedCount, editor.Types.Count);
        Assert.Contains(editor.Types, type => type is { IsItemType: true } && type.Category.Contains("Food"));
        Assert.Contains(editor.Types, type => type is { IsItemType: false, Category: "Container" });

        Assert.NotNull(editor.SelectedType);

        // Types are listed alphabetically, so "Adhesives, Foams and Building
        // Sealants" is first.
        Assert.Equal("Adhesives, Foams and Building Sealants", editor.SelectedType.Name);
        Assert.True(editor.HasEditor);
        Assert.False(editor.IsNew);
        Assert.False(string.IsNullOrWhiteSpace(editor.Name));
        Assert.True(editor.IsItemType);
        Assert.False(editor.IsContentKind);
        Assert.Equal(ItemKind.Equipment, editor.SelectedKind?.Value);
        Assert.NotEmpty(editor.Fields);
    }

    [Fact]
    public async Task NewItemType_StartsAnEmptyFoodEditor()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();

        editor.NewItemTypeCommand.Execute(null);

        Assert.True(editor.HasEditor);
        Assert.True(editor.IsItemType);
        Assert.True(editor.IsNew);
        Assert.False(editor.IsBuiltIn);
        Assert.False(editor.CanDeleteType);
        Assert.Equal(string.Empty, editor.Name);
        Assert.Equal(ItemKind.Food, editor.SelectedKind!.Value);
        Assert.Equal("can", editor.SelectedIcon!.Key);
        Assert.Empty(editor.Fields);
        Assert.Null(editor.SelectedType);
    }

    [Fact]
    public async Task ItemKindChoices_ExcludeTheReservedContentKinds()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();

        editor.NewItemTypeCommand.Execute(null);

        Assert.Equal(
            [ItemKind.Food, ItemKind.Equipment],
            editor.KindChoices.Select(choice => choice.Value).ToArray());
        Assert.DoesNotContain(editor.KindChoices, choice => choice.IsContent);
    }

    [Fact]
    public async Task NewContainerType_StartsAnEmptyContainerEditor()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();

        editor.NewContainerTypeCommand.Execute(null);

        Assert.True(editor.HasEditor);
        Assert.False(editor.IsItemType);
        Assert.True(editor.IsNew);
        Assert.Null(editor.SelectedKind);
        Assert.Equal("box", editor.SelectedIcon!.Key);
        Assert.Empty(editor.Fields);
    }

    [Fact]
    public async Task LoadedTypeWithoutAStoredIcon_SelectsAutomatic()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.SelectedType = editor.Types.Single(type =>
            type.Name == "Box" && !type.IsItemType);

        Assert.Same(IconCatalog.Automatic, editor.SelectedIcon);
        Assert.Null(editor.SelectedIcon!.Key);
    }

    [Fact]
    public async Task SavingAutomatic_ClearsAnExistingIconOverride()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [],
            IconKey: "tent"));
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);

        editor.SelectedIcon = IconCatalog.Automatic;
        await editor.SaveCommand.ExecuteAsync(null);

        ItemTypeDetails saved = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == typeId);
        Assert.Null(saved.IconKey);
        Assert.Same(IconCatalog.Automatic, editor.SelectedIcon);
        Assert.Equal(
            "package",
            NodeIconKey.Resolve(NodeKind.Item, saved.Name, saved.Id, saved.IconKey));
    }

    [Fact]
    public async Task LoadedType_UsesItsStoredIcon_AndSavingWritesTheSelection()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Tent gear",
            ItemKind.Equipment,
            [],
            IconKey: "tent"));
        TypeEditorViewModel editor = await CreateEditorAsync();

        editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);

        Assert.Equal("tent", editor.SelectedIcon!.Key);

        editor.SelectedIcon = IconCatalog.For("wrench");
        await editor.SaveCommand.ExecuteAsync(null);

        ItemTypeDetails saved = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == typeId);
        Assert.Equal("wrench", saved.IconKey);
    }

    [Fact]
    public async Task ChangingOnlyTheIcon_CountsAsAnUnsavedChange()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.SelectedType = editor.Types.Single(type =>
            type.Name == "Canned Food" && type.IsItemType);

        editor.SelectedIcon = IconCatalog.For("tent");
        TypeListEntry box = editor.Types.Single(type => type.Name == "Box" && !type.IsItemType);

        confirmations.Answers.Enqueue(false);
        editor.SelectedType = box;

        Assert.Equal("Canned Food", editor.SelectedType!.Name);
        Assert.Equal("tent", editor.SelectedIcon!.Key);

        confirmations.Answers.Enqueue(true);
        editor.SelectedType = box;

        Assert.Equal("Box", editor.SelectedType!.Name);
        Assert.Same(IconCatalog.Automatic, editor.SelectedIcon);
        Assert.Null(editor.SelectedIcon!.Key);
    }

    [Fact]
    public async Task NewItemType_KindChangeSwitchesOnlyTheOldKindDefaultIcon()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);
        Assert.Equal("package", editor.SelectedIcon!.Key);

        editor.SelectedIcon = IconCatalog.For("tent");
        editor.SelectedKind = ItemKindChoice.For(ItemKind.Food);
        Assert.Equal("tent", editor.SelectedIcon!.Key);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);
        editor.SelectedIcon = IconCatalog.For("package");
        editor.SelectedKind = ItemKindChoice.For(ItemKind.Food);
        Assert.Equal("can", editor.SelectedIcon!.Key);
    }

    [Fact]
    public async Task AddField_AppendsRowsAndRefreshesMoveAvailability()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);

        editor.AddFieldCommand.Execute(null);
        editor.AddFieldCommand.Execute(null);

        Assert.Equal(2, editor.Fields.Count);
        Assert.False(editor.Fields[0].CanMoveUp);
        Assert.True(editor.Fields[0].CanMoveDown);
        Assert.True(editor.Fields[1].CanMoveUp);
        Assert.False(editor.Fields[1].CanMoveDown);

        editor.Fields[1].MoveUpCommand.Execute(null);

        Assert.False(editor.Fields[0].CanMoveUp);
        Assert.True(editor.Fields[0].CanMoveDown);
        Assert.True(editor.Fields[1].CanMoveUp);
        Assert.False(editor.Fields[1].CanMoveDown);
    }

    [Fact]
    public async Task MoveFieldUpAndDown_ReordersRowsAndTheirSavedDisplayOrder()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);
        editor.Name = "Reordered";

        editor.AddFieldCommand.Execute(null);
        editor.Fields[0].Name = "First";
        editor.AddFieldCommand.Execute(null);
        editor.Fields[1].Name = "Second";

        editor.Fields[1].MoveUpCommand.Execute(null);

        Assert.Equal(["Second", "First"], editor.Fields.Select(field => field.Name).ToArray());

        await editor.SaveCommand.ExecuteAsync(null);

        ItemTypeDetails saved = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Reordered");
        Assert.Equal(["Second", "First"], saved.Fields.Select(field => field.Name).ToArray());
        Assert.Equal([0, 1], saved.Fields.Select(field => field.DisplayOrder).ToArray());
    }

    [Fact]
    public async Task RemoveField_RequiresConfirmation_AndSavesWithConfirmRemoveFields()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);

        editor.SelectedType = editor.Types.Single(type =>
            type.Name == "Canned Food" && type.IsItemType);
        Assert.Contains(editor.Fields, field => field.Name == "Brand");

        FieldDefinitionEditorViewModel brand = editor.Fields.Single(field => field.Name == "Brand");

        confirmations.Answers.Enqueue(false);
        await brand.RemoveCommand.ExecuteAsync(null);

        Assert.Contains(editor.Fields, field => field.Name == "Brand");

        confirmations.Answers.Enqueue(true);
        await brand.RemoveCommand.ExecuteAsync(null);

        Assert.DoesNotContain(editor.Fields, field => field.Name == "Brand");
        Assert.Equal(2, confirmations.Confirmations.Count);

        await editor.SaveCommand.ExecuteAsync(null);

        ItemTypeDetails cannedFood = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");
        Assert.DoesNotContain(cannedFood.Fields, field => field.Name == "Brand");
        Assert.Equal("Saved.", editor.StatusMessage);
    }

    [Fact]
    public async Task Save_WhenAFieldWasAddedAfterTheRemovalWasConfirmed_DoesNotDeleteTheUnseenField()
    {
        FakeConfirmationService confirmations = new();
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(null, "ABV", FieldType.Number, false, 0, null),
                new FieldDefinitionRequest(null, "Notes", FieldType.Text, false, 1, null),
            ]));

        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);

        FieldDefinitionEditorViewModel notes = editor.Fields.Single(field => field.Name == "Notes");
        confirmations.Answers.Enqueue(true);
        await notes.RemoveCommand.ExecuteAsync(null);
        Assert.DoesNotContain(editor.Fields, field => field.Name == "Notes");

        // Another writer adds a field after the dialog opened and the user
        // approved removing "Notes" only.
        ItemTypeDetails stored = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == typeId);
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            typeId,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(
                    stored.Fields.Single(field => field.Name == "ABV").Id,
                    "ABV",
                    FieldType.Number,
                    false,
                    0,
                    null),
                new FieldDefinitionRequest(
                    stored.Fields.Single(field => field.Name == "Notes").Id,
                    "Notes",
                    FieldType.Text,
                    false,
                    1,
                    null),
                new FieldDefinitionRequest(null, "Batch", FieldType.String, false, 2, null),
            ]));

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.ValidationMessage);
        Assert.Contains("approved", editor.ValidationMessage);

        ItemTypeDetails after = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == typeId);
        Assert.Contains(after.Fields, field => field.Name == "Notes");
        Assert.Contains(after.Fields, field => field.Name == "Batch");
    }

    [Fact]
    public async Task FieldRetype_IsLockedWhenTheFieldHasValues()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        ItemTypeDetails type = Assert.Single(await Db.Types.GetItemTypesAsync(), row => row.Id == typeId);
        await Db.AddItemAsync(
            "Radio",
            typeId: typeId,
            fieldValues: [TestInventory.Text(type.Fields[0].Id, "TRX-1")]);

        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);

        FieldDefinitionEditorViewModel lockedField = Assert.Single(editor.Fields);
        Assert.True(lockedField.HasValues);
        Assert.False(lockedField.CanChangeFieldType);
        Assert.Equal(FieldType.String, lockedField.SelectedFieldType!.Value);

        editor.SelectedType = editor.Types.Single(entry =>
            entry.Name == "Box" && !entry.IsItemType);

        FieldDefinitionEditorViewModel unusedField = editor.Fields.Single(field => field.Name == "Label");
        Assert.False(unusedField.HasValues);
        Assert.True(unusedField.CanChangeFieldType);
    }

    [Fact]
    public async Task Save_CreatesAUserItemTypeWithRequiredFieldMetadata()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.NewItemTypeCommand.Execute(null);
        editor.Name = "Homebrew";
        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);
        editor.AddFieldCommand.Execute(null);
        editor.Fields[0].Name = "Serial";
        editor.Fields[0].SelectedFieldType = FieldTypeChoice.For(FieldType.String);
        editor.Fields[0].IsRequired = true;
        editor.Fields[0].HelpText = "On the label";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        ItemTypeDetails saved = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Homebrew");
        Assert.False(saved.IsBuiltIn);
        Assert.Equal(ItemKind.Equipment, saved.Kind);
        FieldDefinitionDetails field = Assert.Single(saved.Fields);
        Assert.Equal("Serial", field.Name);
        Assert.True(field.IsRequired);
        Assert.Equal("On the label", field.HelpText);
        Assert.False(editor.IsNew);
        Assert.True(editor.CanDeleteType);
        Assert.Empty(confirmations.Confirmations);
    }

    [Fact]
    public async Task Save_CreatesAUserContainerType()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewContainerTypeCommand.Execute(null);
        editor.Name = "Cave";
        editor.AddFieldCommand.Execute(null);
        editor.Fields[0].Name = "Temperature";
        editor.Fields[0].SelectedFieldType = FieldTypeChoice.For(FieldType.Number);

        await editor.SaveCommand.ExecuteAsync(null);

        ContainerTypeDetails saved = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Name == "Cave");
        FieldDefinitionDetails field = Assert.Single(saved.Fields);
        Assert.Equal("Temperature", field.Name);
        Assert.Equal(FieldType.Number, field.FieldType);
    }

    [Fact]
    public async Task Save_WithABlankName_ShowsValidationAndSavesNothing()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);
        editor.Name = "   ";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Type name is required.", editor.ValidationMessage);
        Assert.True(editor.IsNew);
        Assert.DoesNotContain(await Db.Types.GetItemTypesAsync(), type => !type.IsBuiltIn);
    }

    [Fact]
    public async Task Save_WithDuplicateFieldNames_ShowsValidationAndSavesNothing()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);
        editor.Name = "Duplicates";
        editor.AddFieldCommand.Execute(null);
        editor.Fields[0].Name = "Model";
        editor.AddFieldCommand.Execute(null);
        editor.Fields[1].Name = "model";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("more than once", editor.ValidationMessage);
        Assert.True(editor.IsNew);
    }

    [Fact]
    public async Task Save_WhenTheServiceRejectsTheType_ShowsValidationAndStaysOnTheEditor()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);
        editor.Name = "Canned Food";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("already exists", editor.ValidationMessage);
        Assert.True(editor.IsNew);
        Assert.False(editor.IsSaving);
    }

    [Fact]
    public async Task SwitchingType_WithUnsavedChanges_AsksAndCanStay()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.SelectedType = editor.Types.Single(type => type.Name == "Canned Food" && type.IsItemType);
        editor.Name = "Changed";
        TypeListEntry box = editor.Types.Single(type => type.Name == "Box" && !type.IsItemType);

        confirmations.Answers.Enqueue(false);
        editor.SelectedType = box;

        Assert.Equal("Canned Food", editor.SelectedType!.Name);
        Assert.Equal("Changed", editor.Name);
        Assert.Single(confirmations.Confirmations);

        confirmations.Answers.Enqueue(true);
        editor.SelectedType = box;

        Assert.Equal("Box", editor.SelectedType!.Name);
        Assert.Equal("Box", editor.Name);
    }

    [Fact]
    public async Task NewType_WithUnsavedChanges_AsksBeforeDiscarding()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.Name = "Changed";

        confirmations.Answers.Enqueue(false);
        editor.NewItemTypeCommand.Execute(null);

        Assert.False(editor.IsNew);
        Assert.Equal("Changed", editor.Name);

        confirmations.Answers.Enqueue(true);
        editor.NewItemTypeCommand.Execute(null);

        Assert.True(editor.IsNew);
        Assert.Equal(string.Empty, editor.Name);
    }

    [Fact]
    public async Task ClosingACleanEditor_DoesNotAsk()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        bool closed = false;
        editor.CloseRequested += () => closed = true;

        await editor.CloseCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.Empty(confirmations.Confirmations);
    }

    [Fact]
    public async Task CloseCommand_IsIgnoredWhileSaving()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        bool closed = false;
        editor.CloseRequested += () => closed = true;

        editor.IsSaving = true;
        await editor.CloseCommand.ExecuteAsync(null);
        Assert.False(closed);

        editor.IsSaving = false;
        await editor.CloseCommand.ExecuteAsync(null);
        Assert.True(closed);
    }

    [Fact]
    public async Task ClosingADirtyEditor_AsksAndCanCancelOrConfirm()
    {
        FakeConfirmationService confirmations = new();
        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.Name = "Changed";
        bool closed = false;
        editor.CloseRequested += () => closed = true;

        confirmations.Answers.Enqueue(false);
        await editor.CloseCommand.ExecuteAsync(null);

        Assert.False(closed);
        Assert.Single(confirmations.Confirmations);
        Assert.Equal("Changed", editor.Name);

        confirmations.Answers.Enqueue(true);
        await editor.CloseCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.Equal(2, confirmations.Confirmations.Count);
    }

    [Fact]
    public async Task FieldReordering_IsBlockedWhileSaving()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.NewItemTypeCommand.Execute(null);
        editor.AddFieldCommand.Execute(null);
        editor.Fields[0].Name = "First";
        editor.AddFieldCommand.Execute(null);
        editor.Fields[1].Name = "Second";

        editor.IsSaving = true;
        editor.Fields[1].MoveUpCommand.Execute(null);

        Assert.Equal(["First", "Second"], editor.Fields.Select(field => field.Name).ToArray());
    }

    [Fact]
    public async Task DeleteType_IsDisabledForBuiltIns_AndDeletesAnEmptyUserTypeAfterConfirmation()
    {
        FakeConfirmationService confirmations = new();
        Guid userTypeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Model", FieldType.String, false, 0, null)]));

        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);

        editor.SelectedType = editor.Types.Single(entry => entry.Name == "Canned Food" && entry.IsItemType);
        Assert.False(editor.CanDeleteType);

        await editor.DeleteTypeCommand.ExecuteAsync(null);
        Assert.Empty(confirmations.Confirmations);
        Assert.NotNull(await GetItemTypeAsync(BuiltInTypes.ItemTypes[0].Id));

        editor.SelectedType = editor.Types.Single(entry => entry.Id == userTypeId);
        Assert.True(editor.CanDeleteType);

        confirmations.Answers.Enqueue(true);
        await editor.DeleteTypeCommand.ExecuteAsync(null);

        Assert.Equal("Deleted.", editor.StatusMessage);
        Assert.DoesNotContain(await Db.Types.GetItemTypesAsync(), type => type.Id == userTypeId);
        Assert.Single(confirmations.Confirmations);
    }

    [Fact]
    public async Task DeleteType_OfATypeThatIsStillUsed_ShowsTheServiceErrorAndKeepsIt()
    {
        FakeConfirmationService confirmations = new();
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            []));
        await Db.AddItemAsync("Radio", typeId: typeId);

        TypeEditorViewModel editor = await CreateEditorAsync(confirmations);
        editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);

        confirmations.Answers.Enqueue(true);
        await editor.DeleteTypeCommand.ExecuteAsync(null);

        Assert.Contains("still used", editor.ValidationMessage);
        Assert.Contains(await Db.Types.GetItemTypesAsync(), type => type.Id == typeId);
    }

    [Fact]
    public async Task SaveAsync_WhenABuiltInTypeChangesKind_IsRejectedWithTheInvariant()
    {
        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.SelectedType = editor.Types.Single(entry => entry.Name == "Canned Food" && entry.IsItemType);

        Assert.True(editor.IsBuiltIn);
        Assert.Equal(ItemKind.Food, editor.SelectedKind!.Value);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("The kind of a built-in type cannot be changed.", editor.ValidationMessage);

        ItemTypeDetails saved = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Canned Food");
        Assert.Equal(ItemKind.Food, saved.Kind);
    }

    [Fact]
    public async Task SaveAsync_WhenATypeChangesToOrFromAContentKind_IsRejectedWithTheInvariant()
    {
        Guid typeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Gear",
            ItemKind.Equipment,
            []));

        TypeEditorViewModel editor = await CreateEditorAsync();
        editor.SelectedType = editor.Types.Single(entry => entry.Id == typeId);

        Assert.False(editor.IsBuiltIn);
        Assert.Equal(ItemKind.Equipment, editor.SelectedKind!.Value);

        editor.SelectedKind = ItemKindChoice.For(ItemKind.Note);

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("cannot change to or from a content kind", editor.ValidationMessage);

        ItemTypeDetails saved = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == typeId);
        Assert.Equal(ItemKind.Equipment, saved.Kind);
    }

    [Fact]
    public async Task ProfileFilter_FiltersBySpecificProfileCustomTypesAndAllProfiles()
    {
        Guid customItemId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Custom Calibration Kit",
            ItemKind.Equipment,
            []));
        Guid customContainerId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Custom Lockbox",
            []));

        TypeEditorViewModel editor = new(
            Db.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            Db.Profiles.GetProfiles(),
            "electronics-workshop");
        await editor.InitializeAsync();

        Assert.True(editor.ShowProfileFilter);
        Assert.Equal("electronics-workshop", editor.SelectedProfileFilter?.Key);
        Assert.Contains(editor.Types, type => type.Name == "Resistors");
        Assert.Contains(editor.Types, type => type.Name == "Electrostatic Bag (ESD)");
        Assert.Contains(editor.Types, type => type.Id == customItemId);
        Assert.Contains(editor.Types, type => type.Id == customContainerId);
        Assert.Contains(editor.Types, type => type.Name == "Note");
        Assert.DoesNotContain(editor.Types, type => type.Name == "Canned Food");
        Assert.DoesNotContain(editor.Types, type => type.Name == "Pipe Rack");

        editor.SelectedProfileFilter = ProfileFilterOption.CustomTypes;

        Assert.Equal(
            [customItemId, customContainerId],
            editor.Types.Select(type => type.Id).ToArray());

        editor.SelectedProfileFilter = ProfileFilterOption.AllProfiles;

        int totalCount =
            (await Db.Types.GetItemTypesAsync()).Count +
            (await Db.Types.GetContainerTypesAsync()).Count;
        Assert.Equal(totalCount, editor.Types.Count);
    }

    [Fact]
    public async Task ProfileFilter_NewlyCreatedCustomTypeAppearsImmediatelyUnderAnyFilter()
    {
        TypeEditorViewModel editor = new(
            Db.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            Db.Profiles.GetProfiles(),
            "plumbers-storeroom");
        await editor.InitializeAsync();

        await editor.NewItemTypeCommand.ExecuteAsync(null);
        editor.Name = "Custom Manifold";
        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        Assert.Contains(editor.Types, type => type.Name == "Custom Manifold");
        Assert.Equal("Custom Manifold", editor.SelectedType?.Name);
    }

    [Fact]
    public async Task ProfileFilter_SwitchingFilterPreservesUnsavedEditorState()
    {
        TypeEditorViewModel editor = new(
            Db.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            Db.Profiles.GetProfiles(),
            "electronics-workshop");
        await editor.InitializeAsync();

        editor.SelectedType = editor.Types.Single(type => type.Name == "Resistors");
        editor.Name = "Resistors Unsaved Draft";

        // Switching to a profile that does not contain Resistors keeps the unsaved editor intact.
        editor.SelectedProfileFilter = editor.ProfileFilterOptions
            .Single(option => option.Key == "plumbers-storeroom");

        Assert.True(editor.HasEditor);
        Assert.Equal("Resistors Unsaved Draft", editor.Name);
        Assert.DoesNotContain(editor.Types, type => type.Name == "Resistors");
        Assert.Null(editor.SelectedType);
    }

    [Fact]
    public async Task RemovedExternalProfile_FallsBackToAllProfilesInTypeEditor()
    {
        TypeEditorViewModel editor = new(
            Db.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            Db.Profiles.GetProfiles(),
            defaultProfileKey: "removed-lab");
        await editor.InitializeAsync();

        Assert.Equal(ProfileFilterOption.AllProfiles, editor.SelectedProfileFilter);
        Assert.NotEmpty(editor.Types);
        Assert.NotNull(editor.SelectedType);
    }

    [Fact]
    public async Task ExternalProfileCustomIcon_AppearsInIconChoicesWithProfileLabelAndCanBeSelectedAndSaved()
    {
        string profilesDir = Path.Combine(Db.Directory, "optics-type-editor");
        string opticsDir = Path.Combine(profilesDir, "optics-lab");
        string iconsDir = Path.Combine(opticsDir, "icons");
        Directory.CreateDirectory(iconsDir);

        await File.WriteAllTextAsync(Path.Combine(iconsDir, "prism.json"), """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z"
            }
            """);

        await File.WriteAllTextAsync(Path.Combine(opticsDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision prisms and optical instruments.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "Prisms", "kind": "Equipment", "iconKey": "prism" }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(catalog.LoadWarnings);

        await using TestDatabase customDb = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);

        TypeEditorViewModel editor = new(
            customDb.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            customDb.Profiles.GetProfiles(),
            "optics-lab",
            catalog);
        await editor.InitializeAsync();

        IconChoice prismChoice = Assert.Single(editor.IconChoices, choice => choice.Key == "optics-lab/prism");
        Assert.Equal("Prism (Optics Lab)", prismChoice.Label);
        Assert.Equal("optics-lab/prism", prismChoice.GlyphKey);

        // Selecting the seeded external profile type selects its custom external icon choice.
        editor.SelectedType = editor.Types.Single(entry => entry.Name == "Prisms" && entry.IsItemType);
        Assert.Equal(prismChoice, editor.SelectedIcon);
        Assert.Equal("optics-lab/prism", editor.SelectedType?.IconKey);

        // Creating a new custom type with the external profile icon saves and persists it cleanly.
        await editor.NewItemTypeCommand.ExecuteAsync(null);
        editor.Name = "Diffraction Gratings";
        editor.SelectedKind = ItemKindChoice.For(ItemKind.Equipment);
        editor.SelectedIcon = prismChoice;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        Assert.Null(editor.ValidationMessage);

        ItemTypeDetails saved = Assert.Single(
            await customDb.Types.GetItemTypesAsync(),
            type => type.Name == "Diffraction Gratings");
        Assert.Equal("optics-lab/prism", saved.IconKey);
        Assert.Equal(prismChoice, editor.SelectedIcon);
        Assert.Equal("optics-lab/prism", editor.SelectedType?.IconKey);
    }

    [Fact]
    public async Task UninstalledExternalIconKey_IsPreservedOnEditRemovedOnSwitchAndCanBeReplacedExplicitly()
    {
        string profilesDir = Path.Combine(Db.Directory, "optics-unavailable-icon");
        string opticsDir = Path.Combine(profilesDir, "optics-lab");
        string iconsDir = Path.Combine(opticsDir, "icons");
        Directory.CreateDirectory(iconsDir);

        await File.WriteAllTextAsync(Path.Combine(iconsDir, "prism.json"), """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z"
            }
            """);

        await File.WriteAllTextAsync(Path.Combine(opticsDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision prisms and optical vaults.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "Prisms", "kind": "Equipment", "iconKey": "prism" }
              ],
              "containerTypes": [
                { "name": "Optical Vault", "iconKey": "optics-lab/prism" }
              ]
            }
            """);

        InventoryProfileCatalog externalCatalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(externalCatalog.LoadWarnings);

        await using TestDatabase seededDb = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, externalCatalog);
        Guid prismsId = Assert.Single(await seededDb.Types.GetItemTypesAsync(), type => type.Name == "Prisms").Id;
        Guid vaultId = Assert.Single(await seededDb.Types.GetContainerTypesAsync(), type => type.Name == "Optical Vault").Id;
        await seededDb.Workspace.CloseAsync();

        // Reopen the database using only the built-in catalog so optics-lab is NOT installed.
        await using TestDatabase builtInDb = TestDatabase.Create(Clock, InventoryProfileCatalog.BuiltIn);
        await builtInDb.Workspace.OpenAsync(seededDb.DatabasePath);

        TypeEditorViewModel editor = new(
            builtInDb.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            builtInDb.Profiles.GetProfiles(),
            defaultProfileKey: null,
            profileCatalog: InventoryProfileCatalog.BuiltIn);
        await editor.InitializeAsync();

        // 1. Editing an item type with an uninstalled external icon preserves its IconKey.
        editor.SelectedType = editor.Types.Single(entry => entry.Id == prismsId);
        Assert.NotNull(editor.SelectedIcon);
        Assert.Equal("optics-lab/prism", editor.SelectedIcon.Key);
        Assert.Equal("optics-lab/prism (unavailable)", editor.SelectedIcon.Label);
        IconChoice unavailableItemChoice = Assert.Single(
            editor.IconChoices,
            choice => choice.Key == "optics-lab/prism");
        Assert.Equal(unavailableItemChoice, editor.SelectedIcon);

        editor.Name = "Precision Prisms";
        editor.AddFieldCommand.Execute(null);
        editor.Fields[^1].Name = "Glass type";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        Assert.Null(editor.ValidationMessage);

        ItemTypeDetails savedItem = Assert.Single(
            await builtInDb.Types.GetItemTypesAsync(),
            type => type.Id == prismsId);
        Assert.Equal("Precision Prisms", savedItem.Name);
        Assert.Equal("optics-lab/prism", savedItem.IconKey);
        Assert.Contains(savedItem.Fields, field => field.Name == "Glass type");
        Assert.Equal("optics-lab/prism", editor.SelectedIcon?.Key);
        Assert.Equal("optics-lab/prism (unavailable)", editor.SelectedIcon?.Label);

        // 2. Editing a container type with an uninstalled external icon also preserves its IconKey.
        editor.SelectedType = editor.Types.Single(entry => entry.Id == vaultId);
        Assert.NotNull(editor.SelectedIcon);
        Assert.Equal("optics-lab/prism", editor.SelectedIcon.Key);
        Assert.Equal("optics-lab/prism (unavailable)", editor.SelectedIcon.Label);
        Assert.Single(editor.IconChoices, choice => choice.Key == "optics-lab/prism");

        editor.Name = "Optical Storage Vault";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        Assert.Null(editor.ValidationMessage);

        ContainerTypeDetails savedContainer = Assert.Single(
            await builtInDb.Types.GetContainerTypesAsync(),
            type => type.Id == vaultId);
        Assert.Equal("Optical Storage Vault", savedContainer.Name);
        Assert.Equal("optics-lab/prism", savedContainer.IconKey);

        // 3. Switching to another type or starting a new type removes the transient unavailable choice.
        editor.SelectedType = editor.Types.Single(entry => entry.Name == "Canned Food" && entry.IsItemType);
        Assert.DoesNotContain(editor.IconChoices, choice => choice.Key == "optics-lab/prism");

        editor.SelectedType = editor.Types.Single(entry => entry.Id == prismsId);
        Assert.Contains(editor.IconChoices, choice => choice.Key == "optics-lab/prism");

        await editor.NewItemTypeCommand.ExecuteAsync(null);
        Assert.DoesNotContain(editor.IconChoices, choice => choice.Key == "optics-lab/prism");

        // 4. Explicitly selecting Automatic clears the uninstalled external IconKey to null.
        editor.SelectedType = editor.Types.Single(entry => entry.Id == prismsId);
        editor.SelectedIcon = IconCatalog.Automatic;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        Assert.Null(editor.ValidationMessage);
        ItemTypeDetails clearedItem = Assert.Single(
            await builtInDb.Types.GetItemTypesAsync(),
            type => type.Id == prismsId);
        Assert.Null(clearedItem.IconKey);
        Assert.Same(IconCatalog.Automatic, editor.SelectedIcon);
        Assert.DoesNotContain(editor.IconChoices, choice => choice.Key == "optics-lab/prism");

        // 5. Explicitly selecting a built-in icon replaces the uninstalled external IconKey.
        editor.SelectedType = editor.Types.Single(entry => entry.Id == vaultId);
        editor.SelectedIcon = IconCatalog.For("wrench", editor.IconChoices);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved.", editor.StatusMessage);
        Assert.Null(editor.ValidationMessage);
        ContainerTypeDetails replacedContainer = Assert.Single(
            await builtInDb.Types.GetContainerTypesAsync(),
            type => type.Id == vaultId);
        Assert.Equal("wrench", replacedContainer.IconKey);
        Assert.Equal("wrench", editor.SelectedIcon?.Key);
        Assert.DoesNotContain(editor.IconChoices, choice => choice.Key == "optics-lab/prism");
    }

    [Fact]
    public async Task PluralIconPreview_ShowsOnlyForNonContentItemTypes_AndUpdatesOnIconNameAndKindChanges()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        ProfileIconDefinition pluralIcon = ProfileIconLoader.LoadFromJson(
            "dual-prism",
            """
            {
              "label": "Dual Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "pluralPath": "M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z"
            }
            """,
            "optics-lab",
            isBuiltIn: false);
        ProfileIconDefinition singleIcon = ProfileIconLoader.LoadFromJson(
            "single-lens",
            """
            {
              "label": "Single Lens",
              "viewBox": 24,
              "path": "M4 12h16"
            }
            """,
            "optics-lab",
            isBuiltIn: false);

        InventoryProfileDefinition opticsProfile = new(
            "optics-lab",
            "Optics Lab",
            "Optical tools.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes:
            [
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "Prisms"),
                    "Prisms",
                    ItemKind.Equipment,
                    DisplayOrder: 1,
                    IconKey: "optics-lab/dual-prism",
                    IsBuiltIn: false,
                    Fields: [],
                    ProfileKeys: ["optics-lab"]),
            ],
            ContainerTypes: [])
        {
            Icons = [pluralIcon, singleIcon],
        };
        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, opticsProfile],
            throwOnConflict: true);

        await using TestDatabase customDb = await TestDatabase.CreateWithProfileAsync(
            "optics-lab",
            Clock,
            catalog);

        TypeEditorViewModel editor = new(
            customDb.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            catalog.Profiles,
            "optics-lab",
            catalog);
        await editor.InitializeAsync();

        List<string?> changed = [];
        editor.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        // Ordinary Equipment / Food item types show the preview.
        editor.NewItemTypeCommand.Execute(null);
        Assert.True(editor.ShowPluralIconPreview);
        Assert.Equal("can", editor.PreviewIconKey);
        Assert.False(editor.HasCustomPluralPreviewIcon);

        // Switching to a custom plural icon updates PreviewIconKey & HasCustomPluralPreviewIcon.
        changed.Clear();
        editor.SelectedIcon = IconCatalog.For("optics-lab/dual-prism", editor.IconChoices);
        Assert.Equal("optics-lab/dual-prism", editor.PreviewIconKey);
        Assert.True(editor.HasCustomPluralPreviewIcon);
        Assert.Contains(nameof(TypeEditorViewModel.PreviewIconKey), changed);
        Assert.Contains(nameof(TypeEditorViewModel.HasCustomPluralPreviewIcon), changed);

        // Switching to an icon without pluralPath clears HasCustomPluralPreviewIcon.
        editor.SelectedIcon = IconCatalog.For("optics-lab/single-lens", editor.IconChoices);
        Assert.Equal("optics-lab/single-lens", editor.PreviewIconKey);
        Assert.False(editor.HasCustomPluralPreviewIcon);

        // Switching to Automatic uses Name / Kind fallback for PreviewIconKey.
        changed.Clear();
        editor.SelectedIcon = IconCatalog.Automatic;
        editor.Name = "Canned Food";
        Assert.Equal("can", editor.PreviewIconKey);
        Assert.Contains(nameof(TypeEditorViewModel.PreviewIconKey), changed);

        changed.Clear();
        editor.SelectedKind = editor.KindChoices.Single(choice => choice.Value == ItemKind.Equipment);
        Assert.True(editor.ShowPluralIconPreview);
        Assert.Contains(nameof(TypeEditorViewModel.ShowPluralIconPreview), changed);

        // Container types hide the plural item icon preview.
        editor.NewContainerTypeCommand.Execute(null);
        Assert.False(editor.ShowPluralIconPreview);

        // Content item types (Note, List, Attachment) hide the plural item icon preview.
        foreach (string contentTypeName in new[] { "Note", "List", "Attachment" })
        {
            editor.SelectedType = editor.Types.Single(type => type.IsItemType && type.Name == contentTypeName);
            Assert.True(editor.IsContentKind);
            Assert.False(editor.ShowPluralIconPreview);
        }
    }

    private async Task<TypeEditorViewModel> CreateEditorAsync(FakeConfirmationService? confirmations = null)
    {
        TypeEditorViewModel editor = new(
            Db.Types,
            confirmations ?? new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor());
        await editor.InitializeAsync();
        return editor;
    }

    private async Task<ItemTypeDetails?> GetItemTypeAsync(Guid id) =>
        (await Db.Types.GetItemTypesAsync()).SingleOrDefault(type => type.Id == id);
}

/// <summary>The delete-container dialog's choice, counts, and result.</summary>
public sealed class DeleteContainerViewModelTests
{
    [Fact]
    public void DefaultsToDeletingTheContents_AndShowsBothCounts()
    {
        DeleteContainerViewModel dialog = new("Top", new SubtreeSummary(4, 9, 2, 3));

        Assert.True(dialog.DeleteContents);
        Assert.False(dialog.KeepContents);
        Assert.Equal("Delete everything: 4 containers and 9 items.", dialog.DeleteContentsLabel);
        Assert.Equal("Keep contents: move 2 containers and 3 items to Unallocated.", dialog.KeepContentsLabel);
        Assert.Contains("every descendant", dialog.PreviewText);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void ChoosingKeepContents_SwitchesThePreviewAndConfirmsReparenting()
    {
        DeleteContainerViewModel dialog = new("Top", new SubtreeSummary(1, 1, 0, 0));
        bool closed = false;
        dialog.CloseRequested += () => closed = true;

        dialog.KeepContents = true;

        Assert.False(dialog.DeleteContents);
        Assert.True(dialog.KeepContents);
        Assert.Contains("Only this container is deleted", dialog.PreviewText);

        dialog.ConfirmCommand.Execute(null);

        Assert.Equal(ContainerDeleteMode.ReparentChildren, dialog.Result);
        Assert.True(closed);
        Assert.Equal("Delete everything: 1 container and 1 item.", dialog.DeleteContentsLabel);
        Assert.Equal("Keep contents: move 0 containers and 0 items to Unallocated.", dialog.KeepContentsLabel);
    }

    [Fact]
    public void ChoosingDeleteContents_ThenConfirming_ReturnsTheCascadeMode()
    {
        DeleteContainerViewModel dialog = new("Top", new SubtreeSummary(2, 2, 1, 1));

        dialog.KeepContents = true;
        dialog.DeleteContents = true;
        dialog.ConfirmCommand.Execute(null);

        Assert.False(dialog.KeepContents);
        Assert.Equal(ContainerDeleteMode.DeleteContents, dialog.Result);
    }

    [Fact]
    public void Cancel_ProducesNoResult()
    {
        DeleteContainerViewModel dialog = new("Top", new SubtreeSummary(1, 1, 0, 0));
        bool closed = false;
        dialog.CloseRequested += () => closed = true;

        dialog.CancelCommand.Execute(null);

        Assert.Null(dialog.Result);
        Assert.True(closed);
    }
}
