using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>
/// A partial update of one item. Every member is optional: an omitted value keeps
/// the item's current value, so a rename cannot wipe quantity, dates, or fields.
/// </summary>
public sealed class UpdateItemToolRequest
{
    /// <summary>The item to update.</summary>
    public Guid Id { get; init; }

    /// <summary>New name. Omit to keep the current name.</summary>
    public string? Name { get; init; }

    /// <summary>New item type. Omit to keep the current type.</summary>
    public Guid? ItemTypeId { get; init; }

    /// <summary>New parent container. Omit to keep the current container.</summary>
    public Guid? ContainerId { get; init; }

    /// <summary>New quantity. Omit to keep the current quantity.</summary>
    public double? Quantity { get; init; }

    /// <summary>New expiry date (yyyy-MM-dd). Omit to keep the current date.</summary>
    public DateOnly? ExpiryDate { get; init; }

    /// <summary>New maintenance date (yyyy-MM-dd). Omit to keep the current date.</summary>
    public DateOnly? MaintenanceDate { get; init; }

    /// <summary>
    /// Set to true to remove the expiry date. Omitted dates keep the current
    /// value, so clearing one needs this flag rather than a missing member.
    /// </summary>
    public bool ClearExpiryDate { get; init; }

    /// <summary>Set to true to remove the maintenance date.</summary>
    public bool ClearMaintenanceDate { get; init; }

    /// <summary>
    /// Field values to add or replace. Only the listed definitions change; every
    /// other value on the item is kept.
    /// </summary>
    public IReadOnlyList<FieldValueInput>? FieldValues { get; init; }

    /// <summary>Field definitions whose values should be deleted. All others are kept.</summary>
    public IReadOnlyList<Guid>? RemoveFieldDefinitionIds { get; init; }

    /// <summary>
    /// Replacement text for a Note item. Omit to keep the stored text; an empty
    /// value clears it. Supplying text for any other kind is rejected.
    /// </summary>
    public string? NoteText { get; init; }

    /// <summary>
    /// Replacement checklist entries for a List item, in display order. Omit to
    /// keep the stored entries; an empty list clears them. A supplied entry id
    /// is kept only when it already belongs to this List item. Supplying entries
    /// for any other kind is rejected.
    /// </summary>
    public IReadOnlyList<ItemListEntryInput>? ListEntries { get; init; }

    /// <summary>
    /// Set when the new type would discard existing field values. Without it a
    /// retype with incompatible values is rejected.
    /// </summary>
    public bool ConfirmTypeChange { get; init; }

    /// <summary>
    /// The <c>updatedAt</c> of the node as the caller last read it. The update is
    /// rejected when it no longer matches, so a stale read cannot revert another
    /// writer's edit. Omit to guard against the read this tool performs itself.
    /// </summary>
    public DateTimeOffset? ExpectedUpdatedAt { get; init; }
}
