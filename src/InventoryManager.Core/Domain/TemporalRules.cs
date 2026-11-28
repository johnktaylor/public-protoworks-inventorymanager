namespace InventoryManager.Core.Domain;

/// <summary>
/// Plausibility bounds for imported timestamps and dates. They reject corrupt or
/// hostile values without constraining real inventory dates.
/// </summary>
public static class TemporalRules
{
    public static readonly DateTimeOffset MinTimestamp =
        new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset MaxTimestamp =
        new(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly DateOnly MinDate = new(1900, 1, 1);

    public static readonly DateOnly MaxDate = new(2200, 12, 31);

    public static bool IsPlausibleTimestamp(DateTimeOffset value) =>
        value >= MinTimestamp && value <= MaxTimestamp;

    public static bool IsPlausibleDate(DateOnly value) =>
        value >= MinDate && value <= MaxDate;
}
