namespace InventoryManager.Core.Models;

/// <summary>
/// Edits an item. <paramref name="ExpectedUpdatedAt"/> is an optional
/// optimistic-concurrency guard: when supplied, the write is rejected if the
/// stored <c>UpdatedAt</c> differs, so a read-modify-write over stale data
/// cannot silently revert another writer's edit.
/// </summary>
/// <remarks>
/// Note text and List entries follow "null keeps, supplied value replaces,
/// empty clears". They are only valid on the matching content kind. Attachment
/// bytes are never supplied here; use <c>IItemAttachmentService</c>.
/// </remarks>
public sealed record UpdateItemRequest(
    Guid Id,
    string Name,
    Guid ItemTypeId,
    Guid ContainerId,
    double Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    IReadOnlyList<FieldValueInput> FieldValues,
    bool ConfirmTypeChange = false,
    DateTimeOffset? ExpectedUpdatedAt = null,
    string? NoteText = null,
    IReadOnlyList<ItemListEntryInput>? ListEntries = null,
    double? MinimumQuantity = null);
