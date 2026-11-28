namespace InventoryManager.Core.Domain;

/// <summary>
/// The text of a Note item. A Note item owns at most one row; the row cascades
/// with the item. Whitespace-only text is stored as <c>null</c>.
/// </summary>
public sealed class ItemNote
{
    /// <summary>Primary key and foreign key to the owning Note item.</summary>
    public Guid ItemId { get; set; }

    /// <summary>Multi-line free text, or null when the note is empty.</summary>
    public string? Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Item? Item { get; set; }
}
