using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// One child in the tree overview, without loading its own children. Item
/// summaries carry the core attributes used to tell siblings apart.
/// </summary>
public sealed record NodeSummary(
    Guid Id,
    NodeKind Kind,
    string Name,
    Guid TypeId,
    string TypeName,
    int ChildCount,
    bool IsSystem,
    double? Quantity = null,
    DateOnly? ExpiryDate = null,
    DateOnly? MaintenanceDate = null,
    Guid? ParentContainerId = null,
    string? TypeIconKey = null,
    ItemKind? ItemKind = null,
    double? MinimumQuantity = null,
    VirtualGroupingMode VirtualGroupingMode = VirtualGroupingMode.Inherit,
    ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
    int TotalItemCount = 0,
    double TotalItemQuantity = 0);
