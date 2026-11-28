namespace InventoryManager.Services;

/// <summary>
/// Marshals work onto the user-interface thread. Monitors raise file-system
/// events from background threads, so they go through this seam instead of a
/// view model referencing Avalonia's dispatcher directly.
/// </summary>
public interface IUserInterfaceDispatcher
{
    void Post(Action action);
}
