namespace InventoryManager.Mcp;

/// <summary>The JSON body of a failed tool result.</summary>
public sealed record ToolError(string Code, string Message);
