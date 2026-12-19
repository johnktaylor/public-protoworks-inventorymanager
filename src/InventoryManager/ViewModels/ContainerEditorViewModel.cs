using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// Adds or edits a container. Container writes are name, type, parent, and field
/// values only; notes, checklists, and attachments are ordinary child items and
/// are edited through the item editor or the attachment service. Parent choices
/// already exclude the container and its descendants; the main container's
/// parent is locked to Root.
/// </summary>
public sealed partial class ContainerEditorViewModel : FieldEditorViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly IConfirmationService _confirmations;
    private readonly IDatabaseChangeMonitor _changes;
    private readonly IReadOnlyList<ContainerTypeDetails> _allContainerTypes;
    private readonly NodeDetails? _existing;
    private readonly ITreeQueryService? _tree;
    private DateTimeOffset? _lastKnownUpdatedAt;
    private bool _suppressTypeChange;

    public ContainerEditorViewModel(
        IInventoryService inventory,
        IConfirmationService confirmations,
        IDatabaseChangeMonitor changes,
        IReadOnlyList<ContainerTypeDetails> containerTypes,
        IReadOnlyList<ParentOption> parentOptions,
        NodeDetails? existing,
        Guid defaultParentId,
        bool lockParent,
        IReadOnlyList<InventoryProfileSummary>? profiles = null,
        string? defaultProfileKey = null,
        bool globalVirtualGroupingEnabled = false,
        ItemSortField globalItemSortField = ItemSortField.Name,
        SortDirection globalItemSortDirection = SortDirection.Ascending,
        ITreeQueryService? tree = null)
    {
        if (lockParent && existing is null)
        {
            throw new ArgumentException(
                "A locked parent requires an existing container.",
                nameof(existing));
        }

        _inventory = inventory;
        _confirmations = confirmations;
        _changes = changes;
        _allContainerTypes = containerTypes;
        _existing = existing;
        _tree = tree;
        _lastKnownUpdatedAt = existing?.UpdatedAt;
        ParentOptions = parentOptions;
        IsParentLocked = lockParent;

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

        ContainerTypeDetails? initialType = existing is null
            ? null
            : _allContainerTypes.FirstOrDefault(type => type.Id == existing.TypeId);

        ProfileFilterOption initialFilter = ResolveInitialProfileFilter(
            ProfileFilterOptions,
            initialType,
            defaultProfileKey);

        _suppressTypeChange = true;
        SelectedProfileFilter = initialFilter;
        FillContainerTypes(initialFilter);
        SelectedContainerType = initialType is not null && ContainerTypes.Contains(initialType)
            ? initialType
            : ContainerTypes.FirstOrDefault();
        _suppressTypeChange = false;

        Guid parentId = existing?.ParentContainerId ?? defaultParentId;
        SelectedParent = ParentOptions.FirstOrDefault(option => option.Id == parentId)
            ?? (existing is null && ParentOptions.Count > 0 ? ParentOptions[0] : null);

        VirtualGroupingChoices = VirtualGroupingChoice.BuildChoices(globalVirtualGroupingEnabled);
        VirtualGroupingMode initialGroupingMode = existing?.VirtualGroupingMode ?? VirtualGroupingMode.Inherit;
        SelectedVirtualGroupingChoice =
            VirtualGroupingChoices.FirstOrDefault(choice => choice.Mode == initialGroupingMode)
            ?? VirtualGroupingChoices[0];

        ItemSortFieldChoices = ContainerItemSortFieldChoice.BuildChoices(globalItemSortField);
        ContainerItemSortField initialSortField = existing?.ItemSortField ?? ContainerItemSortField.Inherit;
        SelectedItemSortFieldChoice =
            ItemSortFieldChoices.FirstOrDefault(choice => choice.Field == initialSortField)
            ?? ItemSortFieldChoices[0];

        ItemSortDirectionChoices = ContainerSortDirectionChoice.BuildChoices(globalItemSortDirection);
        ContainerSortDirection initialSortDirection = existing?.ItemSortDirection ?? ContainerSortDirection.Inherit;
        SelectedItemSortDirectionChoice =
            ItemSortDirectionChoices.FirstOrDefault(choice => choice.Direction == initialSortDirection)
            ?? ItemSortDirectionChoices[0];

        RebuildFieldRows(SelectedContainerType?.Fields);
    }

    public string Title => _existing is null ? "Add container" : "Edit container";

    public bool IsEdit => _existing is not null;

    /// <summary>The stored id, read-only. Null while adding, when no id exists yet.</summary>
    public string? NodeIdText => _existing?.Id.ToString("D");

    public bool HasNodeId => _existing is not null;

    public IReadOnlyList<ParentOption> ParentOptions { get; }

    public IReadOnlyList<ProfileFilterOption> ProfileFilterOptions { get; }

    public IReadOnlyList<VirtualGroupingChoice> VirtualGroupingChoices { get; }

    public IReadOnlyList<ContainerItemSortFieldChoice> ItemSortFieldChoices { get; }

    public IReadOnlyList<ContainerSortDirectionChoice> ItemSortDirectionChoices { get; }

    public bool ShowProfileFilter => ProfileFilterOptions.Count > 1;

    public ObservableCollection<ContainerTypeDetails> ContainerTypes { get; } = [];

    public bool IsParentLocked { get; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public string ParentLockedText => "Root (fixed)";

    public bool CanChooseParent => !IsParentLocked;

    public bool HasContainerTypes => ContainerTypes.Count > 0;

    public bool HasNoContainerTypes => !HasContainerTypes;

    public event Action<bool>? CloseRequested;

    public EditorSaveResult? Result { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ProfileFilterOption? SelectedProfileFilter { get; set; }

    [ObservableProperty]
    public partial ContainerTypeDetails? SelectedContainerType { get; set; }

    [ObservableProperty]
    public partial ParentOption? SelectedParent { get; set; }

    [ObservableProperty]
    public partial VirtualGroupingChoice? SelectedVirtualGroupingChoice { get; set; }

    [ObservableProperty]
    public partial ContainerItemSortFieldChoice? SelectedItemSortFieldChoice { get; set; }

    [ObservableProperty]
    public partial ContainerSortDirectionChoice? SelectedItemSortDirectionChoice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    public partial string? ValidationMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseDialogActions))]
    public partial bool IsSaving { get; set; }

    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);

    public bool CanUseDialogActions => !IsSaving;

    partial void OnSelectedProfileFilterChanged(ProfileFilterOption? value)
    {
        if (_suppressTypeChange)
        {
            return;
        }

        Guid? currentTypeId = SelectedContainerType?.Id;

        _suppressTypeChange = true;
        FillContainerTypes(value);
        SelectedContainerType = (currentTypeId is Guid id
            ? ContainerTypes.FirstOrDefault(type => type.Id == id)
            : null) ?? ContainerTypes.FirstOrDefault();
        _suppressTypeChange = false;

        RebuildFieldRows(SelectedContainerType?.Fields);
    }

    partial void OnSelectedContainerTypeChanged(ContainerTypeDetails? value)
    {
        if (_suppressTypeChange)
        {
            return;
        }

        RebuildFieldRows(value?.Fields);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!CanUseDialogActions)
        {
            return;
        }

        ValidationMessage = null;

        if (!Validate())
        {
            return;
        }

        if (SelectedContainerType is not ContainerTypeDetails type)
        {
            ValidationMessage = "Choose a container type.";
            return;
        }

        Guid parentId;

        if (IsParentLocked)
        {
            if (_existing?.ParentContainerId is not Guid lockedParentId)
            {
                ValidationMessage = "The container has no parent.";
                return;
            }

            parentId = lockedParentId;
        }
        else
        {
            if (SelectedParent is not ParentOption parent)
            {
                ValidationMessage = "Choose a parent container.";
                return;
            }

            parentId = parent.Id;
        }

        bool hasDiscard = HasDiscardWarning;
        if (!await ConfirmDiscardAsync(_confirmations))
        {
            return;
        }

        bool typeChanged = _existing is not null && _existing.TypeId != type.Id;
        bool confirmTypeChange = typeChanged && hasDiscard;

        IReadOnlyList<FieldValueInput> fieldValues = BuildFieldInputs();
        string name = Name.Trim();

        IsSaving = true;
        _changes.BeginLocalWrite();
        bool saved = false;

        try
        {
            Guid savedId;

            VirtualGroupingMode groupingMode = SelectedVirtualGroupingChoice?.Mode ?? VirtualGroupingMode.Inherit;
            ContainerItemSortField itemSortField = SelectedItemSortFieldChoice?.Field ?? ContainerItemSortField.Inherit;
            ContainerSortDirection itemSortDirection = SelectedItemSortDirectionChoice?.Direction ?? ContainerSortDirection.Inherit;

            if (_existing is null)
            {
                savedId = await _inventory.CreateContainerAsync(new CreateContainerRequest(
                    name,
                    type.Id,
                    parentId,
                    fieldValues,
                    groupingMode,
                    itemSortField,
                    itemSortDirection));
            }
            else
            {
                await _inventory.UpdateContainerAsync(new UpdateContainerRequest(
                    _existing.Id,
                    name,
                    type.Id,
                    parentId,
                    fieldValues,
                    confirmTypeChange,
                    ExpectedUpdatedAt: _lastKnownUpdatedAt,
                    VirtualGroupingMode: groupingMode,
                    ItemSortField: itemSortField,
                    ItemSortDirection: itemSortDirection));

                savedId = _existing.Id;
            }

            Result = new EditorSaveResult(savedId, parentId, _existing is null);
            saved = true;
        }
        catch (InventoryRuleException exception)
        {
            ValidationMessage = await ResolveSaveFailureAsync(
                exception,
                _tree,
                _existing?.Id,
                NodeKind.Container,
                updatedAt => _lastKnownUpdatedAt = updatedAt);
        }
        catch (Exception)
        {
            ValidationMessage = "The container could not be saved. Try again.";
        }
        finally
        {
            _changes.EndLocalWrite();
            IsSaving = false;
        }

        // Close only after IsSaving is false: the window's Closing handler
        // cancels a close while a save is still in flight.
        if (saved)
        {
            CloseRequested?.Invoke(true);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (CanUseDialogActions)
        {
            CloseRequested?.Invoke(false);
        }
    }

    private void FillContainerTypes(ProfileFilterOption? filter)
    {
        ContainerTypes.Clear();

        foreach (ContainerTypeDetails type in _allContainerTypes.Where(type => MatchesProfileFilter(type, filter)))
        {
            ContainerTypes.Add(type);
        }

        OnPropertyChanged(nameof(HasContainerTypes));
        OnPropertyChanged(nameof(HasNoContainerTypes));
    }

    private static ProfileFilterOption ResolveInitialProfileFilter(
        IReadOnlyList<ProfileFilterOption> options,
        ContainerTypeDetails? initialType,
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

        if (initialType is null || IsCustomContainerType(initialType))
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

    private static bool MatchesProfileFilter(ContainerTypeDetails type, ProfileFilterOption? filter)
    {
        if (filter is null || filter.Key is null)
        {
            return true;
        }

        if (IsCustomContainerType(type))
        {
            return true;
        }

        return type.ProfileKeys?.Contains(filter.Key, StringComparer.Ordinal) == true;
    }

    private static bool IsCustomContainerType(ContainerTypeDetails type) =>
        !type.IsBuiltIn && (type.ProfileKeys is null || type.ProfileKeys.Count == 0);

    private bool Validate()
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Name is required.");
        }

        if (SelectedContainerType is null)
        {
            errors.Add("Choose a container type.");
        }

        if (!IsParentLocked && SelectedParent is null)
        {
            errors.Add("Choose a parent container.");
        }

        if (IsParentLocked && _existing?.ParentContainerId is null)
        {
            errors.Add("The container has no parent.");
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
}
