namespace InventoryManager.Core.Models;

/// <summary>
/// Adds a container. Container writes are name, type, parent, and field values
/// only; notes, checklists, and attachments are ordinary child items.
/// </summary>
public sealed record CreateContainerRequest(
    string Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueInput> FieldValues);
