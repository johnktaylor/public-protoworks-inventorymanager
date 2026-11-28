namespace InventoryManager.Core.Domain;

/// <summary>
/// One checklist entry of a List item. Entries are ordered by
/// <see cref="DisplayOrder"/> and belong to exactly one List item. They are
/// content, not tree nodes, and cascade with their item.
/// </summary>
public sealed class ItemListEntry
{
    public Guid Id { get; set; }

    /// <summary>Foreign key to the owning List item.</summary>
    public Guid ItemId { get; set; }

    public string Text { get; set; } = string.Empty;

    public bool IsChecked { get; set; }

    /// <summary>Zero-based position inside the List item's checklist.</summary>
    public int DisplayOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Item? Item { get; set; }
}
