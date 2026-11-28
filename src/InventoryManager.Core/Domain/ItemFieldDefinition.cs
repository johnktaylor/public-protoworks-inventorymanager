namespace InventoryManager.Core.Domain;

/// <summary>
/// A configurable field on an item type. Renaming the definition keeps the
/// values, because values reference the definition by id.
/// </summary>
public sealed class ItemFieldDefinition
{
    public Guid Id { get; set; }

    public Guid ItemTypeId { get; set; }

    public string Name { get; set; } = string.Empty;

    public FieldType FieldType { get; set; }

    public bool IsRequired { get; set; }

    public int DisplayOrder { get; set; }

    public string? HelpText { get; set; }

    public ItemType? ItemType { get; set; }

    public ICollection<ItemFieldValue> Values { get; set; } = new List<ItemFieldValue>();
}
