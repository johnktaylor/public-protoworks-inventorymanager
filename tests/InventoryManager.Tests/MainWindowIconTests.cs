using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using InventoryManager.Converters;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;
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
        Application app = Assert.IsAssignableFrom<Application>(Application.Current);

        string[] expectedChromeAndSystemKeys =
        [
            "automatic",
            "monitor",
            "sun",
            "moon",
            "root",
            "inbox",
            "add",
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

        Assert.Equal(24, expectedChromeAndSystemKeys.Length);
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

        Assert.Equal(166, TypeIconKeys.All.Count);
        Assert.Equal(166, InventoryProfileCatalog.BuiltIn.Icons.Count);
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
