namespace InventoryManager.Mcp;

/// <summary>The item that a delete removed, for confirmation in the transcript.</summary>
public sealed record DeletedItem(Guid Id, string Name, Guid ParentContainerId);
