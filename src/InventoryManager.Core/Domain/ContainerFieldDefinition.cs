namespace InventoryManager.Core.Domain;

/// <summary>
/// A configurable field on a container type. Renaming the definition keeps the
/// values, because values reference the definition by id.
/// </summary>
public sealed class ContainerFieldDefinition
{
    public Guid Id { get; set; }

    public Guid ContainerTypeId { get; set; }

    public string Name { get; set; } = string.Empty;

    public FieldType FieldType { get; set; }

    public bool IsRequired { get; set; }

    public int DisplayOrder { get; set; }

    public string? HelpText { get; set; }

    public ContainerType? ContainerType { get; set; }

    public ICollection<ContainerFieldValue> Values { get; set; } =
        new List<ContainerFieldValue>();
}
