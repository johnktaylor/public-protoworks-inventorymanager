namespace InventoryManager.Core.Models;

/// <summary>
/// Summary metadata for a loaded inventory management profile.
/// </summary>
public sealed record InventoryProfileSummary(
    string Key,
    string Name,
    string Description,
    int DisplayOrder,
    bool IsBuiltIn);
