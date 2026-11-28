using Avalonia.Controls;

namespace InventoryManager.Services;

/// <summary>
/// Holds the main window after it is created so dialogs and file pickers can
/// use it as their owner without a circular constructor dependency.
/// </summary>
public sealed class WindowOwner
{
    public Window? Window { get; set; }

    public Window RequireWindow() =>
        Window ?? throw new InvalidOperationException("The main window is not available yet.");
}
