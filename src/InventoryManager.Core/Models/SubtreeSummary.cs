namespace InventoryManager.Core.Models;

/// <summary>
/// Counts used to preview deleting a container. The totals include the
/// container itself; the direct counts describe what "keep contents" would move
/// to Unallocated.
/// </summary>
public sealed record SubtreeSummary(
    int ContainerCount,
    int ItemCount,
    int DirectChildContainerCount,
    int DirectChildItemCount);
