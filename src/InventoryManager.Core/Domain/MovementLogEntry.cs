using InventoryManager.Core.Models;

namespace InventoryManager.Core.Domain;

/// <summary>
/// One append-only record of a node changing its owning container. Entries are
/// hash-linked in <see cref="Sequence"/> order by <see cref="MovementLogChain"/>,
/// so an edited or removed row breaks the chain that
/// <see cref="IMovementLogService.VerifyAsync"/> walks.
/// </summary>
/// <remarks>
/// The names are recorded as they were at the time of the move: renaming a
/// container later does not rewrite history, and the ids are not foreign keys,
/// so deleting a container leaves its movements readable.
/// </remarks>
public sealed class MovementLogEntry
{
    /// <summary>One-based position in the chain; contiguous with no gaps.</summary>
    public long Sequence { get; set; }

    public Guid NodeId { get; set; }

    public NodeKind NodeKind { get; set; }

    public string NodeName { get; set; } = string.Empty;

    public Guid FromContainerId { get; set; }

    public string FromContainerName { get; set; } = string.Empty;

    public Guid ToContainerId { get; set; }

    public string ToContainerName { get; set; } = string.Empty;

    /// <summary>When the move was written, in UTC.</summary>
    public DateTimeOffset MovedAt { get; set; }

    /// <summary>The stored <see cref="Hash"/> of the preceding entry, or the genesis hash.</summary>
    public string PreviousHash { get; set; } = string.Empty;

    /// <summary>Lower-case SHA-256 of this entry's canonical form.</summary>
    public string Hash { get; set; } = string.Empty;
}
