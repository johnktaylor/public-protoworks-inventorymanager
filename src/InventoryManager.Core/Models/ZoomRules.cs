namespace InventoryManager.Core.Models;

/// <summary>
/// The single source of truth for pane zoom levels: 50% to 200% in 10% steps,
/// with 100% as the default.
/// </summary>
public static class ZoomRules
{
    public const double Min = 0.5;
    public const double Max = 2.0;
    public const double Step = 0.1;
    public const double Default = 1.0;

    /// <summary>
    /// Snaps a value to the nearest 10% step and clamps it to the supported
    /// range. Use this for values produced by the UI or about to be written.
    /// </summary>
    public static double Normalize(double value)
    {
        if (!double.IsFinite(value))
        {
            return Default;
        }

        double snapped = Math.Round(value * 10, MidpointRounding.AwayFromZero) / 10;
        return Math.Clamp(snapped, Min, Max);
    }

    /// <summary>
    /// Validates a value loaded from storage. Unlike <see cref="Normalize"/>,
    /// an off-step or out-of-range value is invalid and falls back to 100%
    /// rather than being snapped, so a hand-edited file cannot silently change
    /// the user's intent.
    /// </summary>
    public static double NormalizePersisted(double? value)
    {
        if (value is not double zoom || !double.IsFinite(zoom) || zoom < Min || zoom > Max)
        {
            return Default;
        }

        double steps = zoom * 10;
        return Math.Abs(steps - Math.Round(steps)) > 1e-9
            ? Default
            : Math.Round(steps, MidpointRounding.AwayFromZero) / 10;
    }
}
