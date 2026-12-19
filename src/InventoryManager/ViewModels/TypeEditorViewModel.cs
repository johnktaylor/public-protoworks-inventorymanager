using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// Creates and edits item and container types. The list mixes both kinds and
/// the editor adapts: item types additionally choose Food or Equipment.
/// </summary>
public sealed partial class TypeEditorViewModel : ObservableObject
{
    private readonly IInventoryTypeService _typeService;
    private readonly IConfirmationService _confirmations;
    private readonly IDatabaseChangeMonitor _changes;
    private readonly IInventoryProfileCatalog? _profileCatalog;
    private readonly IReadOnlyList<IconChoice> _baseIconChoices;
    private readonly Dictionary<Guid, ItemTypeDetails> _itemTypes = [];
    private readonly Dictionary<Guid, ContainerTypeDetails> _containerTypes = [];
    private readonly HashSet<Guid> _confirmedRemovals = [];

    private Guid? _loadedTypeId;
    private TypeListEntry? _currentSelection;
    private EditorSnapshot? _loadedSnapshot;
    private IconChoice? _transientUnavailableIconChoice;
    private string? _unavailableIconKey;
    private bool _suppressSelection;
    private bool _suppressProfileFilter;
    private ItemKind _previousItemKind = ItemKind.Food;

    public TypeEditorViewModel(
        IInventoryTypeService typeService,
        IConfirmationService confirmations,
        IDatabaseChangeMonitor changes,
        IReadOnlyList<InventoryProfileSummary>? profiles = null,
        string? defaultProfileKey = null,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _typeService = typeService;
        _confirmations = confirmations;
        _changes = changes;
        _profileCatalog = profileCatalog;
        _baseIconChoices = IconCatalog.FromCatalog(profileCatalog);
        IconChoices = new ObservableCollection<IconChoice>(_baseIconChoices);

        List<ProfileFilterOption> filterOptions =
        [
            ProfileFilterOption.AllProfiles,
            ProfileFilterOption.CustomTypes,
        ];

        if (profiles is not null)
        {
            foreach (InventoryProfileSummary profile in profiles)
            {
                filterOptions.Add(ProfileFilterOption.ForProfile(profile));
            }
        }

        ProfileFilterOptions = filterOptions;

        ProfileFilterOption initialFilter = ProfileFilterOption.AllProfiles;
        if (profiles is { Count: > 0 } && !string.IsNullOrWhiteSpace(defaultProfileKey))
        {
            initialFilter = filterOptions.FirstOrDefault(option =>
                string.Equals(option.Key, defaultProfileKey.Trim(), StringComparison.Ordinal))
                ?? ProfileFilterOption.AllProfiles;
        }

        _suppressProfileFilter = true;
        SelectedProfileFilter = initialFilter;
        _suppressProfileFilter = false;
    }

    public ObservableCollection<TypeListEntry> Types { get; } = [];

    public IReadOnlyList<ProfileFilterOption> ProfileFilterOptions { get; }

    public bool ShowProfileFilter => ProfileFilterOptions.Count > 2;

    public ObservableCollection<FieldDefinitionEditorViewModel> Fields { get; } = [];

    /// <summary>
    /// Content kinds (Note, List, Attachment) are reserved for the built-in
    /// types, so a user-created type may only be Food or Equipment.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public IReadOnlyList<ItemKindChoice> KindChoices => ItemKindChoice.UserSelectable;

    /// <summary>
    /// A built-in content type keeps its reserved kind and shows it read-only
    /// instead of offering a kind the type editor cannot save.
    /// </summary>
    public bool IsContentKind => SelectedKind?.IsContent ?? false;

    public bool ShowPluralIconPreview => HasEditor && IsItemType && !IsContentKind;

    public string PreviewIconKey =>
        NodeIconKey.Resolve(NodeKind.Item, Name, _loadedTypeId ?? Guid.Empty, SelectedIcon?.Key, _profileCatalog);

    public bool HasCustomPluralPreviewIcon =>
        (_profileCatalog ?? InventoryProfileCatalog.BuiltIn)
            .TryGetIcon(PreviewIconKey, out ProfileIconDefinition? icon) &&
        !string.IsNullOrWhiteSpace(icon.PluralPathData);

    public ObservableCollection<IconChoice> IconChoices { get; }

    public event Action? CloseRequested;

    [ObservableProperty]
    public partial ProfileFilterOption? SelectedProfileFilter { get; set; }

    [ObservableProperty]
    public partial TypeListEntry? SelectedType { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteType))]
    [NotifyPropertyChangedFor(nameof(ShowPluralIconPreview))]
    public partial bool HasEditor { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluralIconPreview))]
    public partial bool IsItemType { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteType))]
    public partial bool IsBuiltIn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteType))]
    public partial bool IsNew { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewIconKey))]
    [NotifyPropertyChangedFor(nameof(HasCustomPluralPreviewIcon))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluralIconPreview))]
    public partial ItemKindChoice? SelectedKind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewIconKey))]
    [NotifyPropertyChangedFor(nameof(HasCustomPluralPreviewIcon))]
    public partial IconChoice? SelectedIcon { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    public partial string? ValidationMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>
    /// True once this editor has committed at least one save or delete, so the
    /// shell can tell a closed dialog apart from a real change.
    /// </summary>
    public bool HasSavedChanges { get; private set; }

    public bool CanDeleteType => HasEditor && !IsNew && !IsBuiltIn;

    partial void OnSelectedKindChanged(ItemKindChoice? value)
    {
        OnPropertyChanged(nameof(IsContentKind));

        if (value is null)
        {
            return;
        }

        // A new type follows its kind until the user deliberately picks a
        // different icon; an existing type keeps whatever is stored.
        if (IsItemType && IsNew && SelectedIcon is { } selectedIcon &&
            string.Equals(
                selectedIcon.Key,
                TypeIconKeys.DefaultForItem(_previousItemKind),
                StringComparison.Ordinal))
        {
            SelectedIcon = IconCatalog.For(TypeIconKeys.DefaultForItem(value.Value), IconChoices);
        }

        _previousItemKind = value.Value;
    }

    partial void OnSelectedProfileFilterChanged(ProfileFilterOption? value)
    {
        if (_suppressProfileFilter)
        {
            return;
        }

        Guid? currentId = _loadedTypeId;
        bool preserveEditor = HasUnsavedChanges();
        PopulateFilteredTypes(currentId, preserveEditor);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await ReloadAsync(selectId: null, cancellationToken);
    }

    partial void OnSelectedTypeChanged(TypeListEntry? value)
    {
        if (_suppressSelection)
        {
            return;
        }

        if (value is null)
        {
            if (!HasUnsavedChanges())
            {
                ClearEditor();
            }

            return;
        }

        if (_currentSelection is not null && value.Id == _currentSelection.Id)
        {
            return;
        }

        if (!HasUnsavedChanges())
        {
            LoadSelectedType(value);
            return;
        }

        // Revert the list selection immediately and ask asynchronously; the
        // editor must not silently discard changes while the question is open.
        TypeListEntry? previous = _currentSelection;
        _suppressSelection = true;
        SelectedType = previous;
        _suppressSelection = false;
        _ = ConfirmSelectionChangeSafeAsync(value);
    }

    private async Task ConfirmSelectionChangeSafeAsync(TypeListEntry requested)
    {
        try
        {
            await ConfirmSelectionChangeAsync(requested);
        }
        catch (Exception)
        {
            ValidationMessage = "The confirmation could not be shown. The current type is unchanged.";
        }
    }

    [RelayCommand]
    private async Task NewItemTypeAsync()
    {
        if (IsSaving || !await ConfirmDiscardIfNeededAsync())
        {
            return;
        }

        BeginNew(isItemType: true);
    }

    [RelayCommand]
    private async Task NewContainerTypeAsync()
    {
        if (IsSaving || !await ConfirmDiscardIfNeededAsync())
        {
            return;
        }

        BeginNew(isItemType: false);
    }

    private async Task ConfirmSelectionChangeAsync(TypeListEntry requested)
    {
        if (!await ConfirmDiscardIfNeededAsync())
        {
            return;
        }

        _suppressSelection = true;
        SelectedType = requested;
        _suppressSelection = false;
        LoadSelectedType(requested);
    }

    private async Task<bool> ConfirmDiscardIfNeededAsync()
    {
        if (!HasUnsavedChanges())
        {
            return true;
        }

        try
        {
            return await _confirmations.ConfirmAsync(
                "Discard changes?",
                "You have unsaved changes to this type. Discard them?",
                "Discard changes");
        }
        catch (Exception)
        {
            ValidationMessage = "The confirmation could not be shown. The current type is unchanged.";
            return false;
        }
    }

    private bool HasUnsavedChanges()
    {
        if (!HasEditor || _loadedSnapshot is not EditorSnapshot snapshot)
        {
            return false;
        }

        EditorSnapshot current = CaptureSnapshot();

        if (!string.Equals(current.Name, snapshot.Name, StringComparison.Ordinal) ||
            (IsItemType && current.Kind != snapshot.Kind) ||
            !string.Equals(current.IconKey, snapshot.IconKey, StringComparison.Ordinal) ||
            current.Fields.Count != snapshot.Fields.Count)
        {
            return true;
        }

        for (int index = 0; index < current.Fields.Count; index++)
        {
            if (current.Fields[index] != snapshot.Fields[index])
            {
                return true;
            }
        }

        return false;
    }

    private EditorSnapshot CaptureSnapshot() => new(
        Name,
        SelectedKind?.Value,
        SelectedIcon?.Key,
        Fields
            .Select(field => new FieldSnapshot(
                field.Id,
                field.Name,
                field.SelectedFieldType?.Value ?? FieldType.String,
                field.IsRequired,
                field.HelpText))
            .ToList());

    /// <summary>
    /// The ids the user was told this save would remove. The service refuses a
    /// save whose actual removals differ, so a field another writer added after
    /// the dialog opened cannot be deleted on this approval.
    /// </summary>
    private List<Guid>? ConfirmedRemovalIds() =>
        _confirmedRemovals.Count > 0 ? _confirmedRemovals.ToList() : null;

    [RelayCommand]
    private void AddField()
    {
        if (!HasEditor || IsSaving)
        {
            return;
        }

        Fields.Add(CreateFieldEditor(existing: null));
        RefreshFieldOrder();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving || !HasEditor)
        {
            return;
        }

        ValidationMessage = null;
        StatusMessage = null;

        string name = Name.Trim();
        if (name.Length == 0)
        {
            ValidationMessage = "Type name is required.";
            return;
        }

        ItemKind? selectedKind = SelectedKind?.Value;

        HashSet<string> fieldNames = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < Fields.Count; index++)
        {
            string fieldName = Fields[index].Name.Trim();

            if (fieldName.Length == 0)
            {
                ValidationMessage = "Every field needs a name.";
                return;
            }

            if (!fieldNames.Add(fieldName))
            {
                ValidationMessage = $"Field name '{fieldName}' is used more than once.";
                return;
            }
        }

        List<FieldDefinitionRequest> fieldRequests = Fields
            .Select((field, index) => field.ToRequest(index))
            .ToList();

        if (SelectedIcon is null)
        {
            ValidationMessage = "Choose an icon for the type.";
            return;
        }

        bool preserveUnavailableIcon =
            !IsNew &&
            _unavailableIconKey is not null &&
            string.Equals(SelectedIcon.Key, _unavailableIconKey, StringComparison.Ordinal);

        string? iconKey = preserveUnavailableIcon ? null : SelectedIcon.Key;
        bool useAutomaticIcon = !preserveUnavailableIcon && iconKey is null;
        IsSaving = true;
        _changes.BeginLocalWrite();

        try
        {
            Guid savedId;

            if (IsItemType)
            {
                if (selectedKind is not ItemKind kind)
                {
                    ValidationMessage = "Choose Food or Equipment.";
                    return;
                }

                // An existing type's kind is part of its identity: the domain
                // service rejects transitions to or from a content kind, and a
                // built-in type's kind is fixed outright. Report that here so the
                // dialog shows the invariant instead of a failed save.
                if (_loadedTypeId is Guid id && _itemTypes.TryGetValue(id, out ItemTypeDetails? originalType))
                {
                    bool changesContent = ItemKindRules.IsContent(originalType.Kind) !=
                                          ItemKindRules.IsContent(kind);
                    bool changesBuiltInKind = originalType.IsBuiltIn && originalType.Kind != kind;

                    if (changesContent)
                    {
                        ValidationMessage = "An existing type cannot change to or from a content kind. " +
                                            "Note, List, and Attachment are reserved for their built-in types.";
                        return;
                    }

                    if (changesBuiltInKind)
                    {
                        ValidationMessage = "The kind of a built-in type cannot be changed.";
                        return;
                    }
                }

                savedId = await _typeService.SaveItemTypeAsync(new SaveItemTypeRequest(
                    _loadedTypeId,
                    name,
                    kind,
                    fieldRequests,
                    ConfirmRemoveFields: _confirmedRemovals.Count > 0,
                    IconKey: iconKey,
                    UseAutomaticIcon: useAutomaticIcon,
                    ExpectedRemovedFieldIds: ConfirmedRemovalIds()));
            }
            else
            {
                savedId = await _typeService.SaveContainerTypeAsync(new SaveContainerTypeRequest(
                    _loadedTypeId,
                    name,
                    fieldRequests,
                    ConfirmRemoveFields: _confirmedRemovals.Count > 0,
                    IconKey: iconKey,
                    UseAutomaticIcon: useAutomaticIcon,
                    ExpectedRemovedFieldIds: ConfirmedRemovalIds()));
            }

            _confirmedRemovals.Clear();
            HasSavedChanges = true;
            await ReloadAsync(savedId, CancellationToken.None);
            StatusMessage = "Saved.";
        }
        catch (InventoryRuleException exception)
        {
            ValidationMessage = exception.Message;
        }
        catch (Exception)
        {
            ValidationMessage = "The type could not be saved. Try again.";
        }
        finally
        {
            _changes.EndLocalWrite();
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task DeleteTypeAsync()
    {
        if (IsSaving || !CanDeleteType || _loadedTypeId is not Guid typeId)
        {
            return;
        }

        bool confirmed;

        try
        {
            confirmed = await _confirmations.ConfirmAsync(
                "Delete type",
                $"Delete '{Name}' and its field definitions? This cannot be undone.",
                "Delete type");
        }
        catch (Exception)
        {
            ValidationMessage = "The confirmation could not be shown. The type was not deleted.";
            return;
        }

        if (!confirmed)
        {
            return;
        }

        ValidationMessage = null;
        IsSaving = true;
        _changes.BeginLocalWrite();

        try
        {
            if (IsItemType)
            {
                await _typeService.DeleteItemTypeAsync(typeId);
            }
            else
            {
                await _typeService.DeleteContainerTypeAsync(typeId);
            }

            HasSavedChanges = true;
            await ReloadAsync(selectId: null, CancellationToken.None);
            StatusMessage = "Deleted.";
        }
        catch (InventoryRuleException exception)
        {
            ValidationMessage = exception.Message;
        }
        catch (Exception)
        {
            ValidationMessage = "The type could not be deleted. Try again.";
        }
        finally
        {
            _changes.EndLocalWrite();
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        if (IsSaving)
        {
            // A save in flight must finish before the dialog can leave; the
            // window's Closing guard blocks the window-button path as well.
            return;
        }

        if (!await ConfirmDiscardIfNeededAsync())
        {
            return;
        }

        CloseRequested?.Invoke();
    }

    private async Task ReloadAsync(Guid? selectId, CancellationToken cancellationToken)
    {
        IReadOnlyList<ItemTypeDetails> itemTypes = await _typeService.GetItemTypesAsync(cancellationToken);
        IReadOnlyList<ContainerTypeDetails> containerTypes = await _typeService.GetContainerTypesAsync(cancellationToken);

        _itemTypes.Clear();
        foreach (ItemTypeDetails type in itemTypes)
        {
            _itemTypes[type.Id] = type;
        }

        _containerTypes.Clear();
        foreach (ContainerTypeDetails type in containerTypes)
        {
            _containerTypes[type.Id] = type;
        }

        PopulateFilteredTypes(selectId, preserveEditor: false);
    }

    private void PopulateFilteredTypes(Guid? selectId, bool preserveEditor)
    {
        _suppressSelection = true;

        Types.Clear();

        foreach (ItemTypeDetails type in _itemTypes.Values
                     .Where(type => MatchesProfileFilter(type, SelectedProfileFilter))
                     .OrderBy(type => type.Name, StringComparer.OrdinalIgnoreCase))
        {
            Types.Add(new TypeListEntry(
                type.Id,
                type.Name,
                $"Item - {type.Kind}",
                type.IsBuiltIn,
                IsItemType: true,
                type.Kind,
                NodeIconKey.Resolve(NodeKind.Item, type.Name, type.Id, type.IconKey, _profileCatalog)));
        }

        foreach (ContainerTypeDetails type in _containerTypes.Values
                     .Where(type => MatchesProfileFilter(type, SelectedProfileFilter))
                     .OrderBy(type => type.Name, StringComparer.OrdinalIgnoreCase))
        {
            Types.Add(new TypeListEntry(
                type.Id,
                type.Name,
                "Container",
                type.IsBuiltIn,
                IsItemType: false,
                Kind: null,
                NodeIconKey.Resolve(NodeKind.Container, type.Name, type.Id, type.IconKey, _profileCatalog)));
        }

        TypeListEntry? target = selectId is Guid id
            ? Types.FirstOrDefault(type => type.Id == id)
            : null;

        if (preserveEditor)
        {
            SelectedType = target;
            _suppressSelection = false;
            return;
        }

        target ??= Types.FirstOrDefault();
        SelectedType = target;
        _suppressSelection = false;

        if (target is null)
        {
            ClearEditor();
        }
        else
        {
            LoadSelectedType(target);
        }
    }

    private static bool MatchesProfileFilter(ItemTypeDetails type, ProfileFilterOption? filter)
    {
        if (filter is null)
        {
            return true;
        }

        bool isCustom = !type.IsBuiltIn && (type.ProfileKeys is null || type.ProfileKeys.Count == 0);

        if (filter.IsCustomOnly)
        {
            return isCustom;
        }

        if (filter.Key is null)
        {
            return true;
        }

        if (ItemKindRules.IsContent(type.Kind) || isCustom)
        {
            return true;
        }

        return type.ProfileKeys?.Contains(filter.Key, StringComparer.Ordinal) == true;
    }

    private static bool MatchesProfileFilter(ContainerTypeDetails type, ProfileFilterOption? filter)
    {
        if (filter is null)
        {
            return true;
        }

        bool isCustom = !type.IsBuiltIn && (type.ProfileKeys is null || type.ProfileKeys.Count == 0);

        if (filter.IsCustomOnly)
        {
            return isCustom;
        }

        if (filter.Key is null)
        {
            return true;
        }

        if (isCustom)
        {
            return true;
        }

        return type.ProfileKeys?.Contains(filter.Key, StringComparer.Ordinal) == true;
    }

    private void LoadSelectedType(TypeListEntry entry)
    {
        _confirmedRemovals.Clear();
        Fields.Clear();
        ValidationMessage = null;
        StatusMessage = null;

        if (entry.IsItemType && _itemTypes.TryGetValue(entry.Id, out ItemTypeDetails? itemType))
        {
            IsItemType = true;
            _loadedTypeId = itemType.Id;
            IsNew = false;
            IsBuiltIn = itemType.IsBuiltIn;
            Name = itemType.Name;
            SelectedKind = ItemKindChoice.For(itemType.Kind);
            _previousItemKind = itemType.Kind;
            SelectedIcon = ResolveIconChoiceForLoadedType(itemType.IconKey);
            AddFieldEditors(itemType.Fields);
        }
        else if (!entry.IsItemType && _containerTypes.TryGetValue(entry.Id, out ContainerTypeDetails? containerType))
        {
            IsItemType = false;
            _loadedTypeId = containerType.Id;
            IsNew = false;
            IsBuiltIn = containerType.IsBuiltIn;
            Name = containerType.Name;
            SelectedKind = null;
            SelectedIcon = ResolveIconChoiceForLoadedType(containerType.IconKey);
            AddFieldEditors(containerType.Fields);
        }
        else
        {
            ClearEditor();
            return;
        }

        HasEditor = true;
        _currentSelection = entry;
        NotifyIconPreviewChanged();
        RefreshFieldOrder();
        _loadedSnapshot = CaptureSnapshot();
    }

    private void BeginNew(bool isItemType)
    {
        _suppressSelection = true;
        SelectedType = null;
        _suppressSelection = false;

        _confirmedRemovals.Clear();
        Fields.Clear();
        _loadedTypeId = null;
        _currentSelection = null;

        IsNew = true;
        IsBuiltIn = false;
        IsItemType = isItemType;
        HasEditor = true;
        Name = string.Empty;
        _previousItemKind = ItemKind.Food;
        SelectedKind = isItemType ? ItemKindChoice.For(ItemKind.Food) : null;
        ClearTransientUnavailableIcon();
        SelectedIcon = IconCatalog.For(
            isItemType
                ? TypeIconKeys.DefaultForItem(ItemKind.Food)
                : TypeIconKeys.DefaultForContainer(),
            _baseIconChoices);
        ValidationMessage = null;
        StatusMessage = null;

        NotifyIconPreviewChanged();
        RefreshFieldOrder();
        _loadedSnapshot = CaptureSnapshot();
    }

    private void ClearEditor()
    {
        _confirmedRemovals.Clear();
        Fields.Clear();
        _loadedTypeId = null;
        _currentSelection = null;
        _loadedSnapshot = null;
        HasEditor = false;
        IsNew = true;
        IsBuiltIn = false;
        IsItemType = false;
        Name = string.Empty;
        SelectedKind = null;
        SelectedIcon = null;
        ClearTransientUnavailableIcon();
        _previousItemKind = ItemKind.Food;
        ValidationMessage = null;
        StatusMessage = null;
        NotifyIconPreviewChanged();
    }

    private void NotifyIconPreviewChanged()
    {
        OnPropertyChanged(nameof(ShowPluralIconPreview));
        OnPropertyChanged(nameof(PreviewIconKey));
        OnPropertyChanged(nameof(HasCustomPluralPreviewIcon));
    }

    private IconChoice ResolveIconChoiceForLoadedType(string? storedIconKey)
    {
        if (string.IsNullOrEmpty(storedIconKey))
        {
            ClearTransientUnavailableIcon();
            return IconCatalog.Automatic;
        }

        IconChoice? existing = _baseIconChoices.FirstOrDefault(
            choice => string.Equals(choice.Key, storedIconKey, StringComparison.Ordinal));

        if (existing is not null)
        {
            ClearTransientUnavailableIcon();
            return existing;
        }

        if (TypeIconKeys.IsNamespacedExternalKey(storedIconKey))
        {
            if (_transientUnavailableIconChoice is not null &&
                string.Equals(_unavailableIconKey, storedIconKey, StringComparison.Ordinal))
            {
                return _transientUnavailableIconChoice;
            }

            ClearTransientUnavailableIcon();
            IconChoice unavailable = IconCatalog.CreateUnavailable(storedIconKey);
            _transientUnavailableIconChoice = unavailable;
            _unavailableIconKey = storedIconKey;
            IconChoices.Add(unavailable);
            return unavailable;
        }

        ClearTransientUnavailableIcon();
        return IconCatalog.Automatic;
    }

    private void ClearTransientUnavailableIcon()
    {
        if (_transientUnavailableIconChoice is not null)
        {
            IconChoices.Remove(_transientUnavailableIconChoice);
            _transientUnavailableIconChoice = null;
        }

        _unavailableIconKey = null;
    }

    private void AddFieldEditors(IReadOnlyList<FieldDefinitionDetails> definitions)
    {
        foreach (FieldDefinitionDetails definition in definitions
                     .OrderBy(field => field.DisplayOrder)
                     .ThenBy(field => field.Name, StringComparer.OrdinalIgnoreCase))
        {
            Fields.Add(CreateFieldEditor(definition));
        }
    }

    private FieldDefinitionEditorViewModel CreateFieldEditor(FieldDefinitionDetails? existing) =>
        new(existing, RemoveFieldAsync, MoveFieldUp, MoveFieldDown);

    private async Task RemoveFieldAsync(FieldDefinitionEditorViewModel field)
    {
        if (IsSaving)
        {
            return;
        }

        if (field.Id is Guid id)
        {
            string displayName = string.IsNullOrWhiteSpace(field.Name) ? "this field" : $"'{field.Name}'";

            bool confirmed;

            try
            {
                confirmed = await _confirmations.ConfirmAsync(
                    "Remove field",
                    $"Removing {displayName} also deletes its values. Continue?",
                    "Remove field");
            }
            catch (Exception)
            {
                ValidationMessage = "The confirmation could not be shown. The field was not removed.";
                return;
            }

            if (!confirmed)
            {
                return;
            }

            _confirmedRemovals.Add(id);
        }

        Fields.Remove(field);
        RefreshFieldOrder();
    }

    private void MoveFieldUp(FieldDefinitionEditorViewModel field)
    {
        if (IsSaving)
        {
            return;
        }

        int index = Fields.IndexOf(field);

        if (index > 0)
        {
            Fields.Move(index, index - 1);
            RefreshFieldOrder();
        }
    }

    private void MoveFieldDown(FieldDefinitionEditorViewModel field)
    {
        if (IsSaving)
        {
            return;
        }

        int index = Fields.IndexOf(field);

        if (index >= 0 && index < Fields.Count - 1)
        {
            Fields.Move(index, index + 1);
            RefreshFieldOrder();
        }
    }

    private void RefreshFieldOrder()
    {
        for (int index = 0; index < Fields.Count; index++)
        {
            Fields[index].CanMoveUp = index > 0;
            Fields[index].CanMoveDown = index < Fields.Count - 1;
        }
    }

    private sealed record EditorSnapshot(
        string Name,
        ItemKind? Kind,
        string? IconKey,
        IReadOnlyList<FieldSnapshot> Fields);

    private sealed record FieldSnapshot(
        Guid? Id,
        string Name,
        FieldType Type,
        bool IsRequired,
        string? HelpText);
}
