using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// One field definition row in the type editor. Persisted fields with values
/// have their value type locked; removal and reordering are delegated to the
/// owning type editor.
/// </summary>
public sealed partial class FieldDefinitionEditorViewModel : ObservableObject
{
    private readonly Func<FieldDefinitionEditorViewModel, Task> _removeRequested;
    private readonly Action<FieldDefinitionEditorViewModel> _moveUpRequested;
    private readonly Action<FieldDefinitionEditorViewModel> _moveDownRequested;

    public FieldDefinitionEditorViewModel(
        FieldDefinitionDetails? existing,
        Func<FieldDefinitionEditorViewModel, Task> removeRequested,
        Action<FieldDefinitionEditorViewModel> moveUpRequested,
        Action<FieldDefinitionEditorViewModel> moveDownRequested)
    {
        _removeRequested = removeRequested;
        _moveUpRequested = moveUpRequested;
        _moveDownRequested = moveDownRequested;

        Id = existing?.Id;
        HasValues = existing?.HasValues ?? false;
        Name = existing?.Name ?? string.Empty;
        SelectedFieldType = FieldTypeChoice.For(existing?.FieldType ?? FieldType.String);
        IsRequired = existing?.IsRequired ?? false;
        HelpText = existing?.HelpText;
    }

    public Guid? Id { get; }

    public bool HasValues { get; }

    public bool IsNew => Id is null;

    public bool CanChangeFieldType => !HasValues;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public IReadOnlyList<FieldTypeChoice> FieldTypes => FieldTypeChoice.All;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial FieldTypeChoice? SelectedFieldType { get; set; }

    [ObservableProperty]
    public partial bool IsRequired { get; set; }

    [ObservableProperty]
    public partial string? HelpText { get; set; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    [RelayCommand]
    private Task RemoveAsync() => _removeRequested(this);

    [RelayCommand]
    private void MoveUp() => _moveUpRequested(this);

    [RelayCommand]
    private void MoveDown() => _moveDownRequested(this);

    public FieldDefinitionRequest ToRequest(int displayOrder) => new(
        Id,
        Name.Trim(),
        SelectedFieldType?.Value ?? FieldType.String,
        IsRequired,
        displayOrder,
        string.IsNullOrWhiteSpace(HelpText) ? null : HelpText.Trim());
}
