using Avalonia.Threading;

namespace InventoryManager.Services;

/// <summary>The production dispatcher; tests use their own implementation.</summary>
public sealed class AvaloniaUserInterfaceDispatcher : IUserInterfaceDispatcher
{
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Dispatcher.UIThread.Post(action);
    }
}
