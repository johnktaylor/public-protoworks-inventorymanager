using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using InventoryManager.Core.Models;

namespace InventoryManager.Converters;

/// <summary>
/// Turns a zoom scale (1.0 = 100%) into a <see cref="ScaleTransform"/> for a
/// <see cref="LayoutTransformControl"/>.
/// </summary>
/// <remarks>
/// A <see cref="Transform"/> is not a visual and has no <c>DataContext</c>, so it
/// cannot carry a <c>$parent</c> binding of its own. Binding the converter to
/// the control's <c>LayoutTransform</c> keeps the zoom lookup on a visual that
/// does have a data context.
/// </remarks>
public sealed class ZoomToTransformConverter : IValueConverter
{
    public object Convert(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        double scale = value is double zoom && double.IsFinite(zoom) && zoom > 0
            ? ZoomRules.Normalize(zoom)
            : ZoomRules.Default;

        return new ScaleTransform(scale, scale);
    }

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        throw new NotSupportedException();
}
