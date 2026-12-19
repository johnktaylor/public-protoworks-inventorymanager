using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Read-only queries that load one branch at a time, never the whole inventory.
/// </summary>
public interface ITreeQueryService
{
    /// <summary>Direct children of a container, containers first, each group by name.</summary>
    Task<IReadOnlyList<NodeSummary>> GetChildrenAsync(
        Guid parentContainerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Direct children of a container together with its effective virtual-grouping
    /// state and partitioned virtual item groups.
    /// </summary>
    Task<ContainerChildrenView> GetContainerChildrenViewAsync(
        Guid parentContainerId,
        CancellationToken cancellationToken = default);

    /// <summary>Ancestors of a container, root first, excluding the container itself.</summary>
    Task<IReadOnlyList<ContainerPathNode>> GetAncestorsAsync(
        Guid containerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The container chain that leads to a node: an item's containing container
    /// and its ancestors, or a container's own ancestors. Root first.
    /// </summary>
    Task<IReadOnlyList<ContainerPathNode>> GetPathAsync(
        Guid nodeId,
        CancellationToken cancellationToken = default);

    Task<NodeDetails?> GetNodeAsync(Guid nodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every container as a flat choice, Root included. Used to build parent
    /// pickers without one query per level.
    /// </summary>
    Task<IReadOnlyList<ContainerChoice>> GetContainerChoicesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Counts for the delete-container preview.</summary>
    Task<SubtreeSummary> GetSubtreeSummaryAsync(
        Guid containerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Case-insensitive search over node and type names, the text of Note and
    /// List items, and node ids. A complete GUID matches that node exactly; a run
    /// of at least eight hex digits matches ids that start with it. The result
    /// contains every match plus its ancestor containers. An empty query, or one
    /// longer than 256 characters, matches nothing.
    /// </summary>
    Task<InventorySearchResult> SearchAsync(
        string query,
        CancellationToken cancellationToken = default);
}
