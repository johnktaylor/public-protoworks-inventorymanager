using Avalonia.Controls;
using InventoryManager.ViewModels;

namespace InventoryManager.Views.Dialogs;

public partial class ItemEditorWindow : Window
{
    public ItemEditorWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    /// <summary>
    /// A save in flight must not be interrupted. The view model resets
    /// <c>IsSaving</c> before asking the dialog to close, so a successful save
    /// still closes while a user-initiated close during the save is cancelled.
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is ItemEditorViewModel { IsSaving: true })
        {
            e.Cancel = true;
        }
    }
}
