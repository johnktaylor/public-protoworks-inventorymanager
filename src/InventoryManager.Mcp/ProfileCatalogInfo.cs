using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>Result of the <c>list_profiles</c> MCP tool.</summary>
public sealed record ProfileCatalogInfo(
    string DefaultProfileKey,
    IReadOnlyList<InventoryProfileSummary> Profiles);
