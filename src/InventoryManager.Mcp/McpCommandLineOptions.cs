namespace InventoryManager.Mcp;

/// <summary>The command line as parsed, before the host is built.</summary>
internal sealed record McpCommandLineOptions(string? DatabasePath, bool ReadOnly, bool ShowHelp);
