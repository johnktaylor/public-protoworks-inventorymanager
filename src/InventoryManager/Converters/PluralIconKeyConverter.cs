using System.Globalization;
using Avalonia.Data.Converters;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Services;

namespace InventoryManager.Converters;

/// <summary>
/// Resolves a view-model icon key to its custom plural monochrome <c>Geometry</c>
/// when available, falling back to the standard icon geometry so bindings never
/// leave an empty glyph.
/// </summary>
public sealed class PluralIconKeyConverter : IValueConverter
{
    private ProfileIconGeometryCache _cache;

    public PluralIconKeyConverter()
    {
        _cache = new ProfileIconGeometryCache();
    }

    public ProfileIconGeometryCache GeometryCache
    {
        get => _cache;
        set => _cache = value ?? new ProfileIconGeometryCache();
    }

    public object? Convert(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        if (value is not string key || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        ProfileIconGeometryCache cache = parameter switch
        {
            ProfileIconGeometryCache explicitCache => explicitCache,
            IInventoryProfileCatalog explicitCatalog when !ReferenceEquals(explicitCatalog, _cache.ProfileCatalog) =>
                new ProfileIconGeometryCache(explicitCatalog),
            _ => _cache,
        };

        return cache.ResolveCustomPlural(key)
            ?? cache.Resolve(key, fallbackKey: TypeIconKeys.DefaultForItem(ItemKind.Equipment));
    }

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        throw new NotSupportedException();
}
