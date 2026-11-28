namespace InventoryManager.Core.Models;

/// <summary>
/// An attachment's metadata plus a readable stream over a private in-memory copy
/// of its bytes. <see cref="ItemAttachmentView.Id"/> is the Attachment item's
/// id. The caller owns the instance and must dispose it; the database connection
/// never outlives the read.
/// </summary>
public sealed class ItemAttachmentContent : IDisposable
{
    public ItemAttachmentContent(ItemAttachmentView attachment, Stream content)
    {
        Attachment = attachment;
        Content = content;
    }

    public ItemAttachmentView Attachment { get; }

    public Stream Content { get; }

    public void Dispose() => Content.Dispose();
}
