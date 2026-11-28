namespace InventoryManager.Services;

/// <summary>
/// Watches the active database for changes made by another process. Implementations
/// debounce file-system noise and raise <see cref="Changed"/> on the user-interface
/// thread, so a view model can refresh its view without touching file-system APIs.
/// </summary>
public interface IDatabaseChangeMonitor : IDisposable
{
    /// <summary>
    /// Raised after the watched database or its write-ahead log changes. Events
    /// caused by the application's own writes are not raised.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>Watches <paramref name="databasePath"/> and its sidecar files.</summary>
    void Start(string databasePath);

    /// <summary>Stops watching the current database. Safe to call repeatedly.</summary>
    void Stop();

    /// <summary>
    /// Call immediately before the application writes the database. The state at
    /// this moment is remembered so <see cref="EndLocalWrite"/> can tell whether
    /// anything actually changed.
    /// </summary>
    void BeginLocalWrite();

    /// <summary>
    /// Call after the application's write has completed, whether it succeeded or
    /// failed. The file events produced by that write are then ignored; a write
    /// that changed nothing records no suppression at all.
    /// </summary>
    void EndLocalWrite();
}
