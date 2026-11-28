using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Read-only access to the movement log. Every call opens one short-lived
/// context, projects only the columns it needs, and writes nothing; appending is
/// owned by the movement-log writer because an entry must be written inside the
/// transaction that moves the node.
/// </summary>
/// <remarks>
/// The log is read from the application's own file, but the reader still bounds
/// what it materialises: each name column is read with <c>substr</c> at
/// <see cref="MovementLogLimits.MaxStoredNameLength"/> and each hash at
/// <see cref="MovementLogChain.HashLength"/>, so a crafted oversized row cannot
/// amplify memory beyond a page or a single streamed row. Verification then
/// reports such a row as invalid, deterministically. A subtree scope is bounded by
/// <see cref="MovementLogLimits.MaxSubtreeContainers"/>, and an oversized subtree is
/// reported rather than filtered partially.
/// </remarks>
public sealed class MovementLogService : IMovementLogService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;

    public MovementLogService(IDbContextFactory<InventoryDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<MovementLogPage> GetEntriesAsync(
        MovementLogQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        int limit = Math.Clamp(query.Limit, 1, MovementLogLimits.MaxPageSize);
        int offset = Math.Max(0, query.Offset);

        await using InventoryDbContext context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        IQueryable<MovementLogEntry> entries = context.MovementLogEntries.AsNoTracking();

        if (query.NodeId is Guid nodeId)
        {
            entries = entries.Where(entry => entry.NodeId == nodeId);
        }

        if (query.SubtreeContainerId is Guid scopeContainerId)
        {
            List<Guid>? subtreeIds = await CollectSubtreeIdsAsync(
                context,
                scopeContainerId,
                cancellationToken).ConfigureAwait(false);

            if (subtreeIds is null)
            {
                // A partial filter would show a list that silently omits moves
                // into or out of the containers that were cut from the subtree.
                return new MovementLogPage([], HasMore: false, ScopeTooLarge: true);
            }

            // In or out, against the current tree: a move between two containers
            // inside the subtree also counts, because both ends are in it. The
            // selected container's own move has both ends outside its own current
            // subtree, so it is never included.
            entries = entries.Where(entry =>
                subtreeIds.Contains(entry.FromContainerId) ||
                subtreeIds.Contains(entry.ToContainerId));
        }

        // One row beyond the page tells us whether older entries remain without
        // a second counting query.
        List<MovementLogEntryView> rows = await entries
            .OrderByDescending(entry => entry.Sequence)
            .Skip(offset)
            .Take(limit + 1)
            .Select(entry => new MovementLogEntryView(
                entry.Sequence,
                entry.MovedAt,
                entry.NodeKind,
                entry.NodeId,
                entry.NodeName.Substring(0, MovementLogLimits.MaxStoredNameLength),
                entry.FromContainerId,
                entry.FromContainerName.Substring(0, MovementLogLimits.MaxStoredNameLength),
                entry.ToContainerId,
                entry.ToContainerName.Substring(0, MovementLogLimits.MaxStoredNameLength),
                entry.Hash.Substring(0, MovementLogChain.HashLength),
                entry.PreviousHash.Substring(0, MovementLogChain.HashLength)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > limit;

        return new MovementLogPage(
            hasMore ? rows.Take(limit).ToList() : rows,
            hasMore);
    }

    /// <summary>
    /// Collects a container and every current descendant from one id/parent
    /// projection, breadth first and never recursively. The visited set stops a
    /// cycle, and the number of visited containers is the real depth bound: when it
    /// passes <see cref="MovementLogLimits.MaxSubtreeContainers"/> the walk returns
    /// <see langword="null"/> so the caller reports the scope as too large. A
    /// container that no longer exists yields an empty list, which is an empty page
    /// rather than an error.
    /// </summary>
    private static async Task<List<Guid>?> CollectSubtreeIdsAsync(
        InventoryDbContext context,
        Guid scopeContainerId,
        CancellationToken cancellationToken)
    {
        var containers = await context.Containers
            .AsNoTracking()
            .Select(container => new { container.Id, container.ParentContainerId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!containers.Any(container => container.Id == scopeContainerId))
        {
            return [];
        }

        Dictionary<Guid, List<Guid>> childrenByParent = containers
            .Where(container => container.ParentContainerId is not null)
            .GroupBy(container => container.ParentContainerId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.Select(container => container.Id).ToList());

        List<Guid> subtree = [scopeContainerId];
        HashSet<Guid> seen = [scopeContainerId];

        for (int index = 0; index < subtree.Count; index++)
        {
            if (!childrenByParent.TryGetValue(subtree[index], out List<Guid>? children))
            {
                continue;
            }

            foreach (Guid child in children)
            {
                if (!seen.Add(child))
                {
                    continue;
                }

                subtree.Add(child);

                if (subtree.Count > MovementLogLimits.MaxSubtreeContainers)
                {
                    return null;
                }
            }
        }

        return subtree;
    }

    public async Task<MovementLogVerification> VerifyAsync(CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        // AsAsyncEnumerable streams one row at a time in sequence order, so
        // verifying does not load the log into memory. The projection bounds each
        // row before it is materialised.
        IAsyncEnumerable<MovementLogEntry> entries = context.MovementLogEntries
            .AsNoTracking()
            .OrderBy(entry => entry.Sequence)
            .Select(entry => new MovementLogEntry
            {
                Sequence = entry.Sequence,
                NodeId = entry.NodeId,
                NodeKind = entry.NodeKind,
                NodeName = entry.NodeName.Substring(0, MovementLogLimits.MaxStoredNameLength),
                FromContainerId = entry.FromContainerId,
                FromContainerName = entry.FromContainerName.Substring(0, MovementLogLimits.MaxStoredNameLength),
                ToContainerId = entry.ToContainerId,
                ToContainerName = entry.ToContainerName.Substring(0, MovementLogLimits.MaxStoredNameLength),
                MovedAt = entry.MovedAt,
                PreviousHash = entry.PreviousHash.Substring(0, MovementLogChain.HashLength),
                Hash = entry.Hash.Substring(0, MovementLogChain.HashLength),
            })
            .AsAsyncEnumerable();

        return await MovementLogChain
            .VerifyAsync(entries, cancellationToken)
            .ConfigureAwait(false);
    }
}
