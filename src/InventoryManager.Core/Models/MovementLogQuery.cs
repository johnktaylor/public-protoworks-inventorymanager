namespace InventoryManager.Core.Models;

/// <summary>
/// One page of the movement log, newest first.
/// </summary>
/// <param name="NodeId">
/// Only entries for this node, or <see langword="null"/> for every node.
/// </param>
/// <param name="Offset">Entries to skip from the newest end; used by "Load more".</param>
/// <param name="Limit">
/// Requested page size. The service clamps it to
/// <see cref="MovementLogLimits.MaxPageSize"/>.
/// </param>
/// <param name="SubtreeContainerId">
/// Only entries whose source (<c>FromContainerId</c>) <b>or</b> destination
/// (<c>ToContainerId</c>) is this container or one of its current descendants, so
/// the list shows everything that moves a node into, out of, or within the
/// subtree as the tree stands now. <see langword="null"/> means every container.
/// When both this and <paramref name="NodeId"/> are set, an entry must match both.
/// </param>
public sealed record MovementLogQuery(
    Guid? NodeId = null,
    int Offset = 0,
    int Limit = MovementLogLimits.DefaultPageSize,
    Guid? SubtreeContainerId = null);
