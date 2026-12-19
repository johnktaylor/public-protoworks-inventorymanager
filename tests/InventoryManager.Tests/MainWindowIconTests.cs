using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Converters;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views;
using InventoryManager.Views.Dialogs;
using SkiaSharp;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Protects the window icon wiring. <see cref="MainWindow_UsesAnIcon"/> covers the
/// <c>Icon</c> attribute in <c>MainWindow.axaml</c>; the resource tests cover the
/// <c>AvaloniaResource</c> include for the embedded <c>app-icon.png</c>. Removing
/// either the attribute or the include fails the relevant test.
/// </summary>
[Collection("Headless UI tests")]
public sealed class MainWindowIconTests
{
    private const string IconResourceUri = "avares://InventoryManager/Assets/app-icon.png";
    private const int MaxEncodedIconBytes = 1024 * 1024;
    private const int IconEdgePixels = 256;

    private static readonly byte[] PngSignature =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [AvaloniaFact]
    public void MainWindow_UsesAnIcon()
    {
        // Construct the XAML-loaded window without showing it. This resolves the
        // Icon attribute without opening a database or starting the change
        // monitor, so it cannot perturb other headless tests' state.
        MainWindow window = new();

        Assert.NotNull(window.Icon);
    }

    [AvaloniaFact]
    public void AppIconResource_Exists()
    {
        Assert.True(
            AssetLoader.Exists(new Uri(IconResourceUri), null),
            $"The embedded icon resource '{IconResourceUri}' was not found.");
    }

    [AvaloniaFact]
    public void AppIconResource_LoadsAsABitmap()
    {
        using Stream stream = AssetLoader.Open(new Uri(IconResourceUri), null);

        Assert.True(stream.CanSeek, "The embedded icon stream must be seekable to bound its length.");
        Assert.InRange(stream.Length, 1, MaxEncodedIconBytes);

        // The headless render interface decodes every bitmap to a 1x1 stub, so
        // the decoded PixelSize cannot prove the committed asset's dimensions.
        // Read the PNG IHDR from the encoded bytes instead; this still catches a
        // wrong-size or non-PNG replacement before the bitmap is constructed.
        Span<byte> header = stackalloc byte[24];
        stream.ReadExactly(header);

        Assert.True(
            header[..8].SequenceEqual(PngSignature),
            "The embedded icon is not a PNG.");
        Assert.Equal("IHDR", Encoding.ASCII.GetString(header[12..16]));
        Assert.Equal(IconEdgePixels, BinaryPrimitives.ReadInt32BigEndian(header[16..20]));
        Assert.Equal(IconEdgePixels, BinaryPrimitives.ReadInt32BigEndian(header[20..24]));

        stream.Position = 0;
        using Bitmap bitmap = new(stream);
    }

    [AvaloniaFact]
    public void UiChromeAndSystemIcons_HaveMatchingStreamGeometriesInIconsAxaml()
    {
        Application app = Assert.IsType<Application>(Application.Current, exactMatch: false);

        string[] expectedChromeAndSystemKeys =
        [
            "automatic",
            "monitor",
            "sun",
            "moon",
            "root",
            "inbox",
            "pencil",
            "copy",
            "trash",
            "tag",
            "search",
            "close",
            "database",
            "folder",
            "upload",
            "download",
            "refresh",
            "add-box",
            "add-package",
            "import-database",
            "expand",
            "collapse",
            "report",
        ];

        Assert.Equal(23, expectedChromeAndSystemKeys.Length);
        Assert.Equal("automatic", IconCatalog.Automatic.GlyphKey);

        foreach (string key in expectedChromeAndSystemKeys)
        {
            Assert.True(
                app.TryFindResource($"icon.{key}", out object? resource),
                $"Icons.axaml is missing StreamGeometry resource 'icon.{key}'.");
            Assert.IsType<StreamGeometry>(resource);
        }
    }

    [AvaloniaFact]
    public void EveryBuiltInTypeIconKeyAndCatalogChoice_ResolvesViaProfileIconGeometryCacheAndConverter()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        IconKeyConverter converter = new(InventoryProfileCatalog.BuiltIn);

        Assert.Equal(265, TypeIconKeys.All.Count);
        Assert.Equal(265, InventoryProfileCatalog.BuiltIn.Icons.Count);
        Assert.Equal(
            TypeIconKeys.All,
            IconCatalog.All.Skip(1).Select(choice => choice.Key!).ToArray());

        Assert.IsType<StreamGeometry>(cache.Resolve(IconCatalog.Automatic.GlyphKey));
        Assert.IsType<StreamGeometry>(
            converter.Convert(IconCatalog.Automatic.GlyphKey, typeof(Geometry), null, CultureInfo.InvariantCulture));

        foreach (ProfileIconDefinition icon in InventoryProfileCatalog.BuiltIn.Icons)
        {
            StreamGeometry parsed = StreamGeometry.Parse(icon.PathData);
            Assert.NotNull(parsed);

            // Avalonia's headless backend computes StreamGeometry.Bounds from command
            // endpoints only (ignoring arc sweeps, so a circle whose arc endpoints share
            // one X coordinate has headless Width == 0). Verify endpoint bounds here and
            // verify the real curved geometry bounds via SkiaSharp below.
            Rect bounds = parsed.Bounds;
            Assert.True(double.IsFinite(bounds.X), $"Icon '{icon.Key}' has non-finite Bounds.X.");
            Assert.True(double.IsFinite(bounds.Y), $"Icon '{icon.Key}' has non-finite Bounds.Y.");
            Assert.True(double.IsFinite(bounds.Width), $"Icon '{icon.Key}' has non-finite Bounds.Width.");
            Assert.True(double.IsFinite(bounds.Height), $"Icon '{icon.Key}' has non-finite Bounds.Height.");
            Assert.True(
                bounds.X >= 0.0,
                $"Icon '{icon.Key}' has headless Bounds.X={bounds.X} outside the 0..24 viewBox.");
            Assert.True(
                bounds.Y >= 0.0,
                $"Icon '{icon.Key}' has headless Bounds.Y={bounds.Y} outside the 0..24 viewBox.");
            Assert.True(
                bounds.Right <= 24.0,
                $"Icon '{icon.Key}' has headless Bounds.Right={bounds.Right} outside the 0..24 viewBox.");
            Assert.True(
                bounds.Bottom <= 24.0,
                $"Icon '{icon.Key}' has headless Bounds.Bottom={bounds.Bottom} outside the 0..24 viewBox.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                float.IsFinite(tightBounds.Left) &&
                float.IsFinite(tightBounds.Top) &&
                float.IsFinite(tightBounds.Right) &&
                float.IsFinite(tightBounds.Bottom),
                $"Icon '{icon.Key}' has non-finite Skia TightBounds {tightBounds}.");
            Assert.True(
                tightBounds.Left >= 0f,
                $"Icon '{icon.Key}' has TightBounds.Left={tightBounds.Left} outside the 0..24 viewBox.");
            Assert.True(
                tightBounds.Top >= 0f,
                $"Icon '{icon.Key}' has TightBounds.Top={tightBounds.Top} outside the 0..24 viewBox.");
            Assert.True(
                tightBounds.Right <= 24f,
                $"Icon '{icon.Key}' has TightBounds.Right={tightBounds.Right} outside the 0..24 viewBox.");
            Assert.True(
                tightBounds.Bottom <= 24f,
                $"Icon '{icon.Key}' has TightBounds.Bottom={tightBounds.Bottom} outside the 0..24 viewBox.");
            Assert.True(
                tightBounds.Width > 0f,
                $"Icon '{icon.Key}' has non-positive TightBounds.Width={tightBounds.Width}.");
            Assert.True(
                tightBounds.Height > 0f,
                $"Icon '{icon.Key}' has non-positive TightBounds.Height={tightBounds.Height}.");
        }

        foreach (string key in TypeIconKeys.All)
        {
            Geometry? cachedGeometry = cache.Resolve(key);
            Assert.IsType<StreamGeometry>(cachedGeometry);

            object? converted = converter.Convert(key, typeof(Geometry), null, CultureInfo.InvariantCulture);
            Assert.IsType<StreamGeometry>(converted);
        }
    }

    [AvaloniaFact]
    public void VideographyPhotographyBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));

        string[] expectedIconKeys =
        [
            "camera-bag",
            "camera-body",
            "camera-filter",
            "camera-lens",
            "drone",
            "dry-cabinet",
            "field-monitor",
            "flight-case",
            "gimbal",
            "memory-card",
            "microphone",
            "softbox",
            "studio-light",
            "tripod",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("videography-photography", icon.ProfileKey);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            Assert.NotSame(defaultBox, resolved);

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Videography icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Videography icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Videography icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void ProductReviewersBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));

        string[] expectedIconKeys =
        [
            "benchmark-scale",
            "cable-adapter",
            "calendar-clock",
            "dispatch-bay",
            "embargo-safe",
            "embargo-seal",
            "forward-parcel",
            "packaging-box",
            "review-desk",
            "review-gift",
            "review-unit",
            "shipping-label",
            "studio-prop",
            "test-meter",
            "trophy-prize",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("product-reviewers", icon.ProfileKey);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            Assert.NotSame(defaultBox, resolved);

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Product Reviewers icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Product Reviewers icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Product Reviewers icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void SmallRetailerBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));

        string[] expectedIconKeys =
        [
            "barcode-tag",
            "bundle-lot",
            "display-case",
            "display-stand",
            "graded-item",
            "label-printer",
            "mail-sack",
            "mailer-envelope",
            "online-listing",
            "order-parcel",
            "packing-bench",
            "photo-station",
            "price-tag",
            "promo-badge",
            "return-arrow",
            "shop-signage",
            "shopping-bag",
            "sku-bin",
            "store-shelf",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("small-retailer", icon.ProfileKey);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            Assert.NotSame(defaultBox, resolved);

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Small Retailer icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Small Retailer icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Small Retailer icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void HomeSmallOfficeBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));

        string[] expectedIconKeys =
        [
            "archive-box",
            "cable-organizer",
            "coffee-cup",
            "desk-pen",
            "desktop-monitor",
            "file-folder",
            "filing-cabinet",
            "hard-drive",
            "it-locker",
            "keyboard-mouse",
            "laptop",
            "network-router",
            "office-chair",
            "office-desk",
            "office-printer",
            "paper-ream",
            "patch-cable",
            "power-dock",
            "server-rack",
            "supply-cupboard",
            "toner-cartridge",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("home-small-office", icon.ProfileKey);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            Assert.NotSame(defaultBox, resolved);

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Home & Small Office icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Home & Small Office icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Home & Small Office icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void TailorsSeamstressesBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));

        string[] expectedIconKeys =
        [
            "bolt-rack",
            "cutting-table",
            "dress-form",
            "fabric-bolt",
            "fabric-swatch",
            "garment-hanger",
            "garment-pattern",
            "garment-rail",
            "haberdashery-drawer",
            "measuring-tape",
            "pattern-file",
            "pressing-board",
            "ribbon-trim",
            "sewing-button",
            "sewing-machine",
            "sewing-needle",
            "steam-iron",
            "tailor-shears",
            "thread-rack",
            "thread-spool",
            "zipper",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("tailors-seamstresses", icon.ProfileKey);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            Assert.NotSame(defaultBox, resolved);

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Tailors & Seamstresses icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Tailors & Seamstresses icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Tailors & Seamstresses icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void DronesUavsSubmersiblesBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));

        string[] expectedIconKeys =
        [
            "battery-charger",
            "flight-controller",
            "fpv-goggles",
            "gps-module",
            "lipo-pack",
            "lipo-safe",
            "pressure-hull",
            "propeller",
            "radio-transmitter",
            "rinse-station",
            "rov-case",
            "rov-thruster",
            "sonar-sensor",
            "spares-organizer",
            "submersible-rov",
            "subsea-tether",
            "telemetry-station",
            "tether-reel",
            "uav-airframe",
            "uav-hangar",
            "uav-payload",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("drones-uavs-submersibles", icon.ProfileKey);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            Assert.NotSame(defaultBox, resolved);

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Drones, UAVs & Submersibles icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Drones, UAVs & Submersibles icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Drones, UAVs & Submersibles icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void EmergencyPreparationNewAndRedesignedBuiltInIcons_ParseWithValidBoundsAndResolveViaCache()
    {
        ProfileIconGeometryCache cache = new(InventoryProfileCatalog.BuiltIn);
        string defaultBoxKey = TypeIconKeys.DefaultForContainer();
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(defaultBoxKey));

        string[] expectedIconKeys =
        [
            // 17 new icons
            "drawer",
            "cabinet",
            "rack",
            "storage-bin",
            "crate",
            "water-jug",
            "condiment",
            "spice-jar",
            "baby-bottle",
            "rations",
            "hygiene",
            "cooking-stove",
            "fire-extinguisher",
            "canister",
            "conserves",
            "backpack",
            "freezer",

            // 4 redesigned icons
            "shelf",
            "room",
            "box",
            "bottle",
        ];

        foreach (string key in expectedIconKeys)
        {
            Assert.True(InventoryProfileCatalog.BuiltIn.TryGetIcon(key, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.Equal("emergency-preparation", icon.ProfileKey);

            StreamGeometry parsed = StreamGeometry.Parse(icon.PathData);
            Assert.NotNull(parsed);

            StreamGeometry resolved = Assert.IsType<StreamGeometry>(cache.Resolve(key));
            if (string.Equals(key, defaultBoxKey, StringComparison.Ordinal))
            {
                Assert.Same(defaultBox, resolved);
            }
            else
            {
                Assert.NotSame(defaultBox, resolved);
            }

            Rect bounds = resolved.Bounds;
            Assert.True(
                double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height),
                $"Emergency Preparation icon '{key}' has non-finite StreamGeometry bounds {bounds}.");
            Assert.True(
                bounds.X >= 0.0 && bounds.Y >= 0.0 && bounds.Right <= 24.0 && bounds.Bottom <= 24.0,
                $"Emergency Preparation icon '{key}' has StreamGeometry bounds {bounds} outside 0..24.");

            using SKPath? skPath = SKPath.ParseSvgPathData(icon.PathData);
            Assert.NotNull(skPath);

            SKRect tightBounds = skPath.TightBounds;
            Assert.True(
                float.IsFinite(tightBounds.Left) &&
                float.IsFinite(tightBounds.Top) &&
                float.IsFinite(tightBounds.Right) &&
                float.IsFinite(tightBounds.Bottom) &&
                tightBounds.Left >= 0f &&
                tightBounds.Top >= 0f &&
                tightBounds.Right <= 24f &&
                tightBounds.Bottom <= 24f &&
                tightBounds.Width > 0f &&
                tightBounds.Height > 0f,
                $"Emergency Preparation icon '{key}' has invalid Skia TightBounds {tightBounds}.");
        }
    }

    [AvaloniaFact]
    public void ExternalProfileIcons_ResolveViaCacheAndConverter_AndFallBackCleanlyWhenProfileIsMissing()
    {
        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "inventorymanager-tests",
            $"icon-cache-{Guid.NewGuid():N}");

        try
        {
            string profileDirectory = Path.Combine(tempDirectory, "optics-lab");
            string iconsDirectory = Path.Combine(profileDirectory, "icons");
            Directory.CreateDirectory(iconsDirectory);

            File.WriteAllText(Path.Combine(profileDirectory, "profile.json"), """
                {
                  "key": "optics-lab",
                  "name": "Optics Lab",
                  "description": "Precision lenses and optical prisms.",
                  "displayOrder": 40,
                  "itemTypes": [
                    { "name": "Prisms", "kind": "Equipment", "iconKey": "prism" }
                  ]
                }
                """);

            File.WriteAllText(Path.Combine(iconsDirectory, "prism.json"), """
                {
                  "label": "Prism",
                  "viewBox": 24,
                  "path": "M12 3L3 20h18L12 3z"
                }
                """);

            InventoryProfileCatalog externalCatalog = InventoryProfileCatalog.Create(tempDirectory);
            Assert.Empty(externalCatalog.LoadWarnings);

            ProfileIconGeometryCache externalCache = new(externalCatalog);
            IconKeyConverter externalConverter = new(externalCatalog);

            StreamGeometry customFromCache = Assert.IsType<StreamGeometry>(externalCache.Resolve("optics-lab/prism"));
            StreamGeometry customFromConverter = Assert.IsType<StreamGeometry>(
                externalConverter.Convert("optics-lab/prism", typeof(Geometry), null, CultureInfo.InvariantCulture));
            StreamGeometry defaultBoxGeometry = Assert.IsType<StreamGeometry>(
                externalCache.Resolve(TypeIconKeys.DefaultForContainer()));

            Assert.NotSame(defaultBoxGeometry, customFromCache);
            Assert.NotSame(defaultBoxGeometry, customFromConverter);

            // When the external profile folder is not installed, both cache and converter
            // fall back cleanly to default geometry without throwing or returning null.
            ProfileIconGeometryCache builtInCache = new(InventoryProfileCatalog.BuiltIn);
            IconKeyConverter builtInConverter = new(InventoryProfileCatalog.BuiltIn);

            StreamGeometry fallbackFromCache = Assert.IsType<StreamGeometry>(builtInCache.Resolve("optics-lab/prism"));
            StreamGeometry builtInBox = Assert.IsType<StreamGeometry>(
                builtInCache.Resolve(TypeIconKeys.DefaultForContainer()));
            Assert.Same(builtInBox, fallbackFromCache);

            StreamGeometry explicitFallback = Assert.IsType<StreamGeometry>(
                builtInCache.Resolve("optics-lab/prism", fallbackKey: "package"));
            StreamGeometry builtInPackage = Assert.IsType<StreamGeometry>(builtInCache.Resolve("package"));
            Assert.Same(builtInPackage, explicitFallback);

            StreamGeometry fallbackFromConverter = Assert.IsType<StreamGeometry>(
                builtInConverter.Convert("optics-lab/prism", typeof(Geometry), null, CultureInfo.InvariantCulture));
            Assert.NotNull(fallbackFromConverter);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public void ProfileIconGeometryCache_RejectsUnparseableAndOutOfBoundsProgrammaticIconsWithFallback()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        InventoryProfileDefinition badIconsProfile = new(
            "bad-icons-lab",
            "Bad Icons Lab",
            "Programmatic profile with unparseable and out-of-bounds icon paths.",
            DisplayOrder: 90,
            IsBuiltIn: false,
            ItemTypes: [],
            ContainerTypes: [])
        {
            Icons =
            [
                new ProfileIconDefinition(
                    "bad-icons-lab/unparseable",
                    "Unparseable",
                    ProfileIconLoader.ExpectedIconViewBox,
                    "M 1 2 L",
                    "bad-icons-lab",
                    IsBuiltIn: false),
                new ProfileIconDefinition(
                    "bad-icons-lab/out-of-bounds",
                    "Out of Bounds",
                    ProfileIconLoader.ExpectedIconViewBox,
                    "M 0 0 L 5000 5000",
                    "bad-icons-lab",
                    IsBuiltIn: false),
            ],
        };

        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, badIconsProfile],
            throwOnConflict: true);
        ProfileIconGeometryCache cache = new(catalog);

        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(cache.Resolve(TypeIconKeys.DefaultForContainer()));
        StreamGeometry packageFallback = Assert.IsType<StreamGeometry>(cache.Resolve("package"));

        Geometry? unparseableDefault = cache.Resolve("bad-icons-lab/unparseable");
        Assert.Same(defaultBox, Assert.IsType<StreamGeometry>(unparseableDefault));

        Geometry? unparseableExplicit = cache.Resolve("bad-icons-lab/unparseable", fallbackKey: "package");
        Assert.Same(packageFallback, Assert.IsType<StreamGeometry>(unparseableExplicit));

        Geometry? outOfBoundsDefault = cache.Resolve("bad-icons-lab/out-of-bounds");
        Assert.Same(defaultBox, Assert.IsType<StreamGeometry>(outOfBoundsDefault));

        Geometry? outOfBoundsExplicit = cache.Resolve("bad-icons-lab/out-of-bounds", fallbackKey: "package");
        Assert.Same(packageFallback, Assert.IsType<StreamGeometry>(outOfBoundsExplicit));
    }

    [AvaloniaFact]
    public void TypeIconConverter_ResolvesExternalProfileIconAndFallsBackWhenUninstalled()
    {
        InventoryProfileCatalog externalCatalog = CreateOpticsLabCatalog();
        ProfileIconGeometryCache externalCache = new(externalCatalog);
        TypeIconConverter converter = new() { GeometryCache = externalCache };

        ItemTypeDetails prismItemType = new(
            Guid.NewGuid(),
            "Prisms",
            ItemKind.Equipment,
            IsBuiltIn: false,
            Fields: [],
            IconKey: "optics-lab/prism");
        ContainerTypeDetails prismContainerType = new(
            Guid.NewGuid(),
            "Optical Vault",
            IsBuiltIn: false,
            IsSystem: false,
            Fields: [],
            IconKey: "optics-lab/prism");

        StreamGeometry expectedPrism = Assert.IsType<StreamGeometry>(externalCache.Resolve("optics-lab/prism"));
        StreamGeometry defaultPackage = Assert.IsType<StreamGeometry>(externalCache.Resolve("package"));
        StreamGeometry defaultBox = Assert.IsType<StreamGeometry>(externalCache.Resolve("box"));

        StreamGeometry convertedItem = Assert.IsType<StreamGeometry>(
            converter.Convert(prismItemType, typeof(Geometry), null, CultureInfo.InvariantCulture));
        StreamGeometry convertedContainer = Assert.IsType<StreamGeometry>(
            converter.Convert(prismContainerType, typeof(Geometry), null, CultureInfo.InvariantCulture));

        Assert.Same(expectedPrism, convertedItem);
        Assert.Same(expectedPrism, convertedContainer);
        Assert.NotSame(defaultPackage, convertedItem);
        Assert.NotSame(defaultBox, convertedContainer);

        // Passing an explicit cache parameter also resolves the external icon on a default converter.
        TypeIconConverter defaultConverter = new(InventoryProfileCatalog.BuiltIn);
        StreamGeometry convertedViaParameter = Assert.IsType<StreamGeometry>(
            defaultConverter.Convert(prismItemType, typeof(Geometry), externalCache, CultureInfo.InvariantCulture));
        Assert.Same(expectedPrism, convertedViaParameter);

        // Without optics-lab installed, TypeIconConverter falls back cleanly to built-in kind defaults.
        StreamGeometry builtInPackage = Assert.IsType<StreamGeometry>(
            defaultConverter.GeometryCache.Resolve("package"));
        StreamGeometry builtInBox = Assert.IsType<StreamGeometry>(
            defaultConverter.GeometryCache.Resolve("box"));

        StreamGeometry itemFallback = Assert.IsType<StreamGeometry>(
            defaultConverter.Convert(prismItemType, typeof(Geometry), null, CultureInfo.InvariantCulture));
        StreamGeometry containerFallback = Assert.IsType<StreamGeometry>(
            defaultConverter.Convert(prismContainerType, typeof(Geometry), null, CultureInfo.InvariantCulture));

        Assert.Same(builtInPackage, itemFallback);
        Assert.Same(builtInBox, containerFallback);
    }

    [AvaloniaFact]
    public void WindowAndDialogResourceConverters_ResolveExternalProfileIconsOnceWired()
    {
        InventoryProfileCatalog externalCatalog = CreateOpticsLabCatalog();
        ProfileIconGeometryCache cache = new(externalCatalog);
        StreamGeometry expectedPrism = Assert.IsType<StreamGeometry>(cache.Resolve("optics-lab/prism"));

        ItemTypeDetails prismItemType = new(
            Guid.NewGuid(),
            "Prisms",
            ItemKind.Equipment,
            IsBuiltIn: false,
            Fields: [],
            IconKey: "optics-lab/prism");
        ContainerTypeDetails prismContainerType = new(
            Guid.NewGuid(),
            "Optical Vault",
            IsBuiltIn: false,
            IsSystem: false,
            Fields: [],
            IconKey: "optics-lab/prism");

        MainWindow mainWindow = new();
        Assert.True(mainWindow.Resources.TryGetValue("IconKeyConverter", out object? mainResource));
        IconKeyConverter mainConverter = Assert.IsType<IconKeyConverter>(mainResource);
        Assert.NotSame(
            expectedPrism,
            mainConverter.Convert("optics-lab/prism", typeof(Geometry), null, CultureInfo.InvariantCulture));

        mainWindow.AttachIconGeometryCache(cache);
        Assert.Same(cache, mainConverter.GeometryCache);
        Assert.Same(
            expectedPrism,
            mainConverter.Convert("optics-lab/prism", typeof(Geometry), null, CultureInfo.InvariantCulture));

        ItemEditorWindow itemEditorWindow = new();
        Assert.True(itemEditorWindow.Resources.TryGetValue("TypeIconConverter", out object? itemResource));
        TypeIconConverter itemConverter = Assert.IsType<TypeIconConverter>(itemResource);
        itemConverter.GeometryCache = cache;
        Assert.Same(
            expectedPrism,
            itemConverter.Convert(prismItemType, typeof(Geometry), null, CultureInfo.InvariantCulture));

        ContainerEditorWindow containerEditorWindow = new();
        Assert.True(containerEditorWindow.Resources.TryGetValue("TypeIconConverter", out object? containerResource));
        TypeIconConverter containerConverter = Assert.IsType<TypeIconConverter>(containerResource);
        containerConverter.GeometryCache = cache;
        Assert.Same(
            expectedPrism,
            containerConverter.Convert(prismContainerType, typeof(Geometry), null, CultureInfo.InvariantCulture));

        TypeEditorWindow typeEditorWindow = new();
        Assert.True(typeEditorWindow.Resources.TryGetValue("IconKeyConverter", out object? typeResource));
        IconKeyConverter typeConverter = Assert.IsType<IconKeyConverter>(typeResource);
        typeConverter.GeometryCache = cache;
        Assert.Same(
            expectedPrism,
            typeConverter.Convert("optics-lab/prism", typeof(Geometry), null, CultureInfo.InvariantCulture));
    }

    [AvaloniaFact]
    public void ProfileIconGeometryCacheAndPluralConverter_ResolveCustomPluralAndFallBackCleanly()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        ProfileIconDefinition pluralIcon = ProfileIconLoader.LoadFromJson(
            "dual-prism",
            """
            {
              "label": "Dual Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "pluralPath": "M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z"
            }
            """,
            "optics-lab",
            isBuiltIn: false);
        ProfileIconDefinition singleOnlyIcon = ProfileIconLoader.LoadFromJson(
            "single-lens",
            """
            {
              "label": "Single Lens",
              "viewBox": 24,
              "path": "M4 12h16"
            }
            """,
            "optics-lab",
            isBuiltIn: false);
        ProfileIconDefinition outOfBoundsPlural = new(
            "optics-lab/out-of-bounds-plural",
            "Out of Bounds Plural",
            ProfileIconLoader.ExpectedIconViewBox,
            "M4 4h16v16H4z",
            "optics-lab",
            IsBuiltIn: false,
            PluralPathData: "M0 0 L5000 5000");

        InventoryProfileDefinition opticsProfile = new(
            "optics-lab",
            "Optics Lab",
            "Optical tools.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes: [],
            ContainerTypes: [])
        {
            Icons = [pluralIcon, singleOnlyIcon, outOfBoundsPlural],
        };

        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, opticsProfile],
            throwOnConflict: true);
        ProfileIconGeometryCache cache = new(catalog);
        PluralIconKeyConverter converter = new() { GeometryCache = cache };

        // Cache resolves & caches custom plural geometry separately from single geometry.
        StreamGeometry singlePrism = Assert.IsType<StreamGeometry>(cache.Resolve("optics-lab/dual-prism"));
        StreamGeometry pluralPrism1 = Assert.IsType<StreamGeometry>(cache.ResolveCustomPlural("optics-lab/dual-prism"));
        StreamGeometry pluralPrism2 = Assert.IsType<StreamGeometry>(cache.ResolveCustomPlural("optics-lab/dual-prism"));
        Assert.Same(pluralPrism1, pluralPrism2);
        Assert.NotSame(singlePrism, pluralPrism1);

        // Absent pluralPath, blank key, unknown key, and out-of-bounds pluralPath return null from ResolveCustomPlural.
        Assert.Null(cache.ResolveCustomPlural("optics-lab/single-lens"));
        Assert.Null(cache.ResolveCustomPlural(null));
        Assert.Null(cache.ResolveCustomPlural("   "));
        Assert.Null(cache.ResolveCustomPlural("optics-lab/missing"));
        Assert.Null(cache.ResolveCustomPlural("optics-lab/out-of-bounds-plural"));

        // Converter returns custom plural geometry when valid, single geometry when absent/out-of-bounds,
        // and Equipment default ("package") when an external key is missing.
        Assert.Same(
            pluralPrism1,
            converter.Convert("optics-lab/dual-prism", typeof(Geometry), null, CultureInfo.InvariantCulture));

        StreamGeometry singleLens = Assert.IsType<StreamGeometry>(cache.Resolve("optics-lab/single-lens"));
        Assert.Same(
            singleLens,
            converter.Convert("optics-lab/single-lens", typeof(Geometry), null, CultureInfo.InvariantCulture));

        StreamGeometry boundedSingle = Assert.IsType<StreamGeometry>(cache.Resolve("optics-lab/out-of-bounds-plural"));
        Assert.Same(
            boundedSingle,
            converter.Convert("optics-lab/out-of-bounds-plural", typeof(Geometry), null, CultureInfo.InvariantCulture));

        StreamGeometry equipmentDefault = Assert.IsType<StreamGeometry>(
            cache.Resolve(TypeIconKeys.DefaultForItem(ItemKind.Equipment)));
        Assert.Same(
            equipmentDefault,
            converter.Convert("missing-lab/unknown-item", typeof(Geometry), null, CultureInfo.InvariantCulture));

        Assert.Null(converter.Convert(null, typeof(Geometry), null, CultureInfo.InvariantCulture));
        Assert.Null(converter.Convert("   ", typeof(Geometry), null, CultureInfo.InvariantCulture));
        Assert.Throws<NotSupportedException>(
            () => converter.ConvertBack(pluralPrism1, typeof(string), null, CultureInfo.InvariantCulture));
    }

    [AvaloniaFact]
    public async Task MainWindow_VirtualGroupRendersCustomPluralOrStackedIcon_WhileContainersAndSingleItemsKeepSingleIcon()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        ProfileIconDefinition pluralIcon = ProfileIconLoader.LoadFromJson(
            "dual-prism",
            """
            {
              "label": "Dual Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "pluralPath": "M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z"
            }
            """,
            "optics-lab",
            isBuiltIn: false);
        ProfileIconDefinition singleOnlyIcon = ProfileIconLoader.LoadFromJson(
            "single-lens",
            """
            {
              "label": "Single Lens",
              "viewBox": 24,
              "path": "M4 12h16"
            }
            """,
            "optics-lab",
            isBuiltIn: false);

        InventoryProfileDefinition opticsProfile = new(
            "optics-lab",
            "Optics Lab",
            "Optical tools.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes:
            [
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "Prisms"),
                    "Prisms",
                    ItemKind.Equipment,
                    DisplayOrder: 1,
                    IconKey: "optics-lab/dual-prism",
                    IsBuiltIn: false,
                    Fields: [],
                    ProfileKeys: ["optics-lab"]),
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "Lenses"),
                    "Lenses",
                    ItemKind.Equipment,
                    DisplayOrder: 2,
                    IconKey: "optics-lab/single-lens",
                    IsBuiltIn: false,
                    Fields: [],
                    ProfileKeys: ["optics-lab"]),
            ],
            ContainerTypes: [])
        {
            Icons = [pluralIcon, singleOnlyIcon],
        };
        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, opticsProfile],
            throwOnConflict: true);
        ProfileIconGeometryCache cache = new(catalog);

        await using TestDatabase db = await TestDatabase.CreateWithProfileAsync("optics-lab", profileCatalog: catalog);
        await db.VirtualGrouping.SetGlobalEnabledAsync(true);

        IReadOnlyList<ItemTypeDetails> itemTypes = await db.Types.GetItemTypesAsync();
        Guid prismTypeId = itemTypes.Single(type => type.Name == "Prisms").Id;
        Guid lensTypeId = itemTypes.Single(type => type.Name == "Lenses").Id;

        Guid boxId = await db.AddContainerAsync("Optics Box", ReservedContainers.MainId);
        // Two Prisms -> virtual group with custom pluralPath.
        await db.AddItemAsync("Crown Prism", boxId, prismTypeId, quantity: 1);
        await db.AddItemAsync("Crown Prism", boxId, prismTypeId, quantity: 2);
        // Two Lenses -> virtual group without pluralPath (uses stacked fallback).
        await db.AddItemAsync("Convex Lens", boxId, lensTypeId, quantity: 1);
        await db.AddItemAsync("Convex Lens", boxId, lensTypeId, quantity: 3);
        // One standalone Prism -> single item (even though icon has pluralPath).
        Guid singlePrismId = await db.AddItemAsync("Solo Prism", boxId, prismTypeId, quantity: 1);

        await using TestApp app = TestApp.Create(db, profileCatalog: catalog);
        await app.InitializeAsync();
        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        harness.Window.AttachIconGeometryCache(cache);
        await harness.PumpAsync();

        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = app.FindNode(boxId)!;
        await harness.ExpandAsync(boxNode);

        InventoryNodeViewModel prismGroup = boxNode.Children.Single(child => child.IsVirtualGroup && child.Name == "Crown Prism");
        InventoryNodeViewModel lensGroup = boxNode.Children.Single(child => child.IsVirtualGroup && child.Name == "Convex Lens");
        InventoryNodeViewModel singlePrism = boxNode.Children.Single(child => !child.IsVirtualGroup && child.Id == singlePrismId);

        // Container and single item keep their first single PathIcon visible and hide the virtual-group panel.
        foreach (InventoryNodeViewModel nonGroup in new[] { boxNode, singlePrism })
        {
            Border rowBorder = harness.FindNodeBorder(nonGroup);
            PathIcon firstIcon = rowBorder.GetVisualDescendants().OfType<PathIcon>().First();
            PathIcon customPluralIcon = rowBorder.GetVisualDescendants().OfType<PathIcon>().Single(c => c.Name == "CustomPluralNodeIcon");
            Panel stackedPanel = rowBorder.GetVisualDescendants().OfType<Panel>().Single(c => c.Name == "StackedPluralNodeIcon");

            Assert.True(firstIcon.IsEffectivelyVisible);
            Assert.NotNull(firstIcon.Data);
            Assert.False(customPluralIcon.IsEffectivelyVisible);
            Assert.False(stackedPanel.IsEffectivelyVisible);
        }

        // Virtual group WITH pluralPath shows CustomPluralNodeIcon with plural geometry and hides StackedPluralNodeIcon.
        Border prismBorder = harness.FindNodeBorder(prismGroup);
        PathIcon prismFirstSingle = prismBorder.GetVisualDescendants().OfType<PathIcon>().First();
        PathIcon prismCustom = prismBorder.GetVisualDescendants().OfType<PathIcon>().Single(c => c.Name == "CustomPluralNodeIcon");
        Panel prismStacked = prismBorder.GetVisualDescendants().OfType<Panel>().Single(c => c.Name == "StackedPluralNodeIcon");
        Assert.False(prismFirstSingle.IsEffectivelyVisible);
        Assert.True(prismCustom.IsEffectivelyVisible);
        Assert.False(prismStacked.IsEffectivelyVisible);
        Assert.Same(cache.ResolveCustomPlural("optics-lab/dual-prism"), prismCustom.Data);

        // Virtual group WITHOUT pluralPath shows StackedPluralNodeIcon (two layers) and hides CustomPluralNodeIcon.
        Border lensBorder = harness.FindNodeBorder(lensGroup);
        PathIcon lensFirstSingle = lensBorder.GetVisualDescendants().OfType<PathIcon>().First();
        PathIcon lensCustom = lensBorder.GetVisualDescendants().OfType<PathIcon>().Single(c => c.Name == "CustomPluralNodeIcon");
        Panel lensStacked = lensBorder.GetVisualDescendants().OfType<Panel>().Single(c => c.Name == "StackedPluralNodeIcon");
        Assert.False(lensFirstSingle.IsEffectivelyVisible);
        Assert.False(lensCustom.IsEffectivelyVisible);
        Assert.True(lensStacked.IsEffectivelyVisible);

        List<PathIcon> stackedLayers = lensStacked.GetVisualDescendants().OfType<PathIcon>().ToList();
        Assert.Equal(2, stackedLayers.Count);
        Geometry singleLensGeometry = Assert.IsType<StreamGeometry>(cache.Resolve("optics-lab/single-lens"));
        Assert.All(stackedLayers, layer => Assert.Same(singleLensGeometry, layer.Data));
    }

    [AvaloniaFact]
    public async Task TypeEditorWindow_ViaDialogService_WiresPluralConverterAndRendersSingleAndGroupedPreviews()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        ProfileIconDefinition pluralIcon = ProfileIconLoader.LoadFromJson(
            "dual-prism",
            """
            {
              "label": "Dual Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "pluralPath": "M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z"
            }
            """,
            "optics-lab",
            isBuiltIn: false);
        ProfileIconDefinition singleOnlyIcon = ProfileIconLoader.LoadFromJson(
            "single-lens",
            """
            {
              "label": "Single Lens",
              "viewBox": 24,
              "path": "M4 12h16"
            }
            """,
            "optics-lab",
            isBuiltIn: false);

        InventoryProfileDefinition opticsProfile = new(
            "optics-lab",
            "Optics Lab",
            "Optical tools.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes: [],
            ContainerTypes: [])
        {
            Icons = [pluralIcon, singleOnlyIcon],
        };
        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, opticsProfile],
            throwOnConflict: true);
        ProfileIconGeometryCache cache = new(catalog);

        await using TestDatabase db = await TestDatabase.CreateWithProfileAsync("optics-lab", profileCatalog: catalog);
        await using TestApp app = TestApp.Create(db, profileCatalog: catalog);
        await app.InitializeAsync();
        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);

        WindowOwner owner = new() { Window = harness.Window };
        DialogService dialogService = new(owner, catalog, cache);

        TypeEditorViewModel editor = new(
            db.Types,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            catalog.Profiles,
            "optics-lab",
            catalog);
        await editor.InitializeAsync();
        editor.NewItemTypeCommand.Execute(null);
        editor.SelectedIcon = IconCatalog.For("optics-lab/dual-prism", editor.IconChoices);

        Exception? callbackException = null;

        Dispatcher.UIThread.Post(
            () =>
            {
                try
                {
                    TypeEditorWindow dialogWindow = harness.Window.OwnedWindows.OfType<TypeEditorWindow>().Single();
                    dialogWindow.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();

                    Assert.True(dialogWindow.Resources.TryGetValue("PluralIconKeyConverter", out object? pluralResource));
                    PluralIconKeyConverter wiredConverter = Assert.IsType<PluralIconKeyConverter>(pluralResource);
                    Assert.Same(cache, wiredConverter.GeometryCache);

                    Control previewRow = dialogWindow.GetVisualDescendants()
                        .OfType<Control>()
                        .Single(control => AutomationProperties.GetName(control) == "Item icon preview");
                    PathIcon singlePreview = dialogWindow.GetVisualDescendants()
                        .OfType<PathIcon>()
                        .Single(control => AutomationProperties.GetName(control) == "Single item icon preview");
                    Panel groupedPreview = dialogWindow.GetVisualDescendants()
                        .OfType<Panel>()
                        .Single(control => AutomationProperties.GetName(control) == "Grouped item icon preview");

                    PathIcon customPluralPreview = groupedPreview.GetVisualDescendants()
                        .OfType<PathIcon>()
                        .Single(control => control.Name == "CustomPluralPreviewIcon");
                    Panel stackedPluralPreview = groupedPreview.GetVisualDescendants()
                        .OfType<Panel>()
                        .Single(control => control.Name == "StackedPluralPreviewIcon");

                    Assert.True(previewRow.IsEffectivelyVisible);
                    Assert.True(singlePreview.IsEffectivelyVisible);
                    Assert.True(groupedPreview.IsEffectivelyVisible);
                    Assert.Same(cache.Resolve("optics-lab/dual-prism"), singlePreview.Data);
                    Assert.True(customPluralPreview.IsEffectivelyVisible);
                    Assert.False(stackedPluralPreview.IsEffectivelyVisible);
                    Assert.Same(cache.ResolveCustomPlural("optics-lab/dual-prism"), customPluralPreview.Data);

                    // Switch to icon without pluralPath -> falls back to stacked 2-layer preview.
                    editor.SelectedIcon = IconCatalog.For("optics-lab/single-lens", editor.IconChoices);
                    Dispatcher.UIThread.RunJobs();
                    dialogWindow.UpdateLayout();

                    Assert.Same(cache.Resolve("optics-lab/single-lens"), singlePreview.Data);
                    Assert.False(customPluralPreview.IsEffectivelyVisible);
                    Assert.True(stackedPluralPreview.IsEffectivelyVisible);
                    List<PathIcon> previewLayers = stackedPluralPreview.GetVisualDescendants().OfType<PathIcon>().ToList();
                    Assert.Equal(2, previewLayers.Count);
                    Assert.All(previewLayers, layer => Assert.Same(cache.Resolve("optics-lab/single-lens"), layer.Data));

                    // Switch to container type -> preview hides.
                    editor.NewContainerTypeCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    dialogWindow.UpdateLayout();
                    Assert.False(previewRow.IsEffectivelyVisible);
                }
                catch (Exception ex)
                {
                    callbackException = ex;
                }
                finally
                {
                    editor.CloseCommand.Execute(null);
                }
            },
            DispatcherPriority.Background);

        await dialogService.ShowTypeEditorAsync(editor);

        if (callbackException is not null)
        {
            ExceptionDispatchInfo.Capture(callbackException).Throw();
        }
    }

    private static InventoryProfileCatalog CreateOpticsLabCatalog()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        ProfileIconDefinition prismIcon = ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "M12 3L3 20h18L12 3z" }""",
            "optics-lab",
            isBuiltIn: false);

        InventoryProfileDefinition opticsProfile = new(
            "optics-lab",
            "Optics Lab",
            "Precision lenses and optical prisms.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes: [],
            ContainerTypes: [])
        {
            Icons = [prismIcon],
        };

        return InventoryProfileCatalog.FromDefinitions([.. embedded, opticsProfile], throwOnConflict: true);
    }
}
