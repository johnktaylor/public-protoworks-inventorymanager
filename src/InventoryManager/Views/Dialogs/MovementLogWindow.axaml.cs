using Avalonia.Controls;
using InventoryManager.ViewModels;

namespace InventoryManager.Views.Dialogs;

public partial class MovementLogWindow : Window
{
    public MovementLogWindow()
    {
        InitializeComponent();

        // Title-bar X and Alt+F4 bypass the Close command, so cancel in-flight
        // work here too. This is a view-lifetime concern, not view state.
        Closing += (_, _) => (DataContext as MovementLogViewModel)?.CancelPendingWork();
    }
}
