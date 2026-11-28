using System.Globalization;
using Avalonia.Data.Converters;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;

namespace InventoryManager.Converters;

/// <summary>
/// Resolves an <see cref="ItemTypeDetails"/> or <see cref="ContainerTypeDetails"/>
/// instance to its effective monochrome <c>Geometry</c>.
/// </summary>
public sealed class TypeIconConverter : IValueConverter
{
    private ProfileIconGeometryCache _cache;

    public TypeIconConverter()
        : this(profileCatalog: null)
    {
    }

    public TypeIconConverter(IInventoryProfileCatalog? profileCatalog)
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
        ProfileIconGeometryCache cache = parameter switch
        {
            ProfileIconGeometryCache explicitCache => explicitCache,
            IInventoryProfileCatalog explicitCatalog when !ReferenceEquals(explicitCatalog, _cache.ProfileCatalog) =>
                new ProfileIconGeometryCache(explicitCatalog),
            _ => _cache,
        };

        IInventoryProfileCatalog catalog = cache.ProfileCatalog;

        (string? key, string? fallbackKey) = value switch
        {
            ItemTypeDetails itemType => (
                NodeIconKey.Resolve(
                    NodeKind.Item,
                    itemType.Name,
                    itemType.Id,
                    itemType.IconKey,
                    catalog),
                TypeIconKeys.DefaultForItem(itemType.Kind)),
            ContainerTypeDetails containerType => (
                NodeIconKey.Resolve(
                    NodeKind.Container,
                    containerType.Name,
                    containerType.Id,
                    containerType.IconKey,
                    catalog),
                TypeIconKeys.DefaultForContainer()),
            _ => (null, null),
        };

        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        return cache.Resolve(key, fallbackKey);
    }

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        throw new NotSupportedException();
}
