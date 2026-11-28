namespace InventoryManager.Core.Models;

/// <summary>
/// One page of movement-log entries, newest first, plus whether older entries
/// remain after it.
/// </summary>
/// <param name="Entries">The entries on this page.</param>
/// <param name="HasMore">True when older entries matching the query remain.</param>
/// <param name="ScopeTooLarge">
/// True when the requested subtree is larger than
/// <see cref="MovementLogLimits.MaxSubtreeContainers"/>. The page is then empty on
/// purpose: applying a partial subtree filter would hide moves into or out of the
/// containers that were cut, so the caller explains the limit instead.
/// </param>
public sealed record MovementLogPage(
    IReadOnlyList<MovementLogEntryView> Entries,
    bool HasMore,
    bool ScopeTooLarge = false);
