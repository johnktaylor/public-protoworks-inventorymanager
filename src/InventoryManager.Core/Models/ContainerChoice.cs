using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// A flat container entry for parent pickers. Root is included so callers can
/// build full paths; it is never offered as a parent.
/// </summary>
public sealed record ContainerChoice(
    Guid Id,
    string Name,
    Guid? ParentContainerId,
    string TypeName,
    bool IsSystem,
    VirtualGroupingMode VirtualGroupingMode = VirtualGroupingMode.Inherit,
    ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit);
