namespace InventoryManager.Core.Domain;

/// <summary>
/// A value for one configurable container field. Exactly one of
/// <see cref="NumberValue"/> and <see cref="TextValue"/> is populated, matching
/// the field definition's <see cref="FieldType"/>.
/// </summary>
public sealed class ContainerFieldValue
{
    public Guid Id { get; set; }

    public Guid ContainerId { get; set; }

    public Guid FieldDefinitionId { get; set; }

    public double? NumberValue { get; set; }

    public string? TextValue { get; set; }

    public Container? Container { get; set; }

    public ContainerFieldDefinition? FieldDefinition { get; set; }
}
