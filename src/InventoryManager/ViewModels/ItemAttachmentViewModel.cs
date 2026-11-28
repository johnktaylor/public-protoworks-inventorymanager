using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// One stored attachment shown in the editor. Content is never loaded here; the
/// commands ask the editor to stream the bytes on demand.
/// </summary>
public sealed partial class ItemAttachmentViewModel : ObservableObject
{
    private readonly ItemEditorViewModel _owner;

    public ItemAttachmentViewModel(
        ItemEditorViewModel owner,
        ItemAttachmentView attachment)
    {
        _owner = owner;
        Id = attachment.Id;
        FileName = attachment.FileName;
        ContentType = attachment.ContentType;
        SizeText = ItemContentRules.FormatBytes(attachment.Length);
    }

    public Guid Id { get; }

    public string FileName { get; }

    public string? ContentType { get; }

    public string SizeText { get; }

    /// <summary>
    /// The row's Save as button follows the editor's busy state, so a click
    /// cannot race a save or another attachment write. Removing an Attachment
    /// item is the tree's ordinary delete command, not an editor action.
    /// </summary>
    public bool CanUseAttachmentActions => _owner.CanUseAttachmentActions;

    internal void NotifyActionStateChanged() =>
        OnPropertyChanged(nameof(CanUseAttachmentActions));

    [RelayCommand]
    private Task SaveAsAsync() => _owner.SaveAttachmentAsAsync(this);
}
