using Avalonia.Controls;
using Avalonia.Input;
using InventoryManager.ViewModels;

namespace InventoryManager.Views.Dialogs;

public partial class ReportsWindow : Window
{
    public ReportsWindow()
    {
        InitializeComponent();

        // Title-bar X and Alt+F4 bypass the Close command, so cancel in-flight
        // work here too. This is a view-lifetime concern, not view state.
        Closing += (_, _) => (DataContext as ReportsViewModel)?.CancelPendingWork();
    }

    /// <summary>
    /// Forwards a header separator drag to the view model, which clamps and
    /// stores the width. The drag and the column identity are view concerns;
    /// the width rule stays in the view model.
    /// </summary>
    private void ColumnResizer_DragDelta(object? sender, VectorEventArgs e)
    {
        if (sender is Control { DataContext: ReportColumnViewModel column }
            && DataContext is ReportsViewModel viewModel)
        {
            viewModel.ResizeColumn(column, e.Vector.X);
        }
    }
}
