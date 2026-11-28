using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>
/// A partial update of one container. Every member is optional: an omitted value
/// keeps the container's current value, so a rename cannot wipe its fields or move
/// it out of its parent. Notes, checklists, and attachments are ordinary child
/// items and are edited through the item tools.
/// </summary>
public sealed class UpdateContainerToolRequest
{
    /// <summary>The container to update.</summary>
    public Guid Id { get; init; }

    /// <summary>New name. Omit to keep the current name.</summary>
    public string? Name { get; init; }

    /// <summary>New container type. Omit to keep the current type.</summary>
    public Guid? ContainerTypeId { get; init; }

    /// <summary>New parent container. Omit to keep the current parent.</summary>
    public Guid? ParentContainerId { get; init; }

    /// <summary>
    /// Field values to add or replace. Only the listed definitions change; every
    /// other value on the container is kept.
    /// </summary>
    public IReadOnlyList<FieldValueInput>? FieldValues { get; init; }

    /// <summary>Field definitions whose values should be deleted. All others are kept.</summary>
    public IReadOnlyList<Guid>? RemoveFieldDefinitionIds { get; init; }

    /// <summary>
    /// Set when the new type would discard existing field values. Without it a
    /// retype with incompatible values is rejected.
    /// </summary>
    public bool ConfirmTypeChange { get; init; }

    /// <summary>
    /// The <c>updatedAt</c> of the node as the caller last read it. The update is
    /// rejected when it no longer matches, so a stale read cannot revert another
    /// writer's edit. Omit to guard against the read this tool performs itself.
    /// </summary>
    public DateTimeOffset? ExpectedUpdatedAt { get; init; }
}
