namespace InventoryManager.Core.Models;

/// <summary>
/// The outcome of consuming part of an item's quantity. Consuming the last of an
/// item removes it, so <paramref name="RemainingQuantity"/> is zero exactly when
/// <paramref name="ItemDeleted"/> is true.
/// </summary>
public sealed record ConsumeItemResult(
    bool ItemDeleted,
    double RemainingQuantity);
