using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>
/// A bounded, pageable search result. <c>matchIds</c> contains only the actual
/// matches on this page (ancestors are not matches); <c>totalMatches</c> is the
/// full match count before paging. <c>truncated</c> says more remains.
/// </summary>
public sealed record SearchToolResult(
    IReadOnlyList<NodeSummary> Nodes,
    IReadOnlyCollection<Guid> MatchIds,
    int TotalMatches,
    int Offset,
    int Limit,
    bool Truncated);

/// <summary>A bounded page of container choices. <c>truncated</c> says more remains.</summary>
public sealed record ContainerChoicePage(
    IReadOnlyList<ContainerChoice> Containers,
    int Offset,
    int Limit,
    bool Truncated);
