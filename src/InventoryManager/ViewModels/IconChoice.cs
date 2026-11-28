namespace InventoryManager.ViewModels;

/// <summary>
/// A selectable type icon: the stored key plus its user-facing label. The
/// automatic choice has no key and resolves its display glyph separately.
/// </summary>
public sealed record IconChoice(string? Key, string Label)
{
    public string GlyphKey => string.IsNullOrEmpty(Key) ? "automatic" : Key;
}
