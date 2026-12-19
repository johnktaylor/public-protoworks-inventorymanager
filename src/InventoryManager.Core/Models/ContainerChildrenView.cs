using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// Direct children of one container together with the container's effective
/// virtual-grouping state and partitioned item groups.
/// </summary>
public sealed record ContainerChildrenView(
    Guid ContainerId,
    bool GlobalVirtualGroupingEnabled,
    VirtualGroupingMode ContainerVirtualGroupingMode,
    bool EffectiveVirtualGroupingEnabled,
    IReadOnlyList<NodeSummary> Containers,
    IReadOnlyList<NodeSummary> Items,
    IReadOnlyList<NodeSummary> UngroupedItems,
    IReadOnlyList<VirtualItemGroup> VirtualGroups,
    ItemSortField GlobalItemSortField = ItemSortField.Name,
    SortDirection GlobalItemSortDirection = SortDirection.Ascending,
    ContainerItemSortField ContainerItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ContainerItemSortDirection = ContainerSortDirection.Inherit,
    ItemSortField EffectiveItemSortField = ItemSortField.Name,
    SortDirection EffectiveItemSortDirection = SortDirection.Ascending,
    int TotalItemCount = 0,
    double TotalItemQuantity = 0);
