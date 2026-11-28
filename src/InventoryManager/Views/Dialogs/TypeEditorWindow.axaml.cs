using Avalonia.Controls;
using InventoryManager.ViewModels;

namespace InventoryManager.Views.Dialogs;

public partial class TypeEditorWindow : Window
{
    public TypeEditorWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    /// <summary>A save in flight must not be interrupted by closing the window.</summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is TypeEditorViewModel { IsSaving: true })
        {
            e.Cancel = true;
        }
    }
}
