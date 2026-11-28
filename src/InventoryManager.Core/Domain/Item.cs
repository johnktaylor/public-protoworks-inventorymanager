namespace InventoryManager.Core.Domain;

/// <summary>
/// A leaf node stored in exactly one container. Items never gain children.
/// A Note, List, or Attachment item carries its content in the matching
/// dedicated table, linked by <see cref="Id"/>; ordinary Food and Equipment
/// items leave those navigations null.
/// </summary>
public sealed class Item
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid ItemTypeId { get; set; }

    public Guid ContainerId { get; set; }

    /// <summary>Core quantity attribute; the unit is a type-level concern, not a column.</summary>
    public double Quantity { get; set; } = 1;

    /// <summary>
    /// The desired level to keep on hand; 0 means no minimum. The resupply report
    /// lists an ordinary item when this is above zero and the quantity is below it.
    /// </summary>
    public double MinimumQuantity { get; set; }

    /// <summary>Relevant for food; null when the item does not expire.</summary>
    public DateOnly? ExpiryDate { get; set; }

    /// <summary>Relevant for equipment; null when no maintenance is scheduled.</summary>
    public DateOnly? MaintenanceDate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Container? Container { get; set; }

    public ItemType? ItemType { get; set; }

    public ICollection<ItemFieldValue> FieldValues { get; set; } = new List<ItemFieldValue>();

    /// <summary>Content of a Note item; null for every other kind.</summary>
    public ItemNote? Note { get; set; }

    /// <summary>Ordered content of a List item; empty for every other kind.</summary>
    public ICollection<ItemListEntry> ListEntries { get; set; } = new List<ItemListEntry>();

    /// <summary>Content of an Attachment item; null for every other kind.</summary>
    public ItemAttachment? Attachment { get; set; }
}
