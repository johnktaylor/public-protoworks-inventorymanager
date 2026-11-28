namespace InventoryManager.Core.Models;

/// <summary>A container on the path from Root down to a node.</summary>
public sealed record ContainerPathNode(
    Guid Id,
    string Name,
    Guid TypeId,
    string TypeName,
    bool IsSystem);
