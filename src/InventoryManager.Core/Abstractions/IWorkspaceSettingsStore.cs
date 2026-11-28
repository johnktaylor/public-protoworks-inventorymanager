using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Persists the last opened path and recent-database list outside the inventory
/// database, so they survive switching and never travel with an export.
/// </summary>
public interface IWorkspaceSettingsStore
{
    Task<WorkspaceSettings> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(WorkspaceSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates only the theme using a locked read-modify-write, so it cannot
    /// overwrite the current last path or recent-database list.
    /// </summary>
    Task SaveThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates only the two pane zoom levels using a locked read-modify-write, so
    /// it cannot overwrite the current last path, recent-database list, or theme.
    /// </summary>
    Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates only the embedded web server settings using a locked
    /// read-modify-write, so it cannot overwrite the last path, the recent list,
    /// the theme, or the zoom levels.
    /// </summary>
    Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default);
}
