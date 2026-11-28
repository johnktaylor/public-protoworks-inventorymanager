namespace InventoryManager.Core.Models;

/// <summary>
/// A hierarchy-preserving search result: every matching node plus all of its
/// ancestor containers, with the ids of the actual matches separate so the UI
/// can highlight them without treating ancestors as matches.
/// </summary>
public sealed record InventorySearchResult(
    IReadOnlyList<NodeSummary> Nodes,
    IReadOnlySet<Guid> MatchIds);
