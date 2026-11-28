namespace InventoryManager.Core.Domain;

/// <summary>
/// Limits for configurable text values. String fields are short single-line
/// values; Text fields may be substantially longer, but both are bounded so a
/// record cannot carry an unbounded string.
/// </summary>
public static class FieldValueRules
{
    public const int MaxStringValueLength = 1_000;
    public const int MaxTextValueLength = 32_768;
}
