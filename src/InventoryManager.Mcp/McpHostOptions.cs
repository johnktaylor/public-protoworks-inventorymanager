namespace InventoryManager.Mcp;

/// <summary>Options fixed when the MCP host starts.</summary>
/// <param name="ReadOnly">When true, every mutating tool is rejected.</param>
public sealed record McpHostOptions(bool ReadOnly);
