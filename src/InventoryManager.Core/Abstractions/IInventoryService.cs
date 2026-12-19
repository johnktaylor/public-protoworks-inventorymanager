using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Writes to the inventory tree. Every operation validates invariants and runs
/// in a single transaction; callers never mutate entities directly.
/// </summary>
public interface IInventoryService
{
    Task<Guid> CreateContainerAsync(CreateContainerRequest request, CancellationToken cancellationToken = default);

    Task<Guid> CreateItemAsync(CreateItemRequest request, CancellationToken cancellationToken = default);

    Task UpdateContainerAsync(UpdateContainerRequest request, CancellationToken cancellationToken = default);

    Task UpdateItemAsync(UpdateItemRequest request, CancellationToken cancellationToken = default);

    Task MoveContainerAsync(Guid containerId, Guid newParentContainerId, CancellationToken cancellationToken = default);

    Task MoveItemAsync(Guid itemId, Guid newContainerId, CancellationToken cancellationToken = default);

    Task<MoveVirtualGroupResult> MoveVirtualGroupAsync(
        Guid sourceContainerId,
        string groupKey,
        Guid newContainerId,
        CancellationToken cancellationToken = default);

    Task<DeleteContainerResult> DeleteContainerAsync(
        Guid containerId,
        ContainerDeleteMode mode,
        CancellationToken cancellationToken = default);

    Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Consumes part of an item's quantity and appends one consumption-log entry
    /// in the same transaction. Consuming the last of the item removes it. A
    /// missing item, a Note, List, or Attachment item, a quantity that is not
    /// positive, and a quantity larger than the item holds are all rejected.
    /// </summary>
    Task<ConsumeItemResult> ConsumeItemAsync(
        Guid itemId,
        double quantityConsumed,
        CancellationToken cancellationToken = default);

    /// <summary>Deep-copies a container, its descendants, items, and field values.</summary>
    Task<Guid> DuplicateContainerAsync(
        Guid containerId,
        string? newName = null,
        CancellationToken cancellationToken = default);

    Task<Guid> DuplicateItemAsync(Guid itemId, string? newName = null, CancellationToken cancellationToken = default);
}
