namespace InventoryManager.Core.Models;

/// <summary>How to handle a deleted container's direct children.</summary>
public enum ContainerDeleteMode
{
    /// <summary>Delete the whole subtree.</summary>
    DeleteContents,

    /// <summary>Move direct children (items and containers) to Unallocated.</summary>
    ReparentChildren,
}
