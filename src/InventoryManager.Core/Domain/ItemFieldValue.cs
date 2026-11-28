namespace InventoryManager.Core.Domain;

/// <summary>
/// A value for one configurable item field. Exactly one of
/// <see cref="NumberValue"/> and <see cref="TextValue"/> is populated, matching
/// the field definition's <see cref="FieldType"/>.
/// </summary>
public sealed class ItemFieldValue
{
    public Guid Id { get; set; }

    public Guid ItemId { get; set; }

    public Guid FieldDefinitionId { get; set; }

    public double? NumberValue { get; set; }

    public string? TextValue { get; set; }

    public Item? Item { get; set; }

    public ItemFieldDefinition? FieldDefinition { get; set; }
}
