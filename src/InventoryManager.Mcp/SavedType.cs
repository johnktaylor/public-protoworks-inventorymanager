namespace InventoryManager.Mcp;

/// <summary>
/// The id of a saved item or container type, plus the field definitions the save
/// removed. <paramref name="RemovedFieldNames"/> is empty when nothing was
/// removed, which is the normal case.
/// </summary>
public sealed record SavedType(Guid Id, IReadOnlyList<string> RemovedFieldNames);
