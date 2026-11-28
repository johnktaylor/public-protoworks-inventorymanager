using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>One container change waiting to be appended to the movement log.</summary>
internal sealed record PendingMovement(
    Guid NodeId,
    NodeKind NodeKind,
    string NodeName,
    Guid FromContainerId,
    string FromContainerName,
    Guid ToContainerId,
    string ToContainerName);

/// <summary>
/// Appends movement-log entries inside the caller's inventory write transaction.
/// Every path that changes a node's owning container calls this before its own
/// <c>SaveChanges</c>, so an entry commits or rolls back with the move it records.
/// </summary>
internal static class MovementLogWriter
{
    /// <summary>
    /// Builds the entry for one node's move, reading both containers' current
    /// names. Call it before the change is saved.
    /// </summary>
    public static async Task<PendingMovement> CreateMovementAsync(
        InventoryDbContext context,
        Guid nodeId,
        NodeKind nodeKind,
        string nodeName,
        Guid fromContainerId,
        Guid toContainerId,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, string> names = await ReadContainerNamesAsync(
            context,
            [fromContainerId, toContainerId],
            cancellationToken);

        return new PendingMovement(
            nodeId,
            nodeKind,
            nodeName,
            fromContainerId,
            names[fromContainerId],
            toContainerId,
            names[toContainerId]);
    }

    public static async Task<Dictionary<Guid, string>> ReadContainerNamesAsync(
        InventoryDbContext context,
        IReadOnlyCollection<Guid> containerIds,
        CancellationToken cancellationToken) =>
        await context.Containers
            .AsNoTracking()
            .Where(container => containerIds.Contains(container.Id))
            .Select(container => new { container.Id, container.Name })
            .ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);

    /// <summary>
    /// Appends one entry per recorded move and extends the hash chain. The last
    /// stored hash is read here, inside the caller's write transaction, so the
    /// chain only grows under the same SQLite writer slot that commits the move it
    /// records.
    /// </summary>
    public static async Task AppendAsync(
        InventoryDbContext context,
        IReadOnlyList<PendingMovement> movements,
        DateTimeOffset movedAt,
        CancellationToken cancellationToken)
    {
        if (movements.Count == 0)
        {
            return;
        }

        var lastEntry = await context.MovementLogEntries
            .AsNoTracking()
            .OrderByDescending(entry => entry.Sequence)
            .Select(entry => new { entry.Sequence, entry.Hash })
            .FirstOrDefaultAsync(cancellationToken);

        long sequence = lastEntry?.Sequence ?? 0;
        string previousHash = lastEntry?.Hash ?? MovementLogChain.GenesisHash;

        foreach (PendingMovement movement in movements)
        {
            sequence++;

            MovementLogEntry entry = new()
            {
                Sequence = sequence,
                NodeId = movement.NodeId,
                NodeKind = movement.NodeKind,
                NodeName = StoredName(movement.NodeName),
                FromContainerId = movement.FromContainerId,
                FromContainerName = StoredName(movement.FromContainerName),
                ToContainerId = movement.ToContainerId,
                ToContainerName = StoredName(movement.ToContainerName),
                MovedAt = movedAt,
                PreviousHash = previousHash,
            };

            entry.Hash = MovementLogChain.ComputeHash(entry);
            previousHash = entry.Hash;

            context.MovementLogEntries.Add(entry);
        }
    }

    /// <summary>
    /// What the log stores for a name: control and format characters replaced by
    /// U+FFFD, then truncated to the node-name limit. A name that came from a
    /// crafted or imported database therefore cannot carry terminal escapes into
    /// the log, and every stored name fits the reader's bound. The entry is hashed
    /// after this step, so the hash covers exactly the stored text.
    /// </summary>
    private static string StoredName(string name) =>
        NameRules.TruncateNodeName(NameRules.ToDisplaySafeText(name));
}
