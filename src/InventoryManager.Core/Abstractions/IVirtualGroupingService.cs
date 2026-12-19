using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Reads and updates the per-database global virtual-grouping flag and
/// per-container <see cref="VirtualGroupingMode"/> overrides.
/// </summary>
public interface IVirtualGroupingService
{
    Task<bool> GetGlobalEnabledAsync(CancellationToken cancellationToken = default);

    Task SetGlobalEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    Task SetContainerModeAsync(
        Guid containerId,
        VirtualGroupingMode mode,
        CancellationToken cancellationToken = default);
}
