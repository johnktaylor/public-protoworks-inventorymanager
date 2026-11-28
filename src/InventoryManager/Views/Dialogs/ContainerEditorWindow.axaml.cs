using Avalonia.Controls;
using InventoryManager.ViewModels;

namespace InventoryManager.Views.Dialogs;

public partial class ContainerEditorWindow : Window
{
    public ContainerEditorWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    /// <summary>
    /// A save in flight must not be interrupted; the window cancels a close while
    /// the view model reports that dialog actions are unavailable.
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is ContainerEditorViewModel { CanUseDialogActions: false })
        {
            e.Cancel = true;
        }
    }
}
