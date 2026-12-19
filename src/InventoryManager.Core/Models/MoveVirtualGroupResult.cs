namespace InventoryManager.Core.Models;

/// <summary>
/// Result of relocating every item in a virtual group from one container to another.
/// </summary>
public sealed record MoveVirtualGroupResult(
    int MovedItemCount,
    Guid? FirstMovedItemId,
    string? DestinationGroupKey);
