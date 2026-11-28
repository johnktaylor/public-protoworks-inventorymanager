using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace InventoryManager.ViewModels;

/// <summary>
/// One report header cell. <see cref="Width"/> starts at the service's
/// weight scaled to the table width and is then resized by dragging the
/// separator on the header's right edge. Every row cell reads its width and
/// alignment from this instance, so a resize updates realised rows without
/// rebuilding them. Clicking the header runs <see cref="SortCommand"/>
/// with this instance, which carries the column index the view model sorts by.
/// </summary>
public sealed partial class ReportColumnViewModel : ObservableObject
{
    public ReportColumnViewModel(
        int index,
        string text,
        double width,
        ReportCellAlignment textAlignment,
        ICommand sortCommand,
        bool canSort)
    {
        Index = index;
        Text = text;
        Width = width;
        TextAlignment = textAlignment;
        SortCommand = sortCommand;
        CanSort = canSort;
    }

    public int Index { get; }

    public string Text { get; }

    /// <summary>
    /// Current on-screen width in pixels. Observable because a drag updates the
    /// header, the row cells, and the horizontal scroll extent together.
    /// </summary>
    [ObservableProperty]
    private double _width;

    public ReportCellAlignment TextAlignment { get; }

    public ICommand SortCommand { get; }

    /// <summary>False for a derived column whose text cannot be sorted.</summary>
    public bool CanSort { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortIndicator))]
    [NotifyPropertyChangedFor(nameof(SortDisplayText))]
    [NotifyPropertyChangedFor(nameof(SortTooltip))]
    [NotifyPropertyChangedFor(nameof(SortAutomationName))]
    private bool _isSorted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortIndicator))]
    [NotifyPropertyChangedFor(nameof(SortDisplayText))]
    [NotifyPropertyChangedFor(nameof(SortTooltip))]
    [NotifyPropertyChangedFor(nameof(SortAutomationName))]
    private bool _sortDescending;

    /// <summary>
    /// Just the direction arrow, or empty when unsorted. The header renders it
    /// as a fixed-width overlay so the caption keeps its full layout width.
    /// </summary>
    public string SortIndicator => (IsSorted, SortDescending) switch
    {
        (true, true) => "▼",
        (true, false) => "▲",
        _ => string.Empty,
    };

    /// <summary>The header caption plus a direction arrow when this column is sorted.</summary>
    public string SortDisplayText => SortIndicator.Length == 0
        ? Text
        : $"{Text} {SortIndicator}";

    /// <summary>Header tooltip that names the column and the current direction.</summary>
    public string SortTooltip => !CanSort
        ? "This column cannot be sorted"
        : (IsSorted, SortDescending) switch
        {
            (true, true) => $"Sorted by {Text} descending. Click to reverse.",
            (true, false) => $"Sorted by {Text} ascending. Click to reverse.",
            _ => $"Sort by {Text}",
        };

    /// <summary>Accessible name for the separator that resizes this column.</summary>
    public string ResizeAutomationName => $"Resize {Text} column";

    /// <summary>Accessible name that a screen reader reads for the header button.</summary>
    public string SortAutomationName => !CanSort
        ? $"{Text}, cannot be sorted"
        : (IsSorted, SortDescending) switch
        {
            (true, true) => $"Sort by {Text}, currently descending",
            (true, false) => $"Sort by {Text}, currently ascending",
            _ => $"Sort by {Text}",
        };
}
