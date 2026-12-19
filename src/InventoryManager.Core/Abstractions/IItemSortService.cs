using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Reads and updates the per-database global item-sort settings and
/// per-container sort overrides.
/// </summary>
public interface IItemSortService
{
    Task<GlobalItemSortSettings> GetGlobalSortAsync(CancellationToken cancellationToken = default);

    Task SetGlobalSortAsync(
        ItemSortField field,
        SortDirection direction,
        CancellationToken cancellationToken = default);

    Task SetContainerSortAsync(
        Guid containerId,
        ContainerItemSortField field,
        ContainerSortDirection direction,
        CancellationToken cancellationToken = default);
}
