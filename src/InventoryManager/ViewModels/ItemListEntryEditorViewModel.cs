using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>
/// One editable checklist row. The row's own commands delegate to the editor so
/// the collection stays the single owner of ordering and removal.
/// </summary>
public sealed partial class ItemListEntryEditorViewModel : ObservableObject
{
    private readonly ItemEditorViewModel _owner;

    public ItemListEntryEditorViewModel(
        ItemEditorViewModel owner,
        Guid? id,
        string text,
        bool isChecked)
    {
        _owner = owner;
        Id = id;

        Text = text;
        IsChecked = isChecked;
    }

    /// <summary>The stored entry id, or null for an entry that has not been saved yet.</summary>
    public Guid? Id { get; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public int TextMaxLength => ItemContentRules.MaxListItemTextLength;

    /// <summary>
    /// Accessible names include the row's position so every row's controls are
    /// distinguishable, rather than every row sharing "Checklist entry".
    /// </summary>
    public string EntryAutomationName => $"Checklist entry {Position}";

    public string DoneAutomationName => $"Mark checklist entry {Position} done";

    public string MoveUpAutomationName => $"Move entry {Position} up";

    public string MoveDownAutomationName => $"Move entry {Position} down";

    public string RemoveAutomationName => $"Remove entry {Position}";

    private int Position => _owner.IndexOfListItem(this) + 1;

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    internal void NotifyAutomationNamesChanged()
    {
        OnPropertyChanged(nameof(EntryAutomationName));
        OnPropertyChanged(nameof(DoneAutomationName));
        OnPropertyChanged(nameof(MoveUpAutomationName));
        OnPropertyChanged(nameof(MoveDownAutomationName));
        OnPropertyChanged(nameof(RemoveAutomationName));
    }

    [RelayCommand]
    private void MoveUp() => _owner.MoveListItemUp(this);

    [RelayCommand]
    private void MoveDown() => _owner.MoveListItemDown(this);

    [RelayCommand]
    private void Remove() => _owner.RemoveListItem(this);
}
