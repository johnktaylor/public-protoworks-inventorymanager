using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>Read-only attachment row for the details pane.</summary>
public sealed class AttachmentDisplayViewModel
{
    public AttachmentDisplayViewModel(ItemAttachmentView attachment)
    {
        FileName = attachment.FileName;
        SizeText = ItemContentRules.FormatBytes(attachment.Length);
    }

    public string FileName { get; }

    public string SizeText { get; }
}
