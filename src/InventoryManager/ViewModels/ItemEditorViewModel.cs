using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// Adds or edits an item. Item types are filtered by the selected kind, and the
/// dynamic field rows follow the selected type's definitions. Note, List, and
/// Attachment items are ordinary leaves whose payload is edited in the matching
/// section; quantity and dates are not shown for them.
/// </summary>
public sealed partial class ItemEditorViewModel : FieldEditorViewModelBase
{
    private const int AttachmentCopyBufferSize = 81920;

    private readonly IInventoryService _inventory;
    private readonly IConfirmationService _confirmations;
    private readonly IDatabaseChangeMonitor _changes;
    private readonly IItemAttachmentService? _attachments;
    private readonly IFilePickerService? _files;
    private readonly string? _activeDatabasePath;
    private readonly IReadOnlyList<string>? _knownDatabasePaths;
    private readonly IReadOnlyList<ItemTypeDetails> _allItemTypes;
    private readonly NodeDetails? _existing;
    private readonly ITreeQueryService? _tree;
    private DateTimeOffset? _lastKnownUpdatedAt;
    private bool _suppressTypeChange;
    private string? _pendingAttachmentPath;

    public ItemEditorViewModel(
        IInventoryService inventory,
        IConfirmationService confirmations,
        IDatabaseChangeMonitor changes,
        IReadOnlyList<ItemTypeDetails> itemTypes,
        IReadOnlyList<ParentOption> parentOptions,
        NodeDetails? existing,
        Guid defaultParentId,
        IItemAttachmentService? attachments = null,
        IFilePickerService? files = null,
        string? activeDatabasePath = null,
        IReadOnlyList<string>? knownDatabasePaths = null,
        IReadOnlyList<InventoryProfileSummary>? profiles = null,
        string? defaultProfileKey = null,
        ITreeQueryService? tree = null)
    {
        _inventory = inventory;
        _confirmations = confirmations;
        _changes = changes;
        _attachments = attachments;
        _files = files;
        _activeDatabasePath = activeDatabasePath;
        _knownDatabasePaths = knownDatabasePaths;
        _allItemTypes = itemTypes;
        _existing = existing;
        _tree = tree;
        _lastKnownUpdatedAt = existing?.UpdatedAt;
        ParentOptions = parentOptions;

        List<ProfileFilterOption> filterOptions = [ProfileFilterOption.AllProfiles];
        if (profiles is not null)
        {
            foreach (InventoryProfileSummary profile in profiles)
            {
                filterOptions.Add(ProfileFilterOption.ForProfile(profile));
            }
        }

        ProfileFilterOptions = filterOptions;

        InitializeValues(existing?.FieldValues ?? []);

        Name = existing?.Name ?? string.Empty;
        Quantity = existing is null ? 1m : NumericRules.ToEditableDecimal(existing.Quantity);
        MinimumQuantity = existing is null
            ? 0m
            : NumericRules.ToEditableDecimal(existing.MinimumQuantity) ?? 0m;

        if (existing is not null && Quantity is null)
        {
            ValidationMessage = "The stored quantity is outside the editable range; enter a new value.";
        }

        ExpiryDate = ToDateTimeOffset(existing?.ExpiryDate);
        MaintenanceDate = ToDateTimeOffset(existing?.MaintenanceDate);

        Guid parentId = existing?.ParentContainerId ?? defaultParentId;
        SelectedParent = ParentOptions.FirstOrDefault(option => option.Id == parentId)
            ?? (ParentOptions.Count > 0 ? ParentOptions[0] : null);

        ItemTypeDetails? initialType = existing is null
            ? null
            : _allItemTypes.FirstOrDefault(type => type.Id == existing.TypeId);

        ProfileFilterOption initialFilter = ResolveInitialProfileFilter(
            ProfileFilterOptions,
            initialType,
            defaultProfileKey);

        ItemKind kind = initialType?.Kind ?? ResolveDefaultAddKind(initialFilter);

        _suppressTypeChange = true;
        SelectedProfileFilter = initialFilter;
        SelectedKind = ItemKindChoice.For(kind);
        FillItemTypes(kind);
        SelectedItemType = initialType is not null && ItemTypes.Contains(initialType)
            ? initialType
            : ItemTypes.FirstOrDefault();
        _suppressTypeChange = false;

        RebuildFieldRows(SelectedItemType?.Fields);
        LoadContent(existing);
    }

    public string Title => _existing is null ? "Add item" : "Edit item";

    public bool IsEdit => _existing is not null;

    /// <summary>The stored id, read-only. Null while adding, when no id exists yet.</summary>
    public string? NodeIdText => _existing?.Id.ToString("D");

    public bool HasNodeId => _existing is not null;

    public IReadOnlyList<ParentOption> ParentOptions { get; }

    public IReadOnlyList<ProfileFilterOption> ProfileFilterOptions { get; }

    public bool ShowProfileFilter => ProfileFilterOptions.Count > 1 && !IsContentItem;

    /// <summary>
    /// Add offers every kind, including the reserved content leaves. An existing
    /// content item can only keep its own kind, and an existing ordinary item can
    /// only change between Food and Equipment, because a retype to or from a
    /// content kind is forbidden.
    /// </summary>
    public IReadOnlyList<ItemKindChoice> KindChoices =>
        _existing is null
            ? ItemKindChoice.All
            : _existing.ItemKind is ItemKind existingKind && ItemKindRules.IsContent(existingKind)
                ? [ItemKindChoice.For(existingKind)]
                : ItemKindChoice.UserSelectable;

    public ObservableCollection<ItemTypeDetails> ItemTypes { get; } = [];

    public bool HasItemTypes => ItemTypes.Count > 0;

    public bool HasNoItemTypes => !HasItemTypes;

    public event Action<bool>? CloseRequested;

    public EditorSaveResult? Result { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial decimal? Quantity { get; set; }

    /// <summary>
    /// The desired level to keep on hand. Only shown for ordinary Food and
    /// Equipment items; 0 means no minimum.
    /// </summary>
    [ObservableProperty]
    public partial decimal? MinimumQuantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExpiryDate))]
    [NotifyPropertyChangedFor(nameof(CanClearExpiryDate))]
    public partial DateTimeOffset? ExpiryDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMaintenanceDate))]
    [NotifyPropertyChangedFor(nameof(CanClearMaintenanceDate))]
    public partial DateTimeOffset? MaintenanceDate { get; set; }

    [ObservableProperty]
    public partial ProfileFilterOption? SelectedProfileFilter { get; set; }

    [ObservableProperty]
    public partial ItemKindChoice? SelectedKind { get; set; }

    [ObservableProperty]
    public partial ItemTypeDetails? SelectedItemType { get; set; }

    [ObservableProperty]
    public partial ParentOption? SelectedParent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    public partial string? ValidationMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseAttachmentActions))]
    [NotifyPropertyChangedFor(nameof(CanClearExpiryDate))]
    [NotifyPropertyChangedFor(nameof(CanClearMaintenanceDate))]
    public partial bool IsSaving { get; set; }

    partial void OnIsSavingChanged(bool value)
    {
        foreach (ItemAttachmentViewModel attachment in Attachments)
        {
            attachment.NotifyActionStateChanged();
        }
    }

    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);

    /// <summary>
    /// True when a date is set, so the Clear button next to each date picker is
    /// only offered when there is something to clear.
    /// </summary>
    public bool HasExpiryDate => ExpiryDate is not null;

    public bool HasMaintenanceDate => MaintenanceDate is not null;

    /// <summary>
    /// A date may only be cleared when it is set and no save is in flight, so a
    /// click cannot change the dialog after the save snapshot was taken.
    /// </summary>
    public bool CanClearExpiryDate => HasExpiryDate && !IsSaving;

    public bool CanClearMaintenanceDate => HasMaintenanceDate && !IsSaving;

    /// <summary>
    /// True when the attachment row's Save as button may run. While a save is in
    /// flight the button is disabled.
    /// </summary>
    public bool CanUseAttachmentActions => !IsSaving;

    // --- Content editing (Note / List / Attachment) ---

    public ObservableCollection<ItemListEntryEditorViewModel> ListItems { get; } = [];

    public ObservableCollection<ItemAttachmentViewModel> Attachments { get; } = [];

    [ObservableProperty]
    public partial string Notes { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewListItemText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingAttachment))]
    public partial string? PendingAttachmentFileName { get; set; }

    public bool HasPendingAttachment => !string.IsNullOrWhiteSpace(PendingAttachmentFileName);

    public bool HasReachedListItemLimit => ListItems.Count >= ItemContentRules.MaxListEntriesPerListItem;

    public bool IsNoteItem => CurrentKind == ItemKind.Note;

    public bool IsListItem => CurrentKind == ItemKind.List;

    public bool IsAttachmentItem => CurrentKind == ItemKind.Attachment;

    public bool IsContentItem => IsNoteItem || IsListItem || IsAttachmentItem;

    /// <summary>Quantity, expiry, and maintenance only apply to Food and Equipment.</summary>
    public bool ShowInventoryFields => !IsContentItem;

    public bool CanChooseAttachment => _files is not null && _attachments is not null;

    private ItemKind? CurrentKind => SelectedItemType?.Kind ?? SelectedKind?.Value;

    partial void OnSelectedProfileFilterChanged(ProfileFilterOption? value)
    {
        if (_suppressTypeChange)
        {
            return;
        }

        ItemKind kind = SelectedKind?.Value ?? ItemKind.Food;
        Guid? currentTypeId = SelectedItemType?.Id;

        _suppressTypeChange = true;
        if (_existing is null && ItemKindRules.IsUserSelectable(kind))
        {
            bool hasCurrentKind = _allItemTypes.Any(type =>
                type.Kind == kind && MatchesProfileFilter(type, value));

            if (!hasCurrentKind)
            {
                ItemKind alternateKind = kind == ItemKind.Food ? ItemKind.Equipment : ItemKind.Food;
                if (_allItemTypes.Any(type =>
                        type.Kind == alternateKind && MatchesProfileFilter(type, value)))
                {
                    kind = alternateKind;
                    SelectedKind = ItemKindChoice.For(alternateKind);
                }
            }
        }

        FillItemTypes(kind);
        SelectedItemType = (currentTypeId is Guid id
            ? ItemTypes.FirstOrDefault(type => type.Id == id)
            : null) ?? ItemTypes.FirstOrDefault();
        _suppressTypeChange = false;

        NotifyContentPropertiesChanged();
        RebuildFieldRows(SelectedItemType?.Fields);
    }

    partial void OnSelectedKindChanged(ItemKindChoice? value)
    {
        NotifyContentPropertiesChanged();

        if (_suppressTypeChange || value is null)
        {
            return;
        }

        Guid? currentTypeId = SelectedItemType?.Id;

        _suppressTypeChange = true;
        FillItemTypes(value.Value);
        SelectedItemType = (currentTypeId is Guid id
            ? ItemTypes.FirstOrDefault(type => type.Id == id)
            : null) ?? ItemTypes.FirstOrDefault();
        _suppressTypeChange = false;

        RebuildFieldRows(SelectedItemType?.Fields);
    }

    partial void OnSelectedItemTypeChanged(ItemTypeDetails? value)
    {
        NotifyContentPropertiesChanged();

        if (_suppressTypeChange)
        {
            return;
        }

        RebuildFieldRows(value?.Fields);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving)
        {
            return;
        }

        ValidationMessage = null;

        if (!Validate())
        {
            return;
        }

        if (SelectedItemType is not ItemTypeDetails type ||
            SelectedParent is not ParentOption parent ||
            Quantity is not decimal quantity ||
            MinimumQuantity is not decimal minimumQuantity)
        {
            ValidationMessage = "Complete the required fields.";
            return;
        }

        bool hasDiscard = HasDiscardWarning;
        if (!await ConfirmDiscardAsync(_confirmations))
        {
            return;
        }

        bool typeChanged = _existing is not null && _existing.TypeId != type.Id;
        bool confirmTypeChange = typeChanged && hasDiscard;

        Guid parentId = parent.Id;
        double quantityValue = (double)quantity;
        // Content items carry no quantity, so the service rejects a non-zero
        // minimum; the editor sends zero for them even though the row is hidden.
        double minimumValue = IsContentItem ? 0 : (double)minimumQuantity;
        DateOnly? expiryDate = ToDateOnly(ExpiryDate);
        DateOnly? maintenanceDate = ToDateOnly(MaintenanceDate);
        IReadOnlyList<FieldValueInput> fieldValues = BuildFieldInputs();
        string name = Name.Trim();

        IsSaving = true;
        _changes.BeginLocalWrite();
        bool saveSucceeded = false;

        try
        {
            Guid savedId = _existing is null
                ? await CreateAsync(
                    name,
                    type,
                    parentId,
                    quantityValue,
                    minimumValue,
                    expiryDate,
                    maintenanceDate,
                    fieldValues)
                : await UpdateAsync(
                    name,
                    type,
                    parentId,
                    quantityValue,
                    minimumValue,
                    expiryDate,
                    maintenanceDate,
                    fieldValues,
                    confirmTypeChange);

            Result = new EditorSaveResult(savedId, parentId, _existing is null);
            saveSucceeded = true;
        }
        catch (InventoryRuleException exception)
        {
            ValidationMessage = await ResolveSaveFailureAsync(
                exception,
                _tree,
                _existing?.Id,
                NodeKind.Item,
                updatedAt => _lastKnownUpdatedAt = updatedAt);
        }
        catch (Exception)
        {
            ValidationMessage = "The item could not be saved. Try again.";
        }
        finally
        {
            _changes.EndLocalWrite();
            IsSaving = false;
        }

        // Close only after the guard flag is reset: the window cancels a close
        // while IsSaving is true, and this event closes the dialog.
        if (saveSucceeded)
        {
            CloseRequested?.Invoke(true);
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    // The date pickers have no clear affordance of their own; clearing the
    // property makes the save write a null date.
    [RelayCommand]
    private void ClearExpiryDate() => ExpiryDate = null;

    [RelayCommand]
    private void ClearMaintenanceDate() => MaintenanceDate = null;

    [RelayCommand(CanExecute = nameof(CanAddListItem))]
    private void AddListItem()
    {
        string text = NewListItemText.Trim();

        if (text.Length == 0 || HasReachedListItemLimit)
        {
            return;
        }

        ListItems.Add(new ItemListEntryEditorViewModel(this, null, text, false));
        NewListItemText = string.Empty;
        AddListItemCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddListItem() =>
        !string.IsNullOrWhiteSpace(NewListItemText) && !HasReachedListItemLimit;

    partial void OnNewListItemTextChanged(string value) =>
        AddListItemCommand.NotifyCanExecuteChanged();

    internal void MoveListItemUp(ItemListEntryEditorViewModel row)
    {
        int index = ListItems.IndexOf(row);

        if (index <= 0)
        {
            return;
        }

        ListItems.Move(index, index - 1);
        row.NotifyAutomationNamesChanged();
        ListItems[index].NotifyAutomationNamesChanged();
    }

    internal void MoveListItemDown(ItemListEntryEditorViewModel row)
    {
        int index = ListItems.IndexOf(row);

        if (index < 0 || index >= ListItems.Count - 1)
        {
            return;
        }

        ListItems.Move(index, index + 1);
        row.NotifyAutomationNamesChanged();
        ListItems[index].NotifyAutomationNamesChanged();
    }

    internal void RemoveListItem(ItemListEntryEditorViewModel row)
    {
        ListItems.Remove(row);
        AddListItemCommand.NotifyCanExecuteChanged();
    }

    internal int IndexOfListItem(ItemListEntryEditorViewModel row) => ListItems.IndexOf(row);

    [RelayCommand]
    private async Task ChooseAttachmentFileAsync()
    {
        if (_files is null || IsSaving)
        {
            return;
        }

        string? path;

        try
        {
            path = await _files.PickAttachmentAsync();
        }
        catch (Exception)
        {
            ValidationMessage = "The file picker could not be shown.";
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _pendingAttachmentPath = path;
        PendingAttachmentFileName = Path.GetFileName(path);

        // A new Attachment item is named after the chosen file unless the user
        // already typed a name. They can still rename it before saving.
        if (string.IsNullOrWhiteSpace(Name))
        {
            Name = PendingAttachmentFileName ?? string.Empty;
        }
    }

    [RelayCommand]
    private void ClearPendingAttachment()
    {
        _pendingAttachmentPath = null;
        PendingAttachmentFileName = null;
    }

    internal async Task SaveAttachmentAsAsync(ItemAttachmentViewModel attachment)
    {
        if (_attachments is null || _files is null || IsSaving)
        {
            return;
        }

        ValidationMessage = null;

        try
        {
            string? destination = await _files.PickAttachmentSaveTargetAsync(attachment.FileName);

            if (string.IsNullOrWhiteSpace(destination))
            {
                return;
            }

            string fullPath = Path.GetFullPath(destination);
            AttachmentDestinationGuard.EnsureSafe(fullPath, _activeDatabasePath, _knownDatabasePaths);

            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string temporaryPath = $"{fullPath}.tmp-{Guid.NewGuid():N}";

            try
            {
                using ItemAttachmentContent content = await _attachments.OpenReadAsync(attachment.Id);

                await using (FileStream output = new(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    AttachmentCopyBufferSize,
                    useAsync: true))
                {
                    await content.Content.CopyToAsync(output);
                }

                // Re-check right before the move: a database file could have
                // appeared at the destination while the bytes were written.
                AttachmentDestinationGuard.EnsureSafe(
                    fullPath,
                    _activeDatabasePath,
                    _knownDatabasePaths);
                File.Move(temporaryPath, fullPath, overwrite: true);
            }
            catch
            {
                TryDelete(temporaryPath);
                throw;
            }
        }
        catch (InventoryRuleException exception)
        {
            ValidationMessage = await ResolveSaveFailureAsync(
                exception,
                _tree,
                _existing?.Id,
                NodeKind.Item,
                updatedAt => _lastKnownUpdatedAt = updatedAt);
        }
        catch (Exception)
        {
            ValidationMessage = "The attachment could not be saved. Try again.";
        }
    }

    private void LoadContent(NodeDetails? existing)
    {
        if (existing?.ItemKind == ItemKind.Note)
        {
            Notes = existing.NoteText ?? string.Empty;
            return;
        }

        if (existing?.ItemKind == ItemKind.List && existing.ListEntries is { } entries)
        {
            foreach (ItemListEntryView entry in entries)
            {
                ListItems.Add(new ItemListEntryEditorViewModel(
                    this,
                    entry.Id,
                    entry.Text,
                    entry.IsChecked));
            }

            AddListItemCommand.NotifyCanExecuteChanged();
            return;
        }

        if (existing?.ItemKind == ItemKind.Attachment && existing.Attachment is { } attachment)
        {
            Attachments.Add(new ItemAttachmentViewModel(this, attachment));
        }
    }

    private Task<Guid> CreateAsync(
        string name,
        ItemTypeDetails type,
        Guid parentId,
        double quantity,
        double minimumQuantity,
        DateOnly? expiryDate,
        DateOnly? maintenanceDate,
        IReadOnlyList<FieldValueInput> fieldValues)
    {
        if (type.Kind == ItemKind.Attachment)
        {
            return CreateAttachmentAsync(name, parentId);
        }

        return _inventory.CreateItemAsync(new CreateItemRequest(
            name,
            type.Id,
            parentId,
            quantity,
            expiryDate,
            maintenanceDate,
            fieldValues,
            NoteText: type.Kind == ItemKind.Note ? Notes : null,
            ListEntries: type.Kind == ItemKind.List ? BuildListEntryInputs() : null,
            MinimumQuantity: minimumQuantity));
    }

    private async Task<Guid> CreateAttachmentAsync(string name, Guid parentId)
    {
        if (_attachments is null)
        {
            throw new InventoryRuleException("The attachment service is not available.");
        }

        if (_pendingAttachmentPath is null)
        {
            throw new InventoryRuleException("Choose a file to attach.");
        }

        string fileName = Path.GetFileName(_pendingAttachmentPath);

        await using FileStream stream = File.OpenRead(_pendingAttachmentPath);
        ItemAttachmentView added = await _attachments.AddAsync(
            parentId,
            fileName,
            contentType: null,
            stream,
            itemName: name,
            fieldValues: BuildFieldInputs());

        return added.Id;
    }

    private async Task<Guid> UpdateAsync(
        string name,
        ItemTypeDetails type,
        Guid parentId,
        double quantity,
        double minimumQuantity,
        DateOnly? expiryDate,
        DateOnly? maintenanceDate,
        IReadOnlyList<FieldValueInput> fieldValues,
        bool confirmTypeChange)
    {
        Guid itemId = _existing!.Id;

        if (type.Kind == ItemKind.Attachment)
        {
            await UpdateAttachmentAsync(name, parentId);
            return itemId;
        }

        await _inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            name,
            type.Id,
            parentId,
            quantity,
            expiryDate,
            maintenanceDate,
            fieldValues,
            confirmTypeChange,
            ExpectedUpdatedAt: _lastKnownUpdatedAt,
            NoteText: type.Kind == ItemKind.Note ? Notes : null,
            ListEntries: type.Kind == ItemKind.List ? BuildListEntryInputs() : null,
            MinimumQuantity: minimumQuantity));

        return itemId;
    }

    private async Task UpdateAttachmentAsync(string name, Guid parentId)
    {
        if (_attachments is null)
        {
            throw new InventoryRuleException("The attachment service is not available.");
        }

        if (_pendingAttachmentPath is not null)
        {
            string fileName = Path.GetFileName(_pendingAttachmentPath);

            await using FileStream stream = File.OpenRead(_pendingAttachmentPath);

            // Replacing the bytes must not discard the display content type the
            // user chose earlier, and the editor's field rows must be persisted
            // together with the file. The parent move travels in the same
            // transaction so a failed move cannot leave the replacement committed.
            await _attachments.ReplaceAsync(
                _existing!.Id,
                name,
                fileName,
                contentType: _existing.Attachment?.ContentType,
                stream,
                expectedUpdatedAt: _lastKnownUpdatedAt,
                fieldValues: BuildFieldInputs(),
                newContainerId: parentId);

            return;
        }

        await _inventory.UpdateItemAsync(new UpdateItemRequest(
            _existing!.Id,
            name,
            _existing.TypeId,
            parentId,
            Quantity is decimal quantity ? (double)quantity : 1,
            ToDateOnly(ExpiryDate),
            ToDateOnly(MaintenanceDate),
            BuildFieldInputs(),
            ExpectedUpdatedAt: _lastKnownUpdatedAt));
    }

    private List<ItemListEntryInput> BuildListEntryInputs() =>
        ListItems
            .Select(row => new ItemListEntryInput(row.Id, row.Text, row.IsChecked))
            .ToList();

    private bool Validate()
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Name is required.");
        }

        if (SelectedItemType is null)
        {
            errors.Add("Choose an item type.");
        }

        if (SelectedParent is null)
        {
            errors.Add("Choose a parent container.");
        }

        if (!IsContentItem && (Quantity is null || Quantity < 0))
        {
            errors.Add("Quantity must be zero or greater.");
        }

        if (!IsContentItem && (MinimumQuantity is null || MinimumQuantity < 0))
        {
            errors.Add("Minimum quantity must be zero or greater.");
        }

        if (_existing is null && IsAttachmentItem && _pendingAttachmentPath is null)
        {
            errors.Add("Choose a file to attach.");
        }

        if (IsAttachmentItem && _existing is not null && _attachments is null)
        {
            errors.Add("The attachment service is not available.");
        }

        bool fieldsValid = ValidateFieldRows();

        if (errors.Count > 0)
        {
            ValidationMessage = string.Join(" ", errors);
            return false;
        }

        if (!fieldsValid)
        {
            ValidationMessage = "Complete the required fields.";
            return false;
        }

        return true;
    }

    private void FillItemTypes(ItemKind kind)
    {
        ItemTypes.Clear();

        // The type service returns the configured display order, which puts the
        // common built-ins (Canned Food first) ahead of user types.
        foreach (ItemTypeDetails type in _allItemTypes.Where(type =>
                     type.Kind == kind && MatchesProfileFilter(type, SelectedProfileFilter)))
        {
            ItemTypes.Add(type);
        }

        OnPropertyChanged(nameof(HasItemTypes));
        OnPropertyChanged(nameof(HasNoItemTypes));
    }

    private ItemKind ResolveDefaultAddKind(ProfileFilterOption filter)
    {
        if (filter.Key is null)
        {
            return ItemKind.Food;
        }

        bool hasFood = _allItemTypes.Any(type =>
            type.Kind == ItemKind.Food && MatchesProfileFilter(type, filter));
        if (hasFood)
        {
            return ItemKind.Food;
        }

        bool hasEquipment = _allItemTypes.Any(type =>
            type.Kind == ItemKind.Equipment && MatchesProfileFilter(type, filter));

        return hasEquipment ? ItemKind.Equipment : ItemKind.Food;
    }

    private static ProfileFilterOption ResolveInitialProfileFilter(
        IReadOnlyList<ProfileFilterOption> options,
        ItemTypeDetails? initialType,
        string? defaultProfileKey)
    {
        if (options.Count <= 1)
        {
            return ProfileFilterOption.AllProfiles;
        }

        ProfileFilterOption? defaultOption = string.IsNullOrWhiteSpace(defaultProfileKey)
            ? null
            : options.FirstOrDefault(option =>
                string.Equals(option.Key, defaultProfileKey.Trim(), StringComparison.Ordinal));

        if (initialType is null ||
            ItemKindRules.IsContent(initialType.Kind) ||
            IsCustomItemType(initialType))
        {
            return defaultOption ?? ProfileFilterOption.AllProfiles;
        }

        if (defaultOption is not null && MatchesProfileFilter(initialType, defaultOption))
        {
            return defaultOption;
        }

        if (initialType.ProfileKeys is { Count: > 0 } keys)
        {
            foreach (string key in keys)
            {
                ProfileFilterOption? match = options.FirstOrDefault(option =>
                    string.Equals(option.Key, key, StringComparison.Ordinal));
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return ProfileFilterOption.AllProfiles;
    }

    private static bool MatchesProfileFilter(ItemTypeDetails type, ProfileFilterOption? filter)
    {
        if (filter is null || filter.Key is null)
        {
            return true;
        }

        if (ItemKindRules.IsContent(type.Kind) || IsCustomItemType(type))
        {
            return true;
        }

        return type.ProfileKeys?.Contains(filter.Key, StringComparer.Ordinal) == true;
    }

    private static bool IsCustomItemType(ItemTypeDetails type) =>
        !type.IsBuiltIn && (type.ProfileKeys is null || type.ProfileKeys.Count == 0);

    private void NotifyContentPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsNoteItem));
        OnPropertyChanged(nameof(IsListItem));
        OnPropertyChanged(nameof(IsAttachmentItem));
        OnPropertyChanged(nameof(IsContentItem));
        OnPropertyChanged(nameof(ShowInventoryFields));
        OnPropertyChanged(nameof(ShowProfileFilter));
    }

    private static DateTimeOffset? ToDateTimeOffset(DateOnly? date) =>
        date is DateOnly value ? new DateTimeOffset(value.ToDateTime(TimeOnly.MinValue)) : null;

    private static DateOnly? ToDateOnly(DateTimeOffset? value) =>
        value is DateTimeOffset date ? DateOnly.FromDateTime(date.DateTime) : null;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // The save failure is the useful error; a leftover temp file can be
            // cleaned up later.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: do not mask the original failure.
        }
    }
}
