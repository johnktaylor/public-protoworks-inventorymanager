namespace InventoryManager.Core.Domain;

/// <summary>
/// A node that can hold other containers and items. Every container has exactly
/// one parent except <see cref="ReservedContainers.RootId"/>.
/// </summary>
/// <remarks>
/// A container no longer owns notes, checklist entries, or attachments. Those
/// are ordinary <see cref="Item"/> leaves in the container, using the built-in
/// Note, List, and Attachment types, with their content in the matching table.
/// </remarks>
public sealed class Container
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid ContainerTypeId { get; set; }

    /// <summary>Null only for Root. Every other container has exactly one parent.</summary>
    public Guid? ParentContainerId { get; set; }

    public VirtualGroupingMode VirtualGroupingMode { get; set; } = VirtualGroupingMode.Inherit;

    public ContainerItemSortField ItemSortField { get; set; } = ContainerItemSortField.Inherit;

    public ContainerSortDirection ItemSortDirection { get; set; } = ContainerSortDirection.Inherit;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Container? Parent { get; set; }

    public ContainerType? ContainerType { get; set; }

    public ICollection<ContainerFieldValue> FieldValues { get; set; } =
        new List<ContainerFieldValue>();
}
