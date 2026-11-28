using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Stores file attachments as Attachment items. Each call opens its own context
/// and every write runs in one transaction. Reads return metadata only; content
/// is streamed from a private buffered copy so no database connection outlives
/// the call.
/// </summary>
/// <remarks>
/// Adding, replacing, or deleting an attachment bumps the owning container's
/// <c>UpdatedAt</c> in the same transaction, so the external-change watcher and
/// the optimistic-concurrency guard see the change.
/// </remarks>
public interface IItemAttachmentService
{
    Task<IReadOnlyList<ItemAttachmentView>> ListAsync(
        Guid containerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies at most <c>ItemContentRules.MaxAttachmentBytes</c> from
    /// <paramref name="content"/> into the database and creates the Attachment
    /// item that owns it. The file name is normalised to a display label and
    /// never used as a path; <paramref name="itemName"/> names the item and
    /// defaults to that label.
    /// </summary>
    Task<ItemAttachmentView> AddAsync(
        Guid containerId,
        string fileName,
        string? contentType,
        Stream content,
        string? itemName = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces one Attachment item's file name, metadata, bytes, and optionally
    /// its configurable field values in a single transaction. When
    /// <paramref name="newContainerId"/> is supplied the item is reparented in
    /// the same transaction, so a failed move cannot leave the replacement
    /// committed. The current file's bytes are excluded from the container and
    /// database budgets, so a same-size replacement is always allowed.
    /// </summary>
    Task<ItemAttachmentView> ReplaceAsync(
        Guid itemId,
        string itemName,
        string fileName,
        string? contentType,
        Stream content,
        DateTimeOffset? expectedUpdatedAt = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        Guid? newContainerId = null,
        CancellationToken cancellationToken = default);

    Task<ItemAttachmentView?> GetAsync(
        Guid attachmentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the metadata and a readable stream over an in-memory copy of the
    /// content. The caller disposes the result.
    /// </summary>
    Task<ItemAttachmentContent> OpenReadAsync(
        Guid attachmentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes one attachment and its configurable field values. Confirmation
    /// belongs to the caller.
    /// </summary>
    Task DeleteAsync(
        Guid attachmentId,
        DateTimeOffset? expectedUpdatedAt = null,
        CancellationToken cancellationToken = default);
}
