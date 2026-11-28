namespace InventoryManager.Core.Domain;

/// <summary>
/// Plausible bounds for quantities and configurable numbers. The range is well
/// inside both double precision and decimal, so an editor can always convert a
/// stored value for display and editing.
/// </summary>
public static class NumericRules
{
    public const double MaxQuantity = 1_000_000_000_000d;
    public const double MaxMagnitude = 1_000_000_000_000d;

    public static bool IsPlausibleNumber(double value) =>
        double.IsFinite(value) && value >= -MaxMagnitude && value <= MaxMagnitude;

    public static bool IsPlausibleQuantity(double value) =>
        double.IsFinite(value) && value >= 0 && value <= MaxQuantity;

    /// <summary>
    /// Converts a stored number for the decimal-based editor inputs. A legacy or
    /// corrupt value outside the plausible range yields null, which the editor
    /// reports as a validation error instead of throwing.
    /// </summary>
    public static decimal? ToEditableDecimal(double? value) =>
        value is double number && IsPlausibleNumber(number) ? (decimal)number : null;
}
