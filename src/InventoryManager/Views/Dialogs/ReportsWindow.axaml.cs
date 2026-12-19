using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using InventoryManager.ViewModels;

namespace InventoryManager.Views.Dialogs;

public partial class ReportsWindow : Window
{
    /// <summary>
    /// Horizontal chrome on the header button: <c>Button.Padding="4,0"</c> (8 px)
    /// + caption <c>Margin="0,0,20,0"</c> (20 px) + 4 px safety buffer so
    /// <c>CharacterEllipsis</c> never triggers on an auto-fitted header.
    /// </summary>
    private const double HeaderHorizontalChrome = 8 + 20 + 4;

    /// <summary>
    /// Horizontal chrome on a data cell: <c>TextBlock.Padding="4,0"</c> (8 px)
    /// + 4 px safety buffer so <c>CharacterEllipsis</c> never triggers on an
    /// auto-fitted cell.
    /// </summary>
    private const double CellHorizontalChrome = 8 + 4;

    /// <summary>
    /// Caps synchronous <see cref="TextLayout"/> shaping per string on the UI
    /// thread so oversized or tampered database values cannot stall layout; 1,024
    /// characters already exceeds <see cref="ReportsViewModel.MaximumAutoFitColumnWidth"/>.
    /// </summary>
    private const int MaxMeasuredCharacters = 1024;

    private Thumb? _suppressedDragThumb;

    public ReportsWindow()
    {
        InitializeComponent();

        ReportHeaderColumns.AddHandler(
            InputElement.PointerPressedEvent,
            OnHeaderPointerPressed,
            RoutingStrategies.Tunnel);
        AddHandler(
            InputElement.PointerReleasedEvent,
            OnWindowPointerReleased,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);

        // Title-bar X and Alt+F4 bypass the Close command, so cancel in-flight
        // work here too. This is a view-lifetime concern, not view state.
        Closing += (_, _) => (DataContext as ReportsViewModel)?.CancelPendingWork();
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual source)
        {
            return;
        }

        Thumb? thumb = source.FindAncestorOfType<Thumb>(includeSelf: true);

        if (thumb is null || !thumb.Classes.Contains("column-resizer"))
        {
            return;
        }

        if (e.ClickCount != 2)
        {
            _suppressedDragThumb = null;
            return;
        }

        PointerPointProperties properties = e.GetCurrentPoint(thumb).Properties;

        if (!properties.IsLeftButtonPressed
            || properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        if (thumb.DataContext is not ReportColumnViewModel column
            || DataContext is not ReportsViewModel viewModel)
        {
            return;
        }

        // Thumb.OnPointerPressed marks the press handled on Bubble (suppressing
        // DoubleTapped) and starts a drag. Handling a left double-click during
        // Tunnel auto-fits before Thumb captures the pointer, avoids sorting
        // the underlying header button, and suppresses residual drag deltas
        // until release.
        _suppressedDragThumb = thumb;
        e.Handled = true;

        IReadOnlyList<string> cellTexts = viewModel.GetColumnCellTexts(column);
        double desiredWidth = MeasureAutoFitWidth(thumb, column.Text, cellTexts);
        viewModel.AutoFitColumn(column, desiredWidth);
    }

    private void OnWindowPointerReleased(object? sender, PointerReleasedEventArgs e) =>
        _suppressedDragThumb = null;

    /// <summary>
    /// Forwards a header separator drag to the view model, which clamps and
    /// stores the width. The drag and the column identity are view concerns;
    /// the width rule stays in the view model.
    /// </summary>
    private void ColumnResizer_DragDelta(object? sender, VectorEventArgs e)
    {
        if (sender is Control control
            && !ReferenceEquals(control, _suppressedDragThumb)
            && control.DataContext is ReportColumnViewModel column
            && DataContext is ReportsViewModel viewModel)
        {
            viewModel.ResizeColumn(column, e.Vector.X);
        }
    }

    private static double MeasureAutoFitWidth(
        TemplatedControl control,
        string headerText,
        IReadOnlyList<string> cellTexts)
    {
        FontFamily fontFamily = control.FontFamily;
        FontStyle fontStyle = control.FontStyle;
        FontStretch fontStretch = control.FontStretch;
        double fontSize = control.FontSize;
        FlowDirection flowDirection = control.FlowDirection;

        Typeface headerTypeface = new(fontFamily, fontStyle, FontWeight.SemiBold, fontStretch);
        Typeface cellTypeface = new(fontFamily, fontStyle, FontWeight.Normal, fontStretch);

        double maxWidth = HeaderHorizontalChrome;

        if (!string.IsNullOrEmpty(headerText))
        {
            double headerWidth = MeasureTextWidth(headerText, headerTypeface, fontSize, flowDirection);

            if (TryUpdateMaxWidth(headerWidth, HeaderHorizontalChrome, ref maxWidth))
            {
                return maxWidth;
            }
        }

        HashSet<string> uniqueCells = new(StringComparer.Ordinal);

        foreach (string cellText in cellTexts)
        {
            if (!string.IsNullOrEmpty(cellText) && uniqueCells.Add(cellText))
            {
                double cellWidth = MeasureTextWidth(cellText, cellTypeface, fontSize, flowDirection);

                if (TryUpdateMaxWidth(cellWidth, CellHorizontalChrome, ref maxWidth))
                {
                    break;
                }
            }
        }

        return maxWidth;
    }

    private static bool TryUpdateMaxWidth(
        double measuredTextWidth,
        double chrome,
        ref double maxWidth)
    {
        if (double.IsNaN(measuredTextWidth) || double.IsNegativeInfinity(measuredTextWidth))
        {
            return false;
        }

        if (double.IsPositiveInfinity(measuredTextWidth))
        {
            maxWidth = ReportsViewModel.MaximumAutoFitColumnWidth;
            return true;
        }

        double candidate = measuredTextWidth + chrome;

        if (candidate >= ReportsViewModel.MaximumAutoFitColumnWidth)
        {
            maxWidth = ReportsViewModel.MaximumAutoFitColumnWidth;
            return true;
        }

        maxWidth = Math.Max(maxWidth, candidate);
        return false;
    }

    private static double MeasureTextWidth(
        string text,
        Typeface typeface,
        double fontSize,
        FlowDirection flowDirection)
    {
        string bounded = PrepareTextForMeasurement(text);

        using TextLayout layout = new(
            bounded,
            typeface,
            fontSize,
            Brushes.Black,
            textWrapping: TextWrapping.NoWrap,
            flowDirection: flowDirection,
            maxLines: 1);

        return layout.WidthIncludingTrailingWhitespace;
    }

    private static string PrepareTextForMeasurement(string text)
    {
        if (text.Length > MaxMeasuredCharacters)
        {
            int limit = char.IsHighSurrogate(text[MaxMeasuredCharacters - 1])
                ? MaxMeasuredCharacters - 1
                : MaxMeasuredCharacters;
            text = text[..limit];
        }

        if (text.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            text = text.Replace('\r', ' ').Replace('\n', ' ');
        }

        return text;
    }
}
