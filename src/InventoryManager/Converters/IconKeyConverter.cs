using System.Globalization;
using Avalonia.Data.Converters;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Services;

namespace InventoryManager.Converters;

/// <summary>
/// Resolves a view-model icon key such as <c>"home"</c> or
/// <c>"optics-lab/prism"</c> to its monochrome <c>Geometry</c> using the active
/// profile icon catalog and UI chrome resource dictionary.
/// </summary>
public sealed class IconKeyConverter : IValueConverter
{
    private ProfileIconGeometryCache _cache;

    public IconKeyConverter()
        : this(profileCatalog: null)
    {
    }

    public IconKeyConverter(IInventoryProfileCatalog? profileCatalog)
    {
        _cache = new ProfileIconGeometryCache(profileCatalog);
    }

    public IInventoryProfileCatalog? ProfileCatalog
    {
        get => _cache.ProfileCatalog;
        set
        {
            IInventoryProfileCatalog resolved = value ?? InventoryProfileCatalog.BuiltIn;
            if (!ReferenceEquals(_cache.ProfileCatalog, resolved))
            {
                _cache = new ProfileIconGeometryCache(resolved);
            }
        }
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

        return cache.Resolve(key, fallbackKey: TypeIconKeys.DefaultForContainer());
    }

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        throw new NotSupportedException();
}
