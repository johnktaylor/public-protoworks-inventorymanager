using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Manages user-defined item and container types and their field definitions.
/// Built-in types can gain fields but cannot be deleted.
/// </summary>
public interface IInventoryTypeService
{
    Task<IReadOnlyList<ItemTypeDetails>> GetItemTypesAsync(CancellationToken cancellationToken = default);

    /// <summary>Selectable container types; the reserved system types are excluded.</summary>
    Task<IReadOnlyList<ContainerTypeDetails>> GetContainerTypesAsync(CancellationToken cancellationToken = default);

    Task<Guid> SaveItemTypeAsync(SaveItemTypeRequest request, CancellationToken cancellationToken = default);

    Task<Guid> SaveContainerTypeAsync(SaveContainerTypeRequest request, CancellationToken cancellationToken = default);

    Task DeleteItemTypeAsync(Guid itemTypeId, CancellationToken cancellationToken = default);

    Task DeleteContainerTypeAsync(Guid containerTypeId, CancellationToken cancellationToken = default);
}
