using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;

namespace InventoryManager.Services;

/// <summary>
/// Resolves icon keys to monochrome <see cref="Geometry"/> instances using the
/// active <see cref="IInventoryProfileCatalog"/>, caching parsed
/// <see cref="StreamGeometry"/> objects per catalog instance.
/// </summary>
public sealed class ProfileIconGeometryCache
{
    private const double MaxBoundCoordinate = 1024.0;
    private const double MaxBoundExtent = 2048.0;

    private readonly IInventoryProfileCatalog _profileCatalog;
    private readonly ConcurrentDictionary<string, StreamGeometry?> _geometries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StreamGeometry?> _pluralGeometries = new(StringComparer.Ordinal);

    public ProfileIconGeometryCache(IInventoryProfileCatalog? profileCatalog = null)
    {
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    public IInventoryProfileCatalog ProfileCatalog => _profileCatalog;

    public Geometry? Resolve(string? iconKey, string? fallbackKey = null)
    {
        if (string.IsNullOrWhiteSpace(iconKey))
        {
            return null;
        }

        if (TryResolveCatalogIcon(iconKey, out StreamGeometry? catalogGeometry))
        {
            return catalogGeometry;
        }

        if (Application.Current?.TryFindResource($"icon.{iconKey}", out object? resource) == true &&
            resource is Geometry resourceGeometry)
        {
            return resourceGeometry;
        }

        // An external profile icon whose profile folder is no longer installed
        // (or whose path failed to parse) falls back cleanly to a built-in glyph.
        if (TypeIconKeys.IsNamespacedExternalKey(iconKey))
        {
            string effectiveFallback = string.IsNullOrWhiteSpace(fallbackKey)
                ? TypeIconKeys.DefaultForContainer()
                : fallbackKey;

            if (TryResolveCatalogIcon(effectiveFallback, out StreamGeometry? fallbackGeometry))
            {
                return fallbackGeometry;
            }

            if (!ReferenceEquals(_profileCatalog, InventoryProfileCatalog.BuiltIn) &&
                InventoryProfileCatalog.BuiltIn.TryGetIcon(effectiveFallback, out ProfileIconDefinition? builtInFallback))
            {
                return _geometries.GetOrAdd(
                    builtInFallback.Key,
                    _ => TryParseGeometry(builtInFallback.PathData));
            }
        }

        return null;
    }

    public Geometry? ResolveCustomPlural(string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey) ||
            !_profileCatalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon) ||
            string.IsNullOrWhiteSpace(icon.PluralPathData))
        {
            return null;
        }

        return _pluralGeometries.GetOrAdd(
            icon.Key,
            _ => TryParseGeometry(icon.PluralPathData));
    }

    private bool TryResolveCatalogIcon(string iconKey, out StreamGeometry? geometry)
    {
        if (!_profileCatalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon))
        {
            geometry = null;
            return false;
        }

        geometry = _geometries.GetOrAdd(icon.Key, _ => TryParseGeometry(icon.PathData));
        return geometry is not null;
    }

    private static StreamGeometry? TryParseGeometry(string pathData)
    {
        try
        {
            StreamGeometry geometry = StreamGeometry.Parse(pathData);
            Rect bounds = geometry.Bounds;

            if (!double.IsFinite(bounds.X) ||
                !double.IsFinite(bounds.Y) ||
                !double.IsFinite(bounds.Width) ||
                !double.IsFinite(bounds.Height) ||
                Math.Abs(bounds.X) > MaxBoundCoordinate ||
                Math.Abs(bounds.Y) > MaxBoundCoordinate ||
                bounds.Width < 0 ||
                bounds.Height < 0 ||
                bounds.Width > MaxBoundExtent ||
                bounds.Height > MaxBoundExtent)
            {
                return null;
            }

            return geometry;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
