using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using InventoryManager.ViewModels;

namespace InventoryManager.Converters;

/// <summary>
/// Maps the view model's alignment enum to Avalonia's text alignment, so the
/// view model itself stays free of Avalonia types.
/// </summary>
public sealed class ReportCellAlignmentConverter : IValueConverter
{
    public object Convert(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        value is ReportCellAlignment.Right ? TextAlignment.Right : TextAlignment.Left;

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        throw new NotSupportedException();
}
