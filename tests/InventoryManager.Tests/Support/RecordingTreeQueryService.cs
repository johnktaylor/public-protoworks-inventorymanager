using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Forwards every tree query to the real service and records which branches
/// were asked for children. Lets a test prove that a mutation refreshes the
/// affected branches instead of reloading the whole tree.
/// </summary>
public sealed class RecordingTreeQueryService : ITreeQueryService
{
    private readonly ITreeQueryService _inner;
    private readonly Queue<(Guid? NodeId, Exception Failure)> _nextGetNodeFailures = new();

    public RecordingTreeQueryService(ITreeQueryService inner)
    {
        _inner = inner;
    }

    /// <summary>
    /// Parent ids passed to <see cref="GetChildrenAsync"/> or
    /// <see cref="GetContainerChildrenViewAsync"/>, in order.
    /// </summary>
    public List<Guid> ChildQueries { get; } = [];

    /// <summary>Node ids passed to <see cref="GetNodeAsync"/>, in order.</summary>
    public List<Guid> NodeQueries { get; } = [];

    /// <summary>When set, <see cref="GetNodeAsync"/> delegates to this hook.</summary>
    public Func<Guid, CancellationToken, Task<NodeDetails?>>? OnGetNode { get; set; }

    /// <summary>When set, <see cref="GetNodeAsync"/> fails with it.</summary>
    public Exception? GetNodeFailure { get; set; }

    /// <summary>
    /// Fails the next <see cref="GetNodeAsync"/> call once (optionally only when
    /// it asks for <paramref name="nodeId"/>), letting subsequent calls succeed.
    /// </summary>
    public void FailNextGetNode(Exception failure, Guid? nodeId = null)
    {
        ArgumentNullException.ThrowIfNull(failure);
        _nextGetNodeFailures.Enqueue((nodeId, failure));
    }

    public void Clear()
    {
        ChildQueries.Clear();
        NodeQueries.Clear();
    }

    public Task<IReadOnlyList<NodeSummary>> GetChildrenAsync(
        Guid parentContainerId,
        CancellationToken cancellationToken = default)
    {
        ChildQueries.Add(parentContainerId);
        return _inner.GetChildrenAsync(parentContainerId, cancellationToken);
    }

    public Task<ContainerChildrenView> GetContainerChildrenViewAsync(
        Guid parentContainerId,
        CancellationToken cancellationToken = default)
    {
        ChildQueries.Add(parentContainerId);
        return _inner.GetContainerChildrenViewAsync(parentContainerId, cancellationToken);
    }

    public Task<IReadOnlyList<ContainerPathNode>> GetAncestorsAsync(
        Guid containerId,
        CancellationToken cancellationToken = default) =>
        _inner.GetAncestorsAsync(containerId, cancellationToken);

    public Task<IReadOnlyList<ContainerPathNode>> GetPathAsync(
        Guid nodeId,
        CancellationToken cancellationToken = default) =>
        _inner.GetPathAsync(nodeId, cancellationToken);

    public Task<NodeDetails?> GetNodeAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        NodeQueries.Add(nodeId);

        if (_nextGetNodeFailures.Count > 0)
        {
            (Guid? targetNodeId, Exception failure) = _nextGetNodeFailures.Peek();

            if (targetNodeId is null || targetNodeId == nodeId)
            {
                _nextGetNodeFailures.Dequeue();
                return Task.FromException<NodeDetails?>(failure);
            }
        }

        if (GetNodeFailure is not null)
        {
            return Task.FromException<NodeDetails?>(GetNodeFailure);
        }

        return OnGetNode is not null
            ? OnGetNode(nodeId, cancellationToken)
            : _inner.GetNodeAsync(nodeId, cancellationToken);
    }

    public Task<IReadOnlyList<ContainerChoice>> GetContainerChoicesAsync(
        CancellationToken cancellationToken = default) =>
        _inner.GetContainerChoicesAsync(cancellationToken);

    public Task<SubtreeSummary> GetSubtreeSummaryAsync(
        Guid containerId,
        CancellationToken cancellationToken = default) =>
        _inner.GetSubtreeSummaryAsync(containerId, cancellationToken);

    public Task<InventorySearchResult> SearchAsync(
        string query,
        CancellationToken cancellationToken = default) =>
        _inner.SearchAsync(query, cancellationToken);
}
