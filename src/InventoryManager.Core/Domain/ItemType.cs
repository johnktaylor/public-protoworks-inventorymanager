namespace InventoryManager.Core.Domain;

/// <summary>
/// An item type. An item type belongs to exactly one <see cref="ItemKind"/> and
/// is never valid on a container. Types are data, not C# classes.
/// </summary>
public sealed class ItemType
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The user-selected icon key; null uses the name-based fallback.</summary>
    public string? IconKey { get; set; }

    public ItemKind Kind { get; set; }

    /// <summary>Seeded types cannot be deleted.</summary>
    public bool IsBuiltIn { get; set; }

    public int DisplayOrder { get; set; }

    public ICollection<ItemFieldDefinition> FieldDefinitions { get; set; } =
        new List<ItemFieldDefinition>();
}
