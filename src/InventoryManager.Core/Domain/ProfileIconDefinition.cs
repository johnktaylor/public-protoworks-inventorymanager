namespace InventoryManager.Core.Domain;

/// <summary>
/// A validated monochrome SVG-path icon loaded from a profile's <c>icons/</c> folder.
/// </summary>
public sealed record ProfileIconDefinition(
    string Key,
    string Label,
    int ViewBox,
    string PathData,
    string? ProfileKey,
    bool IsBuiltIn,
    string? PluralPathData = null,
    IReadOnlyList<string>? Keywords = null,
    int KeywordPriority = 0);
