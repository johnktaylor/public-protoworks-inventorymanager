namespace InventoryManager.Core.Models;

/// <summary>
/// Application-level state that must not live in an inventory database, because it
/// describes which databases exist on this machine.
/// </summary>
public sealed record WorkspaceSettings(
    string? LastDatabasePath,
    IReadOnlyList<string> RecentDatabases,
    ThemePreference Theme = ThemePreference.System,
    double TreeZoom = 1.0,
    double DetailZoom = 1.0)
{
    public static WorkspaceSettings Empty { get; } = new(null, [], ThemePreference.System, 1.0, 1.0);

    /// <summary>
    /// The embedded web server configuration. It is a property rather than a
    /// positional member so a settings file written before the server existed
    /// still loads with the documented defaults.
    /// </summary>
    public ServerSettings Server { get; init; } = ServerSettings.Default;
}
