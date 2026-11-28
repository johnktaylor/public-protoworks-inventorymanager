namespace InventoryManager.Core.Models;

/// <summary>
/// Attachment metadata without the file contents. <see cref="Id"/> is the
/// Attachment item's id. Lists and details never load the bytes; use
/// <c>IItemAttachmentService.OpenReadAsync</c> when the content is needed.
/// </summary>
public sealed record ItemAttachmentView(
    Guid Id,
    Guid ContainerId,
    string FileName,
    string? ContentType,
    long Length,
    string Sha256,
    DateTimeOffset CreatedAt);
