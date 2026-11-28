namespace InventoryManager.Services;

/// <summary>
/// Product identity shown in the shell and the About dialog. A typed value
/// keeps the composition root free of hand-wired primitive arguments.
/// </summary>
public sealed record ApplicationInfo(string Name, string Version, string Publisher);
