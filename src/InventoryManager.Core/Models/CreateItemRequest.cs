namespace InventoryManager.Core.Models;

/// <summary>
/// Adds an item. For a Note item, <paramref name="NoteText"/> supplies its text;
/// for a List item, <paramref name="ListEntries"/> supplies its ordered entries.
/// Attachment items must be created through the attachment service because their
/// bytes are written atomically with the item.
/// </summary>
public sealed record CreateItemRequest(
    string Name,
    Guid ItemTypeId,
    Guid? ContainerId,
    double Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    IReadOnlyList<FieldValueInput> FieldValues,
    string? NoteText = null,
    IReadOnlyList<ItemListEntryInput>? ListEntries = null,
    double MinimumQuantity = 0);
