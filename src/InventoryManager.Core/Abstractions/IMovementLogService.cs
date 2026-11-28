using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Reads the movement log. The log is written only by
/// <see cref="IInventoryService"/> inside the transaction that moves a node, so
/// this interface is deliberately read-only.
/// </summary>
public interface IMovementLogService
{
    /// <summary>One page of entries, newest first, optionally for a single node.</summary>
    Task<MovementLogPage> GetEntriesAsync(
        MovementLogQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Walks the whole hash chain in sequence order, streaming one entry at a
    /// time, and reports the first entry that is missing, out of order, linked to
    /// the wrong predecessor, or whose stored hash no longer matches its content.
    /// </summary>
    Task<MovementLogVerification> VerifyAsync(CancellationToken cancellationToken = default);
}
