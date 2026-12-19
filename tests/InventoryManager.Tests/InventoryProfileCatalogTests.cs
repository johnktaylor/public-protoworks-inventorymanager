using System.Text;
using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Embedded and external inventory management profile configuration loading,
/// strict schema validation, backward-compatible canonical identities, and
/// safe startup scanning.
/// </summary>
public sealed class InventoryProfileCatalogTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(
        Path.GetTempPath(),
        "inventorymanager-tests",
        $"profiles-{Guid.NewGuid():N}");

    [Fact]
    public void BuiltInCatalog_LoadsAllTwentyProfilesInDisplayOrderWithDescriptionsAndTypes()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        Assert.Equal(
            [
                "electronics-workshop",
                "electricians-storeroom",
                "plumbers-storeroom",
                "metalworking-fabrication",
                "woodworking-carpentry",
                "builders-construction",
                "plasterers-drylining",
                "painters-decorators",
                "glazing-fenestration",
                "horticulture-landscaping",
                "automotive-mechanics",
                "machinists-precision-engineering",
                "videography-photography",
                "pest-control",
                "product-reviewers",
                "small-retailer",
                "home-small-office",
                "tailors-seamstresses",
                "drones-uavs-submersibles",
                "emergency-preparation",
            ],
            catalog.Profiles.Select(profile => profile.Key).ToArray());

        Assert.Equal(
            [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19],
            catalog.Profiles.Select(profile => profile.DisplayOrder).ToArray());
        Assert.Equal(269, catalog.ItemTypes.Count);
        Assert.Equal(150, catalog.ContainerTypes.Count);
        Assert.Equal(272, BuiltInTypes.ItemTypes.Count);
        Assert.Equal(150, BuiltInTypes.ContainerTypes.Count);
        Assert.Empty(catalog.LoadWarnings);

        foreach (InventoryProfileSummary profile in catalog.Profiles)
        {
            Assert.True(profile.IsBuiltIn);
            Assert.False(string.IsNullOrWhiteSpace(profile.Name));
            Assert.False(string.IsNullOrWhiteSpace(profile.Description));
            Assert.True(catalog.HasProfile(profile.Key));
            Assert.Equal(profile, catalog.FindProfile(profile.Key));

            Assert.Contains(
                catalog.ItemTypes,
                type => type.ProfileKeys.Contains(profile.Key, StringComparer.Ordinal));
            Assert.Contains(
                catalog.ContainerTypes,
                type => type.ProfileKeys.Contains(profile.Key, StringComparer.Ordinal));
        }
    }

    [Fact]
    public void EmergencyPreparation_PreservesLegacyTypeCountsAndCanonicalStableIds()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        List<ProfileItemTypeDefinition> emergencyItems = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains(BuiltInTypes.DefaultProfileKey, StringComparer.Ordinal))
            .ToList();
        List<ProfileContainerTypeDefinition> emergencyContainers = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains(BuiltInTypes.DefaultProfileKey, StringComparer.Ordinal))
            .ToList();

        Assert.Equal(13, emergencyItems.Count(type => type.Kind == ItemKind.Food));
        Assert.Equal(11, emergencyItems.Count(type => type.Kind == ItemKind.Equipment));
        Assert.Equal(19, emergencyContainers.Count);

        string[] emergencyIconKeys = emergencyItems
            .Select(type => type.IconKey)
            .Concat(emergencyContainers.Select(type => type.IconKey))
            .ToArray()!;
        Assert.Equal(43, emergencyIconKeys.Length);
        Assert.All(emergencyIconKeys, iconKey => Assert.False(string.IsNullOrWhiteSpace(iconKey)));
        Assert.Equal(
            emergencyIconKeys.Length,
            emergencyIconKeys.Distinct(StringComparer.Ordinal).Count());

        ProfileContainerTypeDefinition household = Assert.Single(
            emergencyContainers,
            type => type.Name == "Household");
        Assert.Equal(BuiltInTypes.HouseholdContainerTypeId, household.Id);
        Assert.Equal(StableIds.Create("container-type", "Household"), household.Id);

        ProfileItemTypeDefinition cannedFood = Assert.Single(
            emergencyItems,
            type => type.Name == "Canned Food");
        Assert.Equal(StableIds.Create("item-type", "Canned Food"), cannedFood.Id);
        Assert.Equal(
            StableIds.Create("item-field-definition", "Canned Food/Brand"),
            cannedFood.Fields.Single(field => field.Name == "Brand").Id);

        ProfileContainerTypeDefinition box = Assert.Single(
            emergencyContainers,
            type => type.Name == "Box");
        Assert.Equal(StableIds.Create("container-type", "Box"), box.Id);
        Assert.Equal(
            StableIds.Create("container-field-definition", "Box/Internal volume (l)"),
            box.Fields.Single(field => field.Name == "Internal volume (l)").Id);
    }

    [Fact]
    public void BuiltInCatalog_MergesSharedTypesIntoOneCanonicalIdWithMultipleProfileKeysAndNoConflicts()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        Assert.Equal(
            catalog.ItemTypes.Count,
            catalog.ItemTypes.Select(type => type.Id).Distinct().Count());
        Assert.Equal(
            catalog.ItemTypes.Count,
            catalog.ItemTypes.Select(type => type.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(
            catalog.ContainerTypes.Count,
            catalog.ContainerTypes.Select(type => type.Id).Distinct().Count());
        Assert.Equal(
            catalog.ContainerTypes.Count,
            catalog.ContainerTypes.Select(type => type.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        ProfileContainerTypeDefinition drawer = Assert.Single(catalog.ContainerTypes, type => type.Name == "Drawer");
        Assert.Equal(StableIds.Create("container-type", "Drawer"), drawer.Id);
        Assert.True(drawer.ProfileKeys.Count > 1);
        Assert.Contains("emergency-preparation", drawer.ProfileKeys);
        Assert.Contains("electronics-workshop", drawer.ProfileKeys);
        Assert.Contains("woodworking-carpentry", drawer.ProfileKeys);
        Assert.Contains("glazing-fenestration", drawer.ProfileKeys);
        Assert.Contains("automotive-mechanics", drawer.ProfileKeys);
        Assert.Contains("machinists-precision-engineering", drawer.ProfileKeys);
        Assert.Contains("product-reviewers", drawer.ProfileKeys);
        Assert.Contains("small-retailer", drawer.ProfileKeys);
        Assert.Contains("home-small-office", drawer.ProfileKeys);
        Assert.Contains("tailors-seamstresses", drawer.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", drawer.ProfileKeys);

        ProfileContainerTypeDefinition box = Assert.Single(catalog.ContainerTypes, type => type.Name == "Box");
        Assert.Contains("emergency-preparation", box.ProfileKeys);
        Assert.Contains("electronics-workshop", box.ProfileKeys);
        Assert.Contains("plumbers-storeroom", box.ProfileKeys);
        Assert.Contains("painters-decorators", box.ProfileKeys);
        Assert.Contains("horticulture-landscaping", box.ProfileKeys);
        Assert.Contains("pest-control", box.ProfileKeys);
        Assert.Contains("videography-photography", box.ProfileKeys);
        Assert.Contains("product-reviewers", box.ProfileKeys);
        Assert.Contains("small-retailer", box.ProfileKeys);
        Assert.Contains("home-small-office", box.ProfileKeys);
        Assert.Contains("tailors-seamstresses", box.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", box.ProfileKeys);

        ProfileContainerTypeDefinition shelf = Assert.Single(catalog.ContainerTypes, type => type.Name == "Shelf");
        Assert.Contains("emergency-preparation", shelf.ProfileKeys);
        Assert.Contains("electricians-storeroom", shelf.ProfileKeys);
        Assert.Contains("metalworking-fabrication", shelf.ProfileKeys);
        Assert.Contains("builders-construction", shelf.ProfileKeys);
        Assert.Contains("machinists-precision-engineering", shelf.ProfileKeys);
        Assert.Contains("pest-control", shelf.ProfileKeys);
        Assert.Contains("videography-photography", shelf.ProfileKeys);
        Assert.Contains("product-reviewers", shelf.ProfileKeys);
        Assert.Contains("small-retailer", shelf.ProfileKeys);
        Assert.Contains("home-small-office", shelf.ProfileKeys);
        Assert.Contains("tailors-seamstresses", shelf.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", shelf.ProfileKeys);

        ProfileContainerTypeDefinition binOrTote = Assert.Single(catalog.ContainerTypes, type => type.Name == "Bin or Tote");
        Assert.Contains("small-retailer", binOrTote.ProfileKeys);
        Assert.Contains("home-small-office", binOrTote.ProfileKeys);
        Assert.Contains("tailors-seamstresses", binOrTote.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", binOrTote.ProfileKeys);

        ProfileContainerTypeDefinition cabinet = Assert.Single(
            catalog.ContainerTypes,
            type => type.Name == "Cabinet or Cupboard");
        Assert.Contains("home-small-office", cabinet.ProfileKeys);
        Assert.Contains("tailors-seamstresses", cabinet.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", cabinet.ProfileKeys);

        ProfileContainerTypeDefinition rack = Assert.Single(catalog.ContainerTypes, type => type.Name == "Rack");
        Assert.Contains("small-retailer", rack.ProfileKeys);
        Assert.Contains("home-small-office", rack.ProfileKeys);
        Assert.Contains("tailors-seamstresses", rack.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", rack.ProfileKeys);

        ProfileContainerTypeDefinition storageRoom = Assert.Single(
            catalog.ContainerTypes,
            type => type.Name == "Storage Room or Zone");
        Assert.Contains("small-retailer", storageRoom.ProfileKeys);
        Assert.Contains("home-small-office", storageRoom.ProfileKeys);
        Assert.Contains("tailors-seamstresses", storageRoom.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", storageRoom.ProfileKeys);

        ProfileContainerTypeDefinition workbench = Assert.Single(catalog.ContainerTypes, type => type.Name == "Workbench");
        Assert.Equal(
            [
                "electronics-workshop",
                "metalworking-fabrication",
                "woodworking-carpentry",
                "automotive-mechanics",
                "machinists-precision-engineering",
            ],
            workbench.ProfileKeys);

        ProfileContainerTypeDefinition rollingToolChest = Assert.Single(
            catalog.ContainerTypes,
            type => type.Name == "Rolling Tool Chest");
        Assert.Equal(
            [
                "metalworking-fabrication",
                "automotive-mechanics",
                "machinists-precision-engineering",
            ],
            rollingToolChest.ProfileKeys);

        ProfileItemTypeDefinition cuttingOil = Assert.Single(
            catalog.ItemTypes,
            type => type.Name == "Cutting Oil and Lubricants");
        Assert.Equal(
            ["metalworking-fabrication", "machinists-precision-engineering"],
            cuttingOil.ProfileKeys);
    }

    [Fact]
    public void WoodworkingCarpentryProfile_RetainsOriginalTypesWithCanonicalStableIdsAndIncludesMergedJoineryTypes()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "woodworking-carpentry");
        Assert.Equal("Carpentry, Joinery & Woodworking Workshop Storeroom", profile.Name);

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("woodworking-carpentry", StringComparer.Ordinal))
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("woodworking-carpentry", StringComparer.Ordinal))
            .ToList();

        Assert.Equal(15, itemTypes.Count);
        Assert.Equal(14, containerTypes.Count);

        string[] originalItemTypeNames =
        [
            "Lumber and Timber",
            "Plywood and Sheet Goods",
            "Moulding, Trim and Dowels",
            "Wood Screws, Nails and Staples",
            "Hinges and Cabinet Hardware",
            "Wood Glue and Adhesives",
            "Stains, Finishes and Varnishes",
            "Sandpaper and Abrasives",
            "Saw Blades and Router Bits",
            "Wood Clamps and Jigs",
            "Hand Planes, Chisels and Saws",
            "Carpentry Measuring Tools",
            "Dust Collection and Safety Gear",
        ];

        foreach (string name in originalItemTypeNames)
        {
            ProfileItemTypeDefinition definition = Assert.Single(itemTypes, type => type.Name == name);
            Assert.Equal(StableIds.Create("item-type", name), definition.Id);
        }

        string[] originalContainerTypeNames =
        [
            "Lumber Rack",
            "Sheet Goods Cart",
            "Hardware Organizer Bin",
            "Dowel and Offcut Bin",
            "Clamp Rack",
            "Finishing Cabinet",
            "Tool Wall Pegboard",
            "Power Tool Case",
            "Drawer",
            "Shelf",
            "Box",
            "Workbench",
            "Storage Room or Zone",
        ];

        foreach (string name in originalContainerTypeNames)
        {
            ProfileContainerTypeDefinition definition = Assert.Single(containerTypes, type => type.Name == name);
            Assert.Equal(StableIds.Create("container-type", name), definition.Id);
        }

        ProfileItemTypeDefinition joineryFixings = Assert.Single(
            itemTypes,
            type => type.Name == "Biscuits, Tenons and Joinery Fixings");
        Assert.Equal(StableIds.Create("item-type", "Biscuits, Tenons and Joinery Fixings"), joineryFixings.Id);
        Assert.Equal("wood-chisel", joineryFixings.IconKey);

        ProfileItemTypeDefinition ironmongery = Assert.Single(
            itemTypes,
            type => type.Name == "Door and Window Ironmongery");
        Assert.Equal(StableIds.Create("item-type", "Door and Window Ironmongery"), ironmongery.Id);
        Assert.Equal("door-handle", ironmongery.IconKey);

        ProfileContainerTypeDefinition bitCase = Assert.Single(
            containerTypes,
            type => type.Name == "Joinery Bit and Blade Case");
        Assert.Equal(StableIds.Create("container-type", "Joinery Bit and Blade Case"), bitCase.Id);
        Assert.Equal("wood-chisel", bitCase.IconKey);

        Assert.True(catalog.TryGetIcon("door-handle", out ProfileIconDefinition? doorHandleIcon));
        Assert.NotNull(doorHandleIcon);
        Assert.True(doorHandleIcon.IsBuiltIn);

        Assert.True(catalog.TryGetIcon("wood-chisel", out ProfileIconDefinition? woodChiselIcon));
        Assert.NotNull(woodChiselIcon);
        Assert.True(woodChiselIcon.IsBuiltIn);
    }

    [Fact]
    public void MetalworkingAndMachinists_MergeSharedItemTypesIntoSingleCanonicalIdsWithBothProfileKeys()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;
        Assert.Empty(catalog.LoadWarnings);

        string[] sharedItemTypeNames =
        [
            "Cutting and Drilling Tooling",
            "Measuring and Layout Tools",
            "Cutting Oil and Lubricants",
        ];

        string[] expectedProfileKeys =
        [
            "metalworking-fabrication",
            "machinists-precision-engineering",
        ];

        foreach (string name in sharedItemTypeNames)
        {
            ProfileItemTypeDefinition shared = Assert.Single(catalog.ItemTypes, type => type.Name == name);
            Assert.Equal(StableIds.Create("item-type", name), shared.Id);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(expectedProfileKeys, shared.ProfileKeys);
            Assert.Equal(expectedProfileKeys, BuiltInTypes.GetItemTypeProfileKeys(shared.Id));
        }
    }

    [Fact]
    public void PestControlProfile_LoadsAllTwelveItemTypesElevenContainersAndEightCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "pest-control");
        Assert.Equal("Pest Control Storeroom", profile.Name);
        Assert.Equal(13, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("pest-control", StringComparer.Ordinal))
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("pest-control", StringComparer.Ordinal))
            .ToList();

        Assert.Equal(12, itemTypes.Count);
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["pest-control"], type.ProfileKeys);
        });

        Assert.Equal(11, containerTypes.Count);

        string[] dedicatedContainerNames =
        [
            "COSHH and Chemical Vault",
            "Bait and Rodenticide Locker",
            "Trap and Monitor Crate",
            "Sprayer and Applicator Bay",
            "Proofing and Netting Rack",
            "Technician Service Van Box",
        ];

        foreach (string name in dedicatedContainerNames)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["pest-control"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Storage Room or Zone",
            "Vehicle",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("pest-control", shared.ProfileKeys);
        }

        string[] expectedIconKeys =
        [
            "bait-station",
            "bird-proofing",
            "chemical-vault",
            "live-trap",
            "mouse-trap",
            "pest-bug",
            "pest-sprayer",
            "proofing-mesh",
        ];

        List<ProfileIconDefinition> pestControlIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "pest-control", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(8, pestControlIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            pestControlIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("pest-control", icon.ProfileKey);
        }
    }

    [Fact]
    public void VideographyPhotographyProfile_LoadsAllFifteenItemTypesElevenContainersAndFourteenCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "videography-photography");
        Assert.Equal("Videography & Photography Storeroom", profile.Name);
        Assert.Equal(12, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(profile.Description));

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("videography-photography", StringComparer.Ordinal))
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("videography-photography", StringComparer.Ordinal))
            .ToList();

        Assert.Equal(15, itemTypes.Count);
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["videography-photography"], type.ProfileKeys);
        });

        Assert.Equal(11, containerTypes.Count);

        string[] dedicatedContainerNames =
        [
            "Pelican or Hard Flight Case",
            "Dry Cabinet or Humidity Box",
            "Camera Bag or Backpack",
            "Lens Locker or Drawer",
            "Lighting and Stand Bay",
            "Media and Battery Charging Station",
        ];

        foreach (string name in dedicatedContainerNames)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["videography-photography"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Storage Room or Zone",
            "Vehicle",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("videography-photography", shared.ProfileKeys);
        }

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

        List<ProfileIconDefinition> videographyIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "videography-photography", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(14, videographyIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            videographyIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("videography-photography", icon.ProfileKey);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
        }
    }

    [Fact]
    public void ProductReviewersProfile_LoadsAllThirteenItemTypesTwelveContainersAndFifteenCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "product-reviewers");
        Assert.Equal("Product Reviewers Storeroom", profile.Name);
        Assert.Equal(14, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(profile.Description));

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("product-reviewers", StringComparer.Ordinal))
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("product-reviewers", StringComparer.Ordinal))
            .ToList();

        Assert.Equal(13, itemTypes.Count);
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["product-reviewers"], type.ProfileKeys);
        });

        ProfileItemTypeDefinition loaner = Assert.Single(itemTypes, type => type.Name == "Review Loaner Units");
        Assert.Contains(loaner.Fields, field => field.Name == "Embargo date and time");
        Assert.Contains(loaner.Fields, field => field.Name == "Return or forward due date");
        Assert.Contains(loaner.Fields, field => field.Name == "Return or forwarding address");

        ProfileItemTypeDefinition forwarding = Assert.Single(itemTypes, type => type.Name == "Forwarding Queue Samples");
        Assert.Contains(forwarding.Fields, field => field.Name == "Forwarding deadline");
        Assert.Contains(forwarding.Fields, field => field.Name == "Forwarding address");

        Assert.Equal(12, containerTypes.Count);

        string[] dedicatedContainerNames =
        [
            "Embargo Safe or Locked Cabinet",
            "Active Review Desk or Shoot Bay",
            "Returns and Forwarding Dispatch Bay",
            "Inbound Press Parcel Intake",
            "Original Packaging Rack",
            "Comparison and Reference Shelf",
            "Loaner Return Shipping Carton",
        ];

        foreach (string name in dedicatedContainerNames)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["product-reviewers"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Drawer",
            "Storage Room or Zone",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("product-reviewers", shared.ProfileKeys);
        }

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

        List<ProfileIconDefinition> reviewerIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "product-reviewers", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(15, reviewerIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            reviewerIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("product-reviewers", icon.ProfileKey);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
        }
    }

    [Fact]
    public void SmallRetailerProfile_LoadsAllThirteenItemTypesThirteenContainersAndNineteenCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "small-retailer");
        Assert.Equal("Small Retailer & Online Seller Storeroom", profile.Name);
        Assert.Equal(15, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(profile.Description));

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("small-retailer", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("small-retailer", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();

        Assert.Equal(13, itemTypes.Count);
        Assert.Equal(Enumerable.Range(1600, 13).ToArray(), itemTypes.Select(type => type.DisplayOrder).ToArray());
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["small-retailer"], type.ProfileKeys);
        });

        Assert.Equal(
            [
                ("Retail Merchandise Stock", "price-tag"),
                ("Online Marketplace Listings", "online-listing"),
                ("Pre-Owned, Vintage and Graded Stock", "graded-item"),
                ("Bundles, Multi-Packs and Job Lots", "bundle-lot"),
                ("Seasonal and Promotional Merchandise", "promo-badge"),
                ("Sold Orders Awaiting Dispatch", "order-parcel"),
                ("Customer Returns and Faulty Stock", "return-arrow"),
                ("Sample, Display and Tester Units", "display-stand"),
                ("Mailers, Cartons and Packing Supplies", "mailer-envelope"),
                ("Shipping Labels, Barcode Stickers and Price Tags", "barcode-tag"),
                ("Retail Bags, Tissue and Gift Wrapping", "shopping-bag"),
                ("POS Hardware, Scales and Label Printers", "label-printer"),
                ("Shop Fixtures, Signage and Display Hardware", "shop-signage"),
            ],
            itemTypes.Select(type => (type.Name, type.IconKey!)).ToArray());

        ProfileItemTypeDefinition merchandise = Assert.Single(itemTypes, type => type.Name == "Retail Merchandise Stock");
        Assert.Contains(merchandise.Fields, field => field.Name == "SKU" && field.FieldType == FieldType.String);
        Assert.Contains(merchandise.Fields, field => field.Name == "Barcode (EAN / UPC)" && field.FieldType == FieldType.String);
        Assert.Contains(merchandise.Fields, field => field.Name == "Unit cost" && field.FieldType == FieldType.Number);
        Assert.Contains(merchandise.Fields, field => field.Name == "Retail price" && field.FieldType == FieldType.Number);

        ProfileItemTypeDefinition listings = Assert.Single(itemTypes, type => type.Name == "Online Marketplace Listings");
        Assert.Contains(listings.Fields, field => field.Name == "Marketplace" && field.FieldType == FieldType.String);
        Assert.Contains(listings.Fields, field => field.Name == "Listing ID or item number" && field.FieldType == FieldType.String);
        Assert.Contains(listings.Fields, field => field.Name == "Listing price" && field.FieldType == FieldType.Number);
        Assert.Contains(listings.Fields, field => field.Name == "Packed weight (g)" && field.FieldType == FieldType.Number);

        ProfileItemTypeDefinition orders = Assert.Single(itemTypes, type => type.Name == "Sold Orders Awaiting Dispatch");
        Assert.Contains(orders.Fields, field => field.Name == "Order number" && field.FieldType == FieldType.String);
        Assert.Contains(orders.Fields, field => field.Name == "Dispatch deadline" && field.FieldType == FieldType.String);
        Assert.Contains(orders.Fields, field => field.Name == "Tracking number" && field.FieldType == FieldType.String);

        Assert.Equal(13, containerTypes.Count);

        (string Name, int DisplayOrder, string IconKey)[] dedicatedContainers =
        [
            ("Shop Floor Display or Gondola", 1600, "store-shelf"),
            ("Glass Counter or Lockable Display Case", 1601, "display-case"),
            ("SKU Picking Bin or Location Bay", 1602, "sku-bin"),
            ("Listing Prep and Photography Station", 1603, "photo-station"),
            ("Packing Bench and Dispatch Station", 1604, "packing-bench"),
            ("Courier Outbound Tote or Mail Sack", 1605, "mail-sack"),
            ("Returns Quarantine and Inspection Bin", 1606, "return-arrow"),
        ];

        foreach ((string name, int displayOrder, string iconKey) in dedicatedContainers)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(displayOrder, container.DisplayOrder);
            Assert.Equal(iconKey, container.IconKey);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["small-retailer"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Drawer",
            "Rack",
            "Storage Room or Zone",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("small-retailer", shared.ProfileKeys);
        }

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

        List<ProfileIconDefinition> retailerIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "small-retailer", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(19, retailerIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            retailerIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("small-retailer", icon.ProfileKey);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
        }
    }

    [Fact]
    public void HomeSmallOfficeProfile_LoadsAllFourteenItemTypesFourteenContainersAndTwentyOneCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "home-small-office");
        Assert.Equal("Home & Small Office", profile.Name);
        Assert.Equal(16, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(profile.Description));

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("home-small-office", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("home-small-office", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();

        Assert.Equal(14, itemTypes.Count);
        Assert.Equal(Enumerable.Range(1700, 14).ToArray(), itemTypes.Select(type => type.DisplayOrder).ToArray());
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["home-small-office"], type.ProfileKeys);
        });

        Assert.Equal(
            [
                ("Computers, Laptops and Workstations", "laptop"),
                ("Monitors and Display Arms", "desktop-monitor"),
                ("Keyboards, Mice and Input Peripherals", "keyboard-mouse"),
                ("Docks, Hubs, Chargers and Power Bricks", "power-dock"),
                ("Networking, Routers and Wi-Fi Hardware", "network-router"),
                ("External Drives, NAS and Backup Media", "hard-drive"),
                ("Printers, Scanners and Shredders", "office-printer"),
                ("Ink, Toner and Printer Consumables", "toner-cartridge"),
                ("Office Paper, Envelopes and Notebooks", "paper-ream"),
                ("Pens, Markers and Desk Stationery", "desk-pen"),
                ("Binders, Folders and Filing Supplies", "file-folder"),
                ("Office Cables, Adapters and Patch Leads", "patch-cable"),
                ("Office Chairs, Desk Furniture and Ergonomics", "office-chair"),
                ("Cleaning, Breakroom and Office Essentials", "coffee-cup"),
            ],
            itemTypes.Select(type => (type.Name, type.IconKey!)).ToArray());

        ProfileItemTypeDefinition computers = Assert.Single(itemTypes, type => type.Name == "Computers, Laptops and Workstations");
        Assert.Contains(computers.Fields, field => field.Name == "Asset tag" && field.FieldType == FieldType.String);
        Assert.Contains(computers.Fields, field => field.Name == "Brand and model" && field.FieldType == FieldType.String);
        Assert.Contains(computers.Fields, field => field.Name == "Serial number" && field.FieldType == FieldType.String);
        Assert.Contains(computers.Fields, field => field.Name == "CPU / RAM / Storage" && field.FieldType == FieldType.String);
        Assert.Contains(computers.Fields, field => field.Name == "Unit cost" && field.FieldType == FieldType.Number);

        ProfileItemTypeDefinition monitors = Assert.Single(itemTypes, type => type.Name == "Monitors and Display Arms");
        Assert.Contains(monitors.Fields, field => field.Name == "Screen size (in)" && field.FieldType == FieldType.Number);
        Assert.Contains(monitors.Fields, field => field.Name == "Resolution and inputs" && field.FieldType == FieldType.String);
        Assert.Contains(monitors.Fields, field => field.Name == "Mount type" && field.FieldType == FieldType.String);

        ProfileItemTypeDefinition consumables = Assert.Single(itemTypes, type => type.Name == "Ink, Toner and Printer Consumables");
        Assert.Contains(consumables.Fields, field => field.Name == "Cartridge or drum code" && field.FieldType == FieldType.String);
        Assert.Contains(consumables.Fields, field => field.Name == "Compatible printer" && field.FieldType == FieldType.String);
        Assert.Contains(consumables.Fields, field => field.Name == "Page yield" && field.FieldType == FieldType.Number);
        Assert.Contains(consumables.Fields, field => field.Name == "Unit cost" && field.FieldType == FieldType.Number);

        Assert.Equal(14, containerTypes.Count);

        (string Name, int DisplayOrder, string IconKey)[] dedicatedContainers =
        [
            ("Workstation or Desk", 1700, "office-desk"),
            ("Filing Cabinet", 1701, "filing-cabinet"),
            ("Server or Network Rack", 1702, "server-rack"),
            ("Stationery Cupboard", 1703, "supply-cupboard"),
            ("Cable and Tech Organizer", 1704, "cable-organizer"),
            ("Archive Box or Banker Box", 1705, "archive-box"),
            ("IT Spares and Loaner Locker", 1706, "it-locker"),
        ];

        foreach ((string name, int displayOrder, string iconKey) in dedicatedContainers)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(displayOrder, container.DisplayOrder);
            Assert.Equal(iconKey, container.IconKey);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["home-small-office"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Drawer",
            "Cabinet or Cupboard",
            "Rack",
            "Storage Room or Zone",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("home-small-office", shared.ProfileKeys);
        }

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

        List<ProfileIconDefinition> officeIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "home-small-office", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(21, officeIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            officeIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("home-small-office", icon.ProfileKey);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
        }
    }

    [Fact]
    public void TailorsSeamstressesProfile_LoadsAllFourteenItemTypesFourteenContainersAndTwentyOneCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "tailors-seamstresses");
        Assert.Equal("Tailors & Seamstresses", profile.Name);
        Assert.Equal(17, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(profile.Description));

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("tailors-seamstresses", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("tailors-seamstresses", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();

        Assert.Equal(14, itemTypes.Count);
        Assert.Equal(Enumerable.Range(1800, 14).ToArray(), itemTypes.Select(type => type.DisplayOrder).ToArray());
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["tailors-seamstresses"], type.ProfileKeys);
        });

        Assert.Equal(
            [
                ("Woven and Dressmaking Fabrics", "fabric-bolt"),
                ("Linings, Interfacings and Canvas", "fabric-swatch"),
                ("Sewing, Overlocker and Embroidery Threads", "thread-spool"),
                ("Buttons, Snaps, Hooks and Fastenings", "sewing-button"),
                ("Zips and Zip Hardware", "zipper"),
                ("Trims, Ribbons, Bias Binding and Elastic", "ribbon-trim"),
                ("Sewing Needles, Pins and Hand-Sewing Tools", "sewing-needle"),
                ("Tailor Shears, Rotary Cutters and Blades", "tailor-shears"),
                ("Measuring, Chalk and Pattern Drafting Tools", "measuring-tape"),
                ("Patterns, Blocks and Pattern Paper", "garment-pattern"),
                ("Sewing Machines, Overlockers and Parts", "sewing-machine"),
                ("Irons, Steamers and Pressing Equipment", "steam-iron"),
                ("Client Garments and Alterations", "garment-hanger"),
                ("Dress Forms, Garment Bags and Studio Supplies", "dress-form"),
            ],
            itemTypes.Select(type => (type.Name, type.IconKey!)).ToArray());

        ProfileItemTypeDefinition fabrics = Assert.Single(itemTypes, type => type.Name == "Woven and Dressmaking Fabrics");
        Assert.Contains(fabrics.Fields, field => field.Name == "Fibre content" && field.FieldType == FieldType.String);
        Assert.Contains(fabrics.Fields, field => field.Name == "Weight (gsm)" && field.FieldType == FieldType.Number);
        Assert.Contains(fabrics.Fields, field => field.Name == "Width (cm)" && field.FieldType == FieldType.Number);
        Assert.Contains(fabrics.Fields, field => field.Name == "Length (m)" && field.FieldType == FieldType.Number);
        Assert.Contains(fabrics.Fields, field => field.Name == "Bolt or dye lot" && field.FieldType == FieldType.String);

        ProfileItemTypeDefinition garments = Assert.Single(itemTypes, type => type.Name == "Client Garments and Alterations");
        Assert.Contains(garments.Fields, field => field.Name == "Client name" && field.FieldType == FieldType.String);
        Assert.Contains(garments.Fields, field => field.Name == "Job or ticket number" && field.FieldType == FieldType.String);
        Assert.Contains(garments.Fields, field => field.Name == "Alteration or bespoke stage" && field.FieldType == FieldType.String);
        Assert.Contains(garments.Fields, field => field.Name == "Quoted price" && field.FieldType == FieldType.Number);

        ProfileItemTypeDefinition machines = Assert.Single(itemTypes, type => type.Name == "Sewing Machines, Overlockers and Parts");
        Assert.Contains(machines.Fields, field => field.Name == "Machine or part type" && field.FieldType == FieldType.String);
        Assert.Contains(machines.Fields, field => field.Name == "Needle or bobbin class" && field.FieldType == FieldType.String);
        Assert.Contains(machines.Fields, field => field.Name == "Last service date" && field.FieldType == FieldType.String);

        Assert.Equal(14, containerTypes.Count);

        (string Name, int DisplayOrder, string IconKey)[] dedicatedContainers =
        [
            ("Fabric Bolt Rack", 1800, "bolt-rack"),
            ("Haberdashery Drawer Cabinet", 1801, "haberdashery-drawer"),
            ("Thread Rack or Spool Stand", 1802, "thread-rack"),
            ("Cutting Table", 1803, "cutting-table"),
            ("Garment Rail or Fitting Rack", 1804, "garment-rail"),
            ("Pattern Hook Rail or Flat File", 1805, "pattern-file"),
            ("Pressing Station", 1806, "pressing-board"),
        ];

        foreach ((string name, int displayOrder, string iconKey) in dedicatedContainers)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(displayOrder, container.DisplayOrder);
            Assert.Equal(iconKey, container.IconKey);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["tailors-seamstresses"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Drawer",
            "Cabinet or Cupboard",
            "Rack",
            "Storage Room or Zone",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("tailors-seamstresses", shared.ProfileKeys);
        }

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

        List<ProfileIconDefinition> tailorIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "tailors-seamstresses", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(21, tailorIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            tailorIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("tailors-seamstresses", icon.ProfileKey);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
        }
    }

    [Fact]
    public void DronesUavsSubmersiblesProfile_LoadsAllFourteenItemTypesFourteenContainersAndTwentyOneCustomIcons()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        InventoryProfileSummary profile = Assert.Single(
            catalog.Profiles,
            summary => summary.Key == "drones-uavs-submersibles");
        Assert.Equal("Drones, UAVs & Submersibles", profile.Name);
        Assert.Equal(18, profile.DisplayOrder);
        Assert.True(profile.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(profile.Description));

        List<ProfileItemTypeDefinition> itemTypes = catalog.ItemTypes
            .Where(type => type.ProfileKeys.Contains("drones-uavs-submersibles", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();
        List<ProfileContainerTypeDefinition> containerTypes = catalog.ContainerTypes
            .Where(type => type.ProfileKeys.Contains("drones-uavs-submersibles", StringComparer.Ordinal))
            .OrderBy(type => type.DisplayOrder)
            .ToList();

        Assert.Equal(14, itemTypes.Count);
        Assert.Equal(Enumerable.Range(1900, 14).ToArray(), itemTypes.Select(type => type.DisplayOrder).ToArray());
        Assert.All(itemTypes, type =>
        {
            Assert.Equal(ItemKind.Equipment, type.Kind);
            Assert.True(type.IsBuiltIn);
            Assert.Equal(StableIds.Create("item-type", type.Name), type.Id);
            Assert.Equal(["drones-uavs-submersibles"], type.ProfileKeys);
        });

        Assert.Equal(
            [
                ("Multirotor and Fixed-Wing UAVs", "uav-airframe"),
                ("Submersibles, ROVs and AUVs", "submersible-rov"),
                ("Propellers, Rotors and Guards", "propeller"),
                ("Brushless Motors, Thrusters and ESCs", "rov-thruster"),
                ("Flight Controllers, Autopilots and Companion Computers", "flight-controller"),
                ("Radio Transmitters, Receivers and Telemetry Links", "radio-transmitter"),
                ("FPV Goggles, Ground Stations and Antennas", "fpv-goggles"),
                ("GPS, Compasses, Airspeed and Navigation Modules", "gps-module"),
                ("LiPo, Li-Ion and Smart Flight Batteries", "lipo-pack"),
                ("Balance Chargers, Power Distribution and LiPo Safes", "battery-charger"),
                ("Aerial Payloads, Thermal Cameras and Gimbals", "uav-payload"),
                ("Pressure Enclosures, Acrylic Tubes, O-Rings and Seals", "pressure-hull"),
                ("Subsea Tethers, Umbilicals and Wet-Mate Connectors", "subsea-tether"),
                ("Sonar, Depth Sensors, Subsea Lights and Buoyancy", "sonar-sensor"),
            ],
            itemTypes.Select(type => (type.Name, type.IconKey!)).ToArray());

        ProfileItemTypeDefinition uavs = Assert.Single(itemTypes, type => type.Name == "Multirotor and Fixed-Wing UAVs");
        Assert.Contains(uavs.Fields, field => field.Name == "Airframe type" && field.FieldType == FieldType.String);
        Assert.Contains(uavs.Fields, field => field.Name == "Max takeoff weight (g)" && field.FieldType == FieldType.Number);
        Assert.Contains(uavs.Fields, field => field.Name == "Flight hours" && field.FieldType == FieldType.Number);

        ProfileItemTypeDefinition rovs = Assert.Single(itemTypes, type => type.Name == "Submersibles, ROVs and AUVs");
        Assert.Contains(rovs.Fields, field => field.Name == "Vehicle class" && field.FieldType == FieldType.String);
        Assert.Contains(rovs.Fields, field => field.Name == "Max depth rating (m)" && field.FieldType == FieldType.Number);
        Assert.Contains(rovs.Fields, field => field.Name == "Thruster count" && field.FieldType == FieldType.Number);

        ProfileItemTypeDefinition hulls = Assert.Single(itemTypes, type => type.Name == "Pressure Enclosures, Acrylic Tubes, O-Rings and Seals");
        Assert.Contains(hulls.Fields, field => field.Name == "Depth rating (m)" && field.FieldType == FieldType.Number);
        Assert.Contains(hulls.Fields, field => field.Name == "Last pressure test" && field.FieldType == FieldType.String);

        Assert.Equal(14, containerTypes.Count);

        (string Name, int DisplayOrder, string IconKey)[] dedicatedContainers =
        [
            ("UAV Hangar Bay or Aircraft Rack", 1900, "uav-hangar"),
            ("LiPo Fireproof Bunker or Battery Cabinet", 1901, "lipo-safe"),
            ("Tether Spool or Umbilical Drum", 1902, "tether-reel"),
            ("ROV Deployment Case or Subsea Trunk", 1903, "rov-case"),
            ("Ground Control and Telemetry Case", 1904, "telemetry-station"),
            ("Propeller and Airframe Spares Tray", 1905, "spares-organizer"),
            ("Subsea Rinse and Maintenance Tank", 1906, "rinse-station"),
        ];

        foreach ((string name, int displayOrder, string iconKey) in dedicatedContainers)
        {
            ProfileContainerTypeDefinition container = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(container.IsBuiltIn);
            Assert.Equal(displayOrder, container.DisplayOrder);
            Assert.Equal(iconKey, container.IconKey);
            Assert.Equal(StableIds.Create("container-type", name), container.Id);
            Assert.Equal(["drones-uavs-submersibles"], container.ProfileKeys);
        }

        string[] sharedContainerNames =
        [
            "Box",
            "Shelf",
            "Bin or Tote",
            "Drawer",
            "Cabinet or Cupboard",
            "Rack",
            "Storage Room or Zone",
        ];

        foreach (string name in sharedContainerNames)
        {
            ProfileContainerTypeDefinition shared = Assert.Single(containerTypes, type => type.Name == name);
            Assert.True(shared.IsBuiltIn);
            Assert.Equal(StableIds.Create("container-type", name), shared.Id);
            Assert.True(shared.ProfileKeys.Count > 1);
            Assert.Contains("drones-uavs-submersibles", shared.ProfileKeys);
        }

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

        List<ProfileIconDefinition> uavIcons = catalog.Icons
            .Where(icon => string.Equals(icon.ProfileKey, "drones-uavs-submersibles", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(21, uavIcons.Count);
        Assert.Equal(
            expectedIconKeys,
            uavIcons.Select(icon => icon.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (string iconKey in expectedIconKeys)
        {
            Assert.True(catalog.TryGetIcon(iconKey, out ProfileIconDefinition? icon));
            Assert.NotNull(icon);
            Assert.True(icon.IsBuiltIn);
            Assert.Equal("drones-uavs-submersibles", icon.ProfileKey);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
        }
    }

    [Fact]
    public void BuiltInProfiles_SharedItemAndContainerTypes_MatchIdenticallyAcrossAllDeclaringProfiles()
    {
        IReadOnlyList<InventoryProfileDefinition> profiles = InventoryProfileLoader.LoadEmbeddedProfiles();
        Assert.Equal(20, profiles.Count);
        InventoryProfileCatalog builtInCatalog = InventoryProfileCatalog.BuiltIn;

        List<IGrouping<string, (string ProfileKey, ProfileItemTypeDefinition Type)>> sharedItemTypes = profiles
            .SelectMany(profile => profile.ItemTypes.Select(type => (ProfileKey: profile.Key, Type: type)))
            .GroupBy(entry => entry.Type.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .ToList();

        Assert.NotEmpty(sharedItemTypes);

        foreach (IGrouping<string, (string ProfileKey, ProfileItemTypeDefinition Type)> group in sharedItemTypes)
        {
            (string firstProfile, ProfileItemTypeDefinition first) = group.First();

            foreach ((string otherProfile, ProfileItemTypeDefinition other) in group.Skip(1))
            {
                Assert.True(
                    first.Kind == other.Kind,
                    $"Shared item type '{group.Key}' has Kind '{first.Kind}' in '{firstProfile}' but '{other.Kind}' in '{otherProfile}'.");
                Assert.True(
                    first.DisplayOrder == other.DisplayOrder,
                    $"Shared item type '{group.Key}' has DisplayOrder {first.DisplayOrder} in '{firstProfile}' but {other.DisplayOrder} in '{otherProfile}'.");
                Assert.True(
                    string.Equals(first.IconKey, other.IconKey, StringComparison.Ordinal),
                    $"Shared item type '{group.Key}' has IconKey '{first.IconKey}' in '{firstProfile}' but '{other.IconKey}' in '{otherProfile}'.");
                AssertFieldsMatch("item", group.Key, firstProfile, first.Fields, otherProfile, other.Fields);
            }
        }

        List<IGrouping<string, (string ProfileKey, ProfileContainerTypeDefinition Type)>> sharedContainerTypes = profiles
            .SelectMany(profile => profile.ContainerTypes.Select(type => (ProfileKey: profile.Key, Type: type)))
            .GroupBy(entry => entry.Type.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .ToList();

        Assert.NotEmpty(sharedContainerTypes);

        foreach (IGrouping<string, (string ProfileKey, ProfileContainerTypeDefinition Type)> group in sharedContainerTypes)
        {
            (string firstProfile, ProfileContainerTypeDefinition first) = group.First();

            foreach ((string otherProfile, ProfileContainerTypeDefinition other) in group.Skip(1))
            {
                Assert.True(
                    first.DisplayOrder == other.DisplayOrder,
                    $"Shared container type '{group.Key}' has DisplayOrder {first.DisplayOrder} in '{firstProfile}' but {other.DisplayOrder} in '{otherProfile}'.");
                Assert.True(
                    string.Equals(first.IconKey, other.IconKey, StringComparison.Ordinal),
                    $"Shared container type '{group.Key}' has IconKey '{first.IconKey}' in '{firstProfile}' but '{other.IconKey}' in '{otherProfile}'.");
                AssertFieldsMatch("container", group.Key, firstProfile, first.Fields, otherProfile, other.Fields);
            }

            Assert.Equal(first.IconKey, builtInCatalog.GetDefaultContainerIconKey(group.Key));
        }
    }

    [Fact]
    public void BuiltInCatalog_AllProfileTypesReferenceKnownIconKeys()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        Assert.All(catalog.ItemTypes, type =>
        {
            Assert.NotNull(type.IconKey);
            Assert.True(
                TypeIconKeys.IsKnown(type.IconKey),
                $"Built-in item type '{type.Name}' references unknown icon '{type.IconKey}'.");
        });

        Assert.All(catalog.ContainerTypes, type =>
        {
            Assert.NotNull(type.IconKey);
            Assert.True(
                TypeIconKeys.IsKnown(type.IconKey),
                $"Built-in container type '{type.Name}' references unknown icon '{type.IconKey}'.");
        });
    }

    [Fact]
    public void ExternalProfileDirectory_LoadsCustomProfileAndAttachesSharedBuiltInContainerWithoutDuplicating()
    {
        WriteProfileFolder(_tempDirectory, "bicycle-workshop", """
            {
              "key": "bicycle-workshop",
              "name": "Bicycle Workshop",
              "description": "Bicycle frames, tyres, inner tubes, drivetrain spares, and workshop tools.",
              "displayOrder": 20,
              "itemTypes": [
                {
                  "name": "Inner Tubes",
                  "kind": "Equipment",
                  "displayOrder": 600,
                  "iconKey": "gasket",
                  "fields": [
                    { "name": "Wheel size", "fieldType": "String", "displayOrder": 0 },
                    { "name": "Valve type", "fieldType": "String", "displayOrder": 1 }
                  ]
                }
              ],
              "containerTypes": [
                {
                  "name": "Bike Repair Stand",
                  "displayOrder": 600,
                  "iconKey": "wrench",
                  "fields": [
                    { "name": "Label", "fieldType": "String", "displayOrder": 0 }
                  ]
                },
                {
                  "name": "Drawer",
                  "displayOrder": 8,
                  "iconKey": "parts-drawer",
                  "fields": [
                    { "name": "Label", "fieldType": "String", "displayOrder": 0 }
                  ]
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(_tempDirectory);

        Assert.Empty(catalog.LoadWarnings);
        Assert.Equal(InventoryProfileCatalog.BuiltIn.Profiles.Count + 1, catalog.Profiles.Count);
        InventoryProfileSummary customProfile = Assert.Single(
            catalog.Profiles,
            profile => profile.Key == "bicycle-workshop");
        Assert.Equal("Bicycle Workshop", customProfile.Name);
        Assert.False(customProfile.IsBuiltIn);

        ProfileItemTypeDefinition tubes = Assert.Single(catalog.ItemTypes, type => type.Name == "Inner Tubes");
        Assert.False(tubes.IsBuiltIn);
        Assert.Equal("gasket", tubes.IconKey);
        Assert.Equal(["bicycle-workshop"], tubes.ProfileKeys);
        Assert.Equal("gasket", catalog.GetDefaultItemIconKey("Inner Tubes"));

        ProfileContainerTypeDefinition stand = Assert.Single(
            catalog.ContainerTypes,
            type => type.Name == "Bike Repair Stand");
        Assert.False(stand.IsBuiltIn);
        Assert.Equal("wrench", stand.IconKey);
        Assert.Equal(["bicycle-workshop"], stand.ProfileKeys);
        Assert.Equal("wrench", catalog.GetDefaultContainerIconKey("Bike Repair Stand"));

        // Shared built-in container type keeps its single canonical definition and built-in flag.
        ProfileContainerTypeDefinition drawer = Assert.Single(catalog.ContainerTypes, type => type.Name == "Drawer");
        Assert.True(drawer.IsBuiltIn);
        Assert.Equal(StableIds.Create("container-type", "Drawer"), drawer.Id);
        Assert.Equal("drawer", drawer.IconKey);
        Assert.Contains("emergency-preparation", drawer.ProfileKeys);
        Assert.Contains("bicycle-workshop", drawer.ProfileKeys);
    }

    [Fact]
    public void LoadFromJson_RejectsMalformedJsonAndUnknownMembers()
    {
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("{ not valid json"));
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(string.Empty));
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("null"));

        string unknownTopLevel = """
            {
              "key": "custom-shop",
              "name": "Custom Shop",
              "description": "Valid description.",
              "unexpectedProperty": true
            }
            """;
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(unknownTopLevel));

        string unknownTypeMember = """
            {
              "key": "custom-shop",
              "name": "Custom Shop",
              "description": "Valid description.",
              "itemTypes": [
                { "name": "Widgets", "kind": "Equipment", "extraFlag": 1 }
              ]
            }
            """;
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(unknownTypeMember));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("UpperCase")]
    [InlineData("-leading-dash")]
    [InlineData("trailing-dash-")]
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("punctuation!")]
    public void LoadFromJson_RejectsInvalidProfileKeySlugs(string invalidKey)
    {
        string json = JsonSerializer.Serialize(new
        {
            key = invalidKey,
            name = "Custom Shop",
            description = "Valid description.",
        });

        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(json));
    }

    [Fact]
    public void LoadFromJson_RejectsOverlongProfileKeyAndControlCharactersInNames()
    {
        string longKey = new('a', InventoryProfileLoader.MaxProfileKeyLength + 1);
        string longKeyJson = JsonSerializer.Serialize(new
        {
            key = longKey,
            name = "Custom Shop",
            description = "Valid description.",
        });
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(longKeyJson));

        string controlInName = JsonSerializer.Serialize(new
        {
            key = "custom-shop",
            name = "Bad\u0007Name",
            description = "Valid description.",
        });
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(controlInName));

        string controlInItemType = JsonSerializer.Serialize(new
        {
            key = "custom-shop",
            name = "Custom Shop",
            description = "Valid description.",
            itemTypes = new[] { new { name = "Bad\nType", kind = "Equipment" } },
        });
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(controlInItemType));
    }

    [Theory]
    [InlineData("Note")]
    [InlineData("List")]
    [InlineData("Attachment")]
    public void LoadFromJson_RejectsReservedContentKindsAndReservedContentTypeNames(string reserved)
    {
        string reservedKindJson = $$"""
            {
              "key": "custom-shop",
              "name": "Custom Shop",
              "description": "Valid description.",
              "itemTypes": [
                { "name": "Custom Content", "kind": "{{reserved}}" }
              ]
            }
            """;
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(reservedKindJson));

        string reservedNameJson = $$"""
            {
              "key": "custom-shop",
              "name": "Custom Shop",
              "description": "Valid description.",
              "itemTypes": [
                { "name": "{{reserved}}", "kind": "Equipment" }
              ]
            }
            """;
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(reservedNameJson));
    }

    [Theory]
    [InlineData(ReservedContainerTypes.RootName)]
    [InlineData(ReservedContainerTypes.UnallocatedName)]
    public void LoadFromJson_RejectsReservedSystemContainerNames(string reservedContainerName)
    {
        string json = $$"""
            {
              "key": "custom-shop",
              "name": "Custom Shop",
              "description": "Valid description.",
              "containerTypes": [
                { "name": "{{reservedContainerName}}" }
              ]
            }
            """;

        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(json));
    }

    [Fact]
    public void LoadFromJson_RejectsUnknownIconKeysAndSizeOrCountLimits()
    {
        string unknownIcon = """
            {
              "key": "custom-shop",
              "name": "Custom Shop",
              "description": "Valid description.",
              "itemTypes": [
                { "name": "Widgets", "kind": "Equipment", "iconKey": "not-a-real-icon" }
              ]
            }
            """;
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(unknownIcon));

        // Exceeding MaxProfileFileBytes
        string oversized = new(' ', InventoryProfileLoader.MaxProfileFileBytes + 1);
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(oversized));

        // Exceeding MaxTypesPerProfile
        var tooManyTypes = Enumerable.Range(0, InventoryProfileLoader.MaxTypesPerProfile + 1)
            .Select(index => new { name = $"Type {index}", kind = "Equipment" })
            .ToArray();
        string tooManyTypesJson = JsonSerializer.Serialize(new
        {
            key = "custom-shop",
            name = "Custom Shop",
            description = "Valid description.",
            itemTypes = tooManyTypes,
        });
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(tooManyTypesJson));

        // Exceeding MaxFieldsPerType
        var tooManyFields = Enumerable.Range(0, InventoryProfileLoader.MaxFieldsPerType + 1)
            .Select(index => new { name = $"Field {index}", fieldType = "String" })
            .ToArray();
        string tooManyFieldsJson = JsonSerializer.Serialize(new
        {
            key = "custom-shop",
            name = "Custom Shop",
            description = "Valid description.",
            itemTypes = new[]
            {
                new { name = "Big Type", kind = "Equipment", fields = tooManyFields },
            },
        });
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(tooManyFieldsJson));
    }

    [Fact]
    public void FromDefinitions_RejectsDuplicateBuiltInKeyAndItemKindConflicts()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();

        InventoryProfileDefinition duplicateKey = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "emergency-preparation",
              "name": "Shadowed Profile",
              "description": "Attempts to shadow a built-in profile."
            }
            """);

        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileCatalog.FromDefinitions([.. embedded, duplicateKey], throwOnConflict: true));

        InventoryProfileDefinition kindConflict = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "conflicting-shop",
              "name": "Conflicting Shop",
              "description": "Declares Canned Food as Equipment.",
              "itemTypes": [
                { "name": "Unique Clean Type", "kind": "Equipment", "iconKey": "wrench" },
                { "name": "Canned Food", "kind": "Equipment", "iconKey": "can" }
              ]
            }
            """);

        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileCatalog.FromDefinitions([.. embedded, kindConflict], throwOnConflict: true));

        // Non-throwing merge skips the conflicting profile completely with no partial types left behind.
        InventoryProfileCatalog safeCatalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, duplicateKey, kindConflict],
            throwOnConflict: false);

        Assert.Equal(20, safeCatalog.Profiles.Count);
        Assert.False(safeCatalog.HasProfile("conflicting-shop"));
        Assert.DoesNotContain(safeCatalog.ItemTypes, type => type.Name == "Unique Clean Type");
        Assert.Equal(2, safeCatalog.LoadWarnings.Count);
    }

    [Fact]
    public void SafeStartupScanning_SkipsInvalidExternalFilesRecordsWarningsAndKeepsValidProfiles()
    {
        WriteProfileFolder(_tempDirectory, "astronomy-kit", """
            {
              "key": "astronomy-kit",
              "name": "Astronomy Kit",
              "description": "Telescopes, eyepieces, mounts, and night-sky accessories.",
              "displayOrder": 30,
              "itemTypes": [
                { "name": "Eyepieces", "kind": "Equipment", "iconKey": "bulb" }
              ]
            }
            """);
        WriteProfileFolder(_tempDirectory, "broken-json", "{ invalid json");
        WriteProfileFolder(_tempDirectory, "bad-icon-profile", """
            {
              "key": "bad-icon-profile",
              "name": "Bad Icon",
              "description": "Uses an unknown icon.",
              "itemTypes": [
                { "name": "Ghost", "kind": "Equipment", "iconKey": "does-not-exist" }
              ]
            }
            """);
        WriteProfileFolder(_tempDirectory, "electronics-workshop", """
            {
              "key": "electronics-workshop",
              "name": "Duplicate Electronics",
              "description": "Cannot shadow built-in."
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(_tempDirectory);

        Assert.Equal(21, catalog.Profiles.Count);
        Assert.True(catalog.HasProfile("astronomy-kit"));
        Assert.False(catalog.HasProfile("bad-icon-profile"));
        Assert.Contains(catalog.ItemTypes, type => type.Name == "Eyepieces");
        Assert.Equal(3, catalog.LoadWarnings.Count);

        // Strict directory loading throws on invalid folders.
        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(_tempDirectory, throwOnInvalid: true));
    }

    [Fact]
    public void LoadFromDirectory_EnforcesCumulativeExternalTypesBudget()
    {
        WriteSizedProfile(_tempDirectory, "batch-01", typeCount: 200, fieldsPerType: 0);
        WriteSizedProfile(_tempDirectory, "batch-02", typeCount: 200, fieldsPerType: 0);
        WriteSizedProfile(_tempDirectory, "batch-03", typeCount: 101, fieldsPerType: 0);

        InventoryRuleException strictException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(_tempDirectory, throwOnInvalid: true));
        Assert.Contains($"{InventoryProfileLoader.MaxTotalExternalTypes} types", strictException.Message);

        IReadOnlyList<InventoryProfileDefinition> tolerant = InventoryProfileLoader.LoadFromDirectory(
            _tempDirectory,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        Assert.Equal(["batch-01", "batch-02"], tolerant.Select(profile => profile.Key).ToArray());
        string warning = Assert.Single(warnings);
        Assert.Contains($"{InventoryProfileLoader.MaxTotalExternalTypes} types", warning);
    }

    [Fact]
    public void LoadFromDirectory_EnforcesCumulativeExternalFieldsBudget()
    {
        // 40 types x 45 fields = 1,800 fields per folder; 3 folders = 5,400 > 5,000 limit.
        WriteSizedProfile(_tempDirectory, "fields-01", typeCount: 40, fieldsPerType: 45);
        WriteSizedProfile(_tempDirectory, "fields-02", typeCount: 40, fieldsPerType: 45);
        WriteSizedProfile(_tempDirectory, "fields-03", typeCount: 40, fieldsPerType: 45);

        InventoryRuleException strictException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(_tempDirectory, throwOnInvalid: true));
        Assert.Contains($"{InventoryProfileLoader.MaxTotalExternalFields} fields", strictException.Message);

        IReadOnlyList<InventoryProfileDefinition> tolerant = InventoryProfileLoader.LoadFromDirectory(
            _tempDirectory,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        Assert.Equal(["fields-01", "fields-02"], tolerant.Select(profile => profile.Key).ToArray());
        string warning = Assert.Single(warnings);
        Assert.Contains($"{InventoryProfileLoader.MaxTotalExternalFields} fields", warning);
    }

    [Fact]
    public void BuiltInCatalog_LoadsAll265EmbeddedIconsWithValidViewBoxLabelsAndPaths()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        Assert.Equal(265, catalog.Icons.Count);
        Assert.Equal(265, TypeIconKeys.All.Count);
        Assert.Equal(
            TypeIconKeys.All,
            catalog.Icons.Select(icon => icon.Key).ToArray());
        Assert.Equal(
            catalog.Icons.Count,
            catalog.Icons.Select(icon => icon.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            catalog.Icons.Count,
            catalog.Icons.Select(icon => icon.PathData).Distinct(StringComparer.Ordinal).Count());

        Assert.All(catalog.Icons, icon =>
        {
            Assert.True(icon.IsBuiltIn);
            Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, icon.ViewBox);
            Assert.False(string.IsNullOrWhiteSpace(icon.Label));
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
            Assert.True(
                icon.PathData[0] is 'M' or 'm',
                $"Built-in icon '{icon.Key}' path does not start with a moveto command.");
            Assert.NotNull(icon.ProfileKey);
            Assert.True(catalog.HasProfile(icon.ProfileKey));
            Assert.True(catalog.IsKnownIconKey(icon.Key));
            Assert.True(catalog.TryGetIcon(icon.Key, out ProfileIconDefinition? resolved));
            Assert.Equal(icon, resolved);
        });
    }

    [Fact]
    public void ExternalProfileWithCustomIcons_NormalizesBareKeysAcceptsNamespacedPreservesBuiltInAndIsolatesProfiles()
    {
        const string prismPath = "M12 3L3 20h18L12 3z";
        const string localBoxPath = "M4 4h16v16H4z";
        const string labABeakerPath = "M7 3h10v2l-1 14H8L7 5V3z";
        const string labBBeakerPath = "M6 3h12v3l-2 15H8L6 6V3z";

        WriteProfileFolder(
            _tempDirectory,
            "optics-lab",
            """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision prisms, lasers, and optical crates.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "Prisms", "kind": "Equipment", "iconKey": "prism" },
                { "name": "Lasers", "kind": "Equipment", "iconKey": "optics-lab/prism" },
                { "name": "Optical Wrenches", "kind": "Equipment", "iconKey": "wrench" }
              ],
              "containerTypes": [
                { "name": "Optics Crate", "iconKey": "box" }
              ]
            }
            """,
            new Dictionary<string, string>
            {
                ["prism"] = $$"""{ "label": "Prism", "viewBox": 24, "path": "{{prismPath}}" }""",
                ["box"] = $$"""{ "label": "Optics Box", "viewBox": 24, "path": "{{localBoxPath}}" }""",
                ["beaker"] = $$"""{ "label": "Optics Beaker", "viewBox": 24, "path": "{{labABeakerPath}}" }""",
            });

        WriteProfileFolder(
            _tempDirectory,
            "chem-lab",
            """
            {
              "key": "chem-lab",
              "name": "Chemistry Lab",
              "description": "Glassware and lab consumables.",
              "displayOrder": 41,
              "itemTypes": [
                { "name": "Flasks", "kind": "Equipment", "iconKey": "beaker" }
              ]
            }
            """,
            new Dictionary<string, string>
            {
                ["beaker"] = $$"""{ "label": "Chem Beaker", "viewBox": 24, "path": "{{labBBeakerPath}}" }""",
            });

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(_tempDirectory);

        Assert.Empty(catalog.LoadWarnings);
        Assert.True(catalog.HasProfile("optics-lab"));
        Assert.True(catalog.HasProfile("chem-lab"));

        // Bare "prism" normalizes to "optics-lab/prism", explicit "optics-lab/prism" is accepted,
        // built-in "wrench" stays "wrench", and local "box" namespaces without hijacking built-in "box".
        Assert.Equal("optics-lab/prism", catalog.ItemTypes.Single(type => type.Name == "Prisms").IconKey);
        Assert.Equal("optics-lab/prism", catalog.ItemTypes.Single(type => type.Name == "Lasers").IconKey);
        Assert.Equal("wrench", catalog.ItemTypes.Single(type => type.Name == "Optical Wrenches").IconKey);
        Assert.Equal("optics-lab/box", catalog.ContainerTypes.Single(type => type.Name == "Optics Crate").IconKey);
        Assert.Equal("chem-lab/beaker", catalog.ItemTypes.Single(type => type.Name == "Flasks").IconKey);

        Assert.True(catalog.TryGetIcon("box", out ProfileIconDefinition? builtInBox));
        Assert.NotNull(builtInBox);
        Assert.True(builtInBox.IsBuiltIn);
        Assert.NotEqual(localBoxPath, builtInBox.PathData);

        Assert.True(catalog.TryGetIcon("optics-lab/box", out ProfileIconDefinition? localBox));
        Assert.NotNull(localBox);
        Assert.False(localBox.IsBuiltIn);
        Assert.Equal("Optics Box", localBox.Label);
        Assert.Equal(localBoxPath, localBox.PathData);

        // Two external profiles defining icons/beaker.json coexist cleanly under distinct namespaces.
        Assert.True(catalog.TryGetIcon("optics-lab/beaker", out ProfileIconDefinition? opticsBeaker));
        Assert.NotNull(opticsBeaker);
        Assert.Equal("Optics Beaker", opticsBeaker.Label);
        Assert.Equal(labABeakerPath, opticsBeaker.PathData);
        Assert.Equal("optics-lab", opticsBeaker.ProfileKey);

        Assert.True(catalog.TryGetIcon("chem-lab/beaker", out ProfileIconDefinition? chemBeaker));
        Assert.NotNull(chemBeaker);
        Assert.Equal("Chem Beaker", chemBeaker.Label);
        Assert.Equal(labBBeakerPath, chemBeaker.PathData);
        Assert.Equal("chem-lab", chemBeaker.ProfileKey);
    }

    [Fact]
    public void LoadFromDirectory_RejectsFolderNameMismatchAndMissingProfileJson()
    {
        string mismatchOnly = Path.Combine(_tempDirectory, "mismatch-only");
        WriteProfileFolder(mismatchOnly, "folder-a", """
            {
              "key": "folder-b",
              "name": "Mismatched Folder",
              "description": "Declares a key different from its folder name."
            }
            """);

        InventoryRuleException mismatchException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(mismatchOnly, throwOnInvalid: true));
        Assert.Contains("does not match", mismatchException.Message);

        string missingJsonOnly = Path.Combine(_tempDirectory, "missing-only");
        Directory.CreateDirectory(Path.Combine(missingJsonOnly, "empty-profile"));

        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(missingJsonOnly, throwOnInvalid: true));

        // In tolerant mode, invalid folders are skipped with warnings while valid folders still load.
        string mixedDir = Path.Combine(_tempDirectory, "mixed");
        WriteProfileFolder(mixedDir, "folder-a", """
            {
              "key": "folder-b",
              "name": "Mismatched Folder",
              "description": "Declares a key different from its folder name."
            }
            """);
        Directory.CreateDirectory(Path.Combine(mixedDir, "empty-profile"));
        WriteProfileFolder(mixedDir, "valid-lab", """
            {
              "key": "valid-lab",
              "name": "Valid Lab",
              "description": "Valid external profile."
            }
            """);

        IReadOnlyList<InventoryProfileDefinition> loaded = InventoryProfileLoader.LoadFromDirectory(
            mixedDir,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        InventoryProfileDefinition valid = Assert.Single(loaded);
        Assert.Equal("valid-lab", valid.Key);
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, message => message.Contains("folder-a", StringComparison.Ordinal));
        Assert.Contains(warnings, message => message.Contains("empty-profile", StringComparison.Ordinal));
    }

    [Fact]
    public void ProfileIconLoader_RejectsInvalidIconJsonMetadataPathsAndStems()
    {
        // Valid defaults: omitted viewBox defaults to 24 and lowercase moveto 'm' is allowed.
        ProfileIconDefinition valid = ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "path": "m12 3 -9 17h18z" }""",
            "optics-lab",
            isBuiltIn: false);
        Assert.Equal("optics-lab/prism", valid.Key);
        Assert.Equal("Prism", valid.Label);
        Assert.Equal(ProfileIconLoader.ExpectedIconViewBox, valid.ViewBox);
        Assert.Equal("optics-lab", valid.ProfileKey);
        Assert.False(valid.IsBuiltIn);

        // Empty, malformed, null, and unknown JSON members.
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson("prism", string.Empty, "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson("prism", "{ bad", "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson("prism", "null", "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "M1 1h10z", "fill": "#ff0000" }""",
            "optics-lab"));

        // Invalid viewBox values.
        foreach (int badViewBox in new[] { 16, 0, -24, 32 })
        {
            string badViewBoxJson = $$"""{ "label": "Prism", "viewBox": {{badViewBox}}, "path": "M1 1h10z" }""";
            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("prism", badViewBoxJson, "optics-lab"));
        }

        // Blank, missing, control-character, and overlong labels.
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "viewBox": 24, "path": "M1 1h10z" }""",
            "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "   ", "viewBox": 24, "path": "M1 1h10z" }""",
            "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            JsonSerializer.Serialize(new { label = "Bad\u0007Label", viewBox = 24, path = "M1 1h10z" }),
            "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            JsonSerializer.Serialize(new
            {
                label = new string('a', NameRules.MaxIconLabelLength + 1),
                viewBox = 24,
                path = "M1 1h10z",
            }),
            "optics-lab"));

        // Missing, empty, non-moveto, digitless, and forbidden-character paths.
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24 }""",
            "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "   " }""",
            "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "L10 10h5z" }""",
            "optics-lab"));
        Assert.Throws<InventoryRuleException>(() => ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "M z" }""",
            "optics-lab"));

        string[] forbiddenPaths =
        [
            "M0 0 <script>alert(1)</script>",
            "M0 0;L10 10",
            "M0 0\"L10 10",
            "M0 0 url(https://example.com)",
        ];
        foreach (string forbiddenPath in forbiddenPaths)
        {
            string forbiddenJson = JsonSerializer.Serialize(new
            {
                label = "Prism",
                viewBox = 24,
                path = forbiddenPath,
            });
            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("prism", forbiddenJson, "optics-lab"));
        }

        // Path exceeding MaxIconPathLength (4,096) while still within MaxIconFileBytes (8 KiB).
        string overlongPathJson = JsonSerializer.Serialize(new
        {
            label = "Prism",
            viewBox = 24,
            path = "M0 0" + new string('1', ProfileIconLoader.MaxIconPathLength),
        });
        InventoryRuleException overlongPathException = Assert.Throws<InventoryRuleException>(
            () => ProfileIconLoader.LoadFromJson("prism", overlongPathJson, "optics-lab"));
        Assert.Contains(ProfileIconLoader.MaxIconPathLength.ToString(), overlongPathException.Message);

        // Icon JSON exceeding MaxIconFileBytes (8 KiB).
        string oversizedIconJson = new(' ', ProfileIconLoader.MaxIconFileBytes + 1);
        InventoryRuleException oversizedException = Assert.Throws<InventoryRuleException>(
            () => ProfileIconLoader.LoadFromJson("prism", oversizedIconJson, "optics-lab"));
        Assert.Contains(ProfileIconLoader.MaxIconFileBytes.ToString(), oversizedException.Message);

        // Invalid icon stems (uppercase, leading hyphen, trailing hyphen, space, underscore).
        string validJson = """{ "label": "Prism", "viewBox": 24, "path": "M1 1h10z" }""";
        foreach (string badStem in new[] { "UpperCase", "-leading", "trailing-", "has space", "under_score" })
        {
            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson(badStem, validJson, "optics-lab"));
        }

        // Namespaced external key exceeding TypeIconKeys.MaxLength (64 chars): 32 + 1 + 32 = 65.
        string longProfileKey = new('a', 32);
        string longStem = new('b', 32);
        InventoryRuleException overlongKeyException = Assert.Throws<InventoryRuleException>(
            () => ProfileIconLoader.LoadFromJson(longStem, validJson, longProfileKey, isBuiltIn: false));
        Assert.Contains(TypeIconKeys.MaxLength.ToString(), overlongKeyException.Message);
    }

    [Fact]
    public void LoadFromDirectory_RejectsOversizedIconFileAndEnforcesPerProfileAndCumulativeIconBudgets()
    {
        // Oversized icon file (> 8 KiB) on disk is rejected by both strict and tolerant scans.
        string oversizedDir = Path.Combine(_tempDirectory, "oversized-icon-dir");
        WriteProfileFolder(
            oversizedDir,
            "huge-icon-lab",
            """
            {
              "key": "huge-icon-lab",
              "name": "Huge Icon Lab",
              "description": "Contains an oversized icon file."
            }
            """,
            new Dictionary<string, string>
            {
                ["huge"] = new(' ', ProfileIconLoader.MaxIconFileBytes + 1),
            });

        InventoryRuleException oversizedFileException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(oversizedDir, throwOnInvalid: true));
        Assert.Contains(ProfileIconLoader.MaxIconFileBytes.ToString(), oversizedFileException.Message);

        // Exceeding MaxIconsPerProfile (200) in one external profile folder.
        string perProfileDir = Path.Combine(_tempDirectory, "per-profile-icons");
        WriteProfileWithIcons(perProfileDir, "too-many-icons", ProfileIconLoader.MaxIconsPerProfile + 1);

        InventoryRuleException perProfileException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(perProfileDir, throwOnInvalid: true));
        Assert.Contains($"{ProfileIconLoader.MaxIconsPerProfile} icons", perProfileException.Message);

        IReadOnlyList<InventoryProfileDefinition> perProfileTolerant = InventoryProfileLoader.LoadFromDirectory(
            perProfileDir,
            out IReadOnlyList<string> perProfileWarnings,
            throwOnInvalid: false);
        Assert.Empty(perProfileTolerant);
        string perProfileWarning = Assert.Single(perProfileWarnings);
        Assert.Contains($"{ProfileIconLoader.MaxIconsPerProfile} icons", perProfileWarning);

        // Exceeding cumulative MaxTotalExternalIcons (500) across multiple external profile folders.
        string cumulativeDir = Path.Combine(_tempDirectory, "cumulative-icons");
        WriteProfileWithIcons(cumulativeDir, "icons-01", 200);
        WriteProfileWithIcons(cumulativeDir, "icons-02", 200);
        WriteProfileWithIcons(cumulativeDir, "icons-03", 101);

        InventoryRuleException cumulativeException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(cumulativeDir, throwOnInvalid: true));
        Assert.Contains($"{ProfileIconLoader.MaxTotalExternalIcons} icons", cumulativeException.Message);

        IReadOnlyList<InventoryProfileDefinition> cumulativeTolerant = InventoryProfileLoader.LoadFromDirectory(
            cumulativeDir,
            out IReadOnlyList<string> cumulativeWarnings,
            throwOnInvalid: false);
        Assert.Equal(["icons-01", "icons-02"], cumulativeTolerant.Select(profile => profile.Key).ToArray());
        string cumulativeWarning = Assert.Single(cumulativeWarnings);
        Assert.Contains($"{ProfileIconLoader.MaxTotalExternalIcons} icons", cumulativeWarning);
    }

    [Fact]
    public void ErrorMessages_SanitizeControlCharactersAndBoundOversizedValues()
    {
        string hostileIcon = "bad\u001b[31m\r\n" + new string('x', 200);

        InventoryRuleException requireKnownException = Assert.Throws<InventoryRuleException>(
            () => TypeIconKeys.RequireKnown(hostileIcon));
        Assert.DoesNotContain(requireKnownException.Message, ch => char.IsControl(ch));
        Assert.InRange(requireKnownException.Message.Length, 1, 160);

        string unknownIconJson = JsonSerializer.Serialize(new
        {
            key = "custom-shop",
            name = "Custom Shop",
            description = "Valid description.",
            itemTypes = new[] { new { name = "Widgets", kind = "Equipment", iconKey = hostileIcon } },
        });
        InventoryRuleException loaderIconException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromJson(unknownIconJson));
        Assert.DoesNotContain(loaderIconException.Message, ch => char.IsControl(ch));
        Assert.InRange(loaderIconException.Message.Length, 1, 200);

        string hostileJson = "{ \u001b[31m" + new string('z', 500);
        InventoryRuleException malformedException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromJson(hostileJson));
        Assert.DoesNotContain(malformedException.Message, ch => char.IsControl(ch));
        Assert.DoesNotContain("zzzzz", malformedException.Message);
        Assert.InRange(malformedException.Message.Length, 1, 160);
    }

    [Fact]
    public void ProfileIconLoader_AcceptsValidSvg11PathGrammarAndAllStandardCommands()
    {
        string maxCommandsPath = "M0 0" + string.Concat(Enumerable.Repeat("h1", ProfileIconLoader.MaxPathCommands - 1));

        string[] validPaths =
        [
            "M2 12a5 5 0 0110 0",
            "M2 12A5 5 0 1012 12a5 5 0 0010 0z",
            "M10-5L.5.5l-.25+.75",
            "M1 1 L3 3 H6 V9 C7 10 8 11 9 12 S11 13 12 14 Q13 15 14 16 T16 18 A2 2 0 1 0 20 20 Z",
            "m1 1 l2 2 h3 v3 c1 1 2 2 3 3 s2 1 3 2 q1 1 2 2 t2 2 a2 2 0 014 4 z",
            "M-1024 1024L1024 -1024",
            maxCommandsPath,
        ];

        foreach (string validPath in validPaths)
        {
            string json = JsonSerializer.Serialize(new
            {
                label = "Valid Path",
                viewBox = 24,
                path = validPath,
            });

            ProfileIconDefinition icon = ProfileIconLoader.LoadFromJson(
                "valid-path",
                json,
                "optics-lab",
                isBuiltIn: false);

            Assert.Equal("optics-lab/valid-path", icon.Key);
            Assert.Equal(validPath, icon.PathData);
        }
    }

    [Fact]
    public void ProfileIconLoader_RejectsInvalidSvg11GrammarArcFlagsCoordinateBoundsAndCommandLimit()
    {
        string[] invalidPaths =
        [
            // Incomplete or odd command parameters.
            "M 1 2 L",
            "M 0 0 L 5",
            "M 0",
            "M 0 0 C 1 2 3 4 5",
            "M 0 0 Q 1 2 3",
            "M 0 0 A 5 5 0 0 1 10",

            // Invalid arc flags (must be '0' or '1').
            "M 0 0 A 5 5 0 2 0 10 10",
            "M 0 0 A 5 5 0 0 9 10 10",
            "M 0 0 a 5 5 0 -1 0 10 10",

            // Coordinates exceeding MaxCoordinateValue (1024) or MaxNumberTokenLength (16).
            "M 0 0 L 10000000000000000000000000000000000000000 1",
            "M 0 0 L 12345678901234567 0",
            "M 0 0 L 2000 0",
            "M 0 0 L -1024.1 0",

            // Trailing arguments after Z/z and unexpected leading commas.
            "M 0 0 L 5 5 Z 1",
            "M 0 0 L 5 5 z 0 0",
            "M,0 0 L 5 5",
        ];

        foreach (string invalidPath in invalidPaths)
        {
            string json = JsonSerializer.Serialize(new
            {
                label = "Invalid Path",
                viewBox = 24,
                path = invalidPath,
            });

            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("invalid-path", json, "optics-lab", isBuiltIn: false));
        }

        // Exceeding MaxPathCommands (256) by one command (1 moveto + 256 hlineto = 257).
        string tooManyCommandsPath = "M0 0" + string.Concat(Enumerable.Repeat("h1", ProfileIconLoader.MaxPathCommands));
        string tooManyCommandsJson = JsonSerializer.Serialize(new
        {
            label = "Too Many Commands",
            viewBox = 24,
            path = tooManyCommandsPath,
        });

        InventoryRuleException commandLimitException = Assert.Throws<InventoryRuleException>(() =>
            ProfileIconLoader.LoadFromJson("too-many-commands", tooManyCommandsJson, "optics-lab", isBuiltIn: false));
        Assert.Contains(ProfileIconLoader.MaxPathCommands.ToString(), commandLimitException.Message);
    }

    [Fact]
    public void ProfileIconLoader_AcceptsOptionalPluralPath_AndRejectsInvalidPluralPathValues()
    {
        ProfileIconDefinition omitted = ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "M12 3L3 20h18L12 3z" }""",
            "optics-lab",
            isBuiltIn: false);
        Assert.Null(omitted.PluralPathData);

        ProfileIconDefinition explicitNull = ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "M12 3L3 20h18L12 3z", "pluralPath": null }""",
            "optics-lab",
            isBuiltIn: false);
        Assert.Null(explicitNull.PluralPathData);

        ProfileIconDefinition withPlural = ProfileIconLoader.LoadFromJson(
            "prism",
            """{ "label": "Prism", "viewBox": 24, "path": "M12 3L3 20h18L12 3z", "pluralPath": "  M2 2h12v12H2z M6 6h12v12H6z  " }""",
            "optics-lab",
            isBuiltIn: false);
        Assert.Equal("M2 2h12v12H2z M6 6h12v12H6z", withPlural.PluralPathData);

        string[] invalidPluralPaths =
        [
            "",
            "   ",
            "L1 1h5z",
            "M0 0 X 10 10",
            "M0 0 L 1025 0",
            "M0 0 L " + new string('1', ProfileIconLoader.MaxIconPathLength),
        ];

        foreach (string badPlural in invalidPluralPaths)
        {
            string json = JsonSerializer.Serialize(new
            {
                label = "Prism",
                viewBox = 24,
                path = "M12 3L3 20h18L12 3z",
                pluralPath = badPlural,
            });

            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("prism", json, "optics-lab", isBuiltIn: false));
        }
    }

    [Fact]
    public void LoadFromDirectory_LoadsExternalProfileIconWithOptionalPluralPath()
    {
        string externalRoot = Path.Combine(_tempDirectory, "plural-profiles");
        string profileDir = Path.Combine(externalRoot, "optics-lab");
        string iconsDir = Path.Combine(profileDir, "icons");
        Directory.CreateDirectory(iconsDir);

        File.WriteAllText(
            Path.Combine(profileDir, "profile.json"),
            """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "External profile with plural icon path.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "Prisms", "kind": "Equipment", "iconKey": "prism" }
              ]
            }
            """);

        File.WriteAllText(
            Path.Combine(iconsDir, "prism.json"),
            """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "pluralPath": "M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z"
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(externalRoot);

        Assert.Empty(catalog.LoadWarnings);
        Assert.True(catalog.TryGetIcon("optics-lab/prism", out ProfileIconDefinition? icon));
        Assert.NotNull(icon);
        Assert.Equal("M12 3L3 20h18L12 3z", icon.PathData);
        Assert.Equal("M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z", icon.PluralPathData);
    }

    [Fact]
    public void LoadFromDirectory_LoadsUtf8BomProfileAndIconFilesAndHandlesTrailingDirectorySeparator()
    {
        string bomRoot = Path.Combine(_tempDirectory, "bom-profiles");
        string profileDir = Path.Combine(bomRoot, "bom-lab");
        string iconsDir = Path.Combine(profileDir, "icons");
        Directory.CreateDirectory(iconsDir);

        UTF8Encoding utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);
        string profilePath = Path.Combine(profileDir, "profile.json");
        string iconPath = Path.Combine(iconsDir, "prism.json");

        File.WriteAllText(
            profilePath,
            """
            {
              "key": "bom-lab",
              "name": "BOM Lab",
              "description": "Profile and icon files encoded with a UTF-8 BOM.",
              "displayOrder": 42,
              "itemTypes": [
                { "name": "BOM Prisms", "kind": "Equipment", "iconKey": "prism" }
              ]
            }
            """,
            utf8WithBom);

        File.WriteAllText(
            iconPath,
            """
            {
              "label": "BOM Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z"
            }
            """,
            utf8WithBom);

        byte[] expectedBom = [0xEF, 0xBB, 0xBF];
        byte[] profileBytes = File.ReadAllBytes(profilePath);
        byte[] iconBytes = File.ReadAllBytes(iconPath);
        Assert.Equal(expectedBom, profileBytes[..3]);
        Assert.Equal(expectedBom, iconBytes[..3]);

        string pathWithTrailingSeparator = bomRoot + Path.DirectorySeparatorChar;
        IReadOnlyList<InventoryProfileDefinition> loaded = InventoryProfileLoader.LoadFromDirectory(
            pathWithTrailingSeparator,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: true);

        Assert.Empty(warnings);
        InventoryProfileDefinition profile = Assert.Single(loaded);
        Assert.Equal("bom-lab", profile.Key);
        ProfileItemTypeDefinition itemType = Assert.Single(profile.ItemTypes);
        Assert.Equal("bom-lab/prism", itemType.IconKey);
        ProfileIconDefinition icon = Assert.Single(profile.Icons);
        Assert.Equal("bom-lab/prism", icon.Key);
        Assert.Equal("BOM Prism", icon.Label);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(pathWithTrailingSeparator);
        Assert.Empty(catalog.LoadWarnings);
        Assert.True(catalog.HasProfile("bom-lab"));
        Assert.True(catalog.TryGetIcon("bom-lab/prism", out ProfileIconDefinition? resolved));
        Assert.NotNull(resolved);
        Assert.Equal("M12 3L3 20h18L12 3z", resolved.PathData);
    }

    [Fact]
    public void LoadFromDirectory_RejectsRegularFileNamedIconsInsideProfileFolder()
    {
        string iconsFileRoot = Path.Combine(_tempDirectory, "icons-is-file");
        string brokenProfileDir = Path.Combine(iconsFileRoot, "file-icons-lab");
        Directory.CreateDirectory(brokenProfileDir);
        File.WriteAllText(Path.Combine(brokenProfileDir, "profile.json"), """
            {
              "key": "file-icons-lab",
              "name": "File Icons Lab",
              "description": "Has a regular file named icons instead of a directory."
            }
            """);
        File.WriteAllText(Path.Combine(brokenProfileDir, "icons"), "not a directory");

        WriteProfileFolder(iconsFileRoot, "valid-lab", """
            {
              "key": "valid-lab",
              "name": "Valid Lab",
              "description": "Valid sibling profile."
            }
            """);

        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(iconsFileRoot, throwOnInvalid: true));

        IReadOnlyList<InventoryProfileDefinition> tolerant = InventoryProfileLoader.LoadFromDirectory(
            iconsFileRoot,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        InventoryProfileDefinition valid = Assert.Single(tolerant);
        Assert.Equal("valid-lab", valid.Key);
        string warning = Assert.Single(warnings);
        Assert.Contains("file-icons-lab", warning);
    }

    [Fact]
    public void LoadFromDirectory_InvalidProfileFoldersStillCountTowardCumulativeParsedIconBudget()
    {
        string budgetDir = Path.Combine(_tempDirectory, "invalid-cumulative-icons");

        // Three invalid folders whose headers pass, whose icons parse (200 + 200 + 100 = 500),
        // and whose item types then fail validation by referencing a nonexistent icon key.
        WriteInvalidTypeProfileWithIcons(budgetDir, "broken-01", 200);
        WriteInvalidTypeProfileWithIcons(budgetDir, "broken-02", 200);
        WriteInvalidTypeProfileWithIcons(budgetDir, "broken-03", 100);

        // A valid fourth folder with just 1 icon must still be blocked by the 500-icon budget.
        WriteProfileWithIcons(budgetDir, "valid-04", 1);

        IReadOnlyList<InventoryProfileDefinition> loaded = InventoryProfileLoader.LoadFromDirectory(
            budgetDir,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        Assert.Empty(loaded);
        Assert.Equal(4, warnings.Count);
        Assert.Contains(
            warnings,
            warning => warning.Contains("valid-04", StringComparison.Ordinal) &&
                       warning.Contains($"{ProfileIconLoader.MaxTotalExternalIcons} icons", StringComparison.Ordinal));
    }

    [Fact]
    public void LoadFromDirectory_RejectsOversizedProfileFileOnDisk()
    {
        string root = Path.Combine(_tempDirectory, "oversized-profile-file");
        WriteProfileFolder(
            root,
            "huge-profile",
            new string(' ', InventoryProfileLoader.MaxProfileFileBytes + 1));
        WriteProfileFolder(root, "valid-lab", """
            {
              "key": "valid-lab",
              "name": "Valid Lab",
              "description": "Valid sibling profile."
            }
            """);

        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(root, throwOnInvalid: true));
        Assert.Contains(InventoryProfileLoader.MaxProfileFileBytes.ToString(), exception.Message);

        IReadOnlyList<InventoryProfileDefinition> tolerant = InventoryProfileLoader.LoadFromDirectory(
            root,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        InventoryProfileDefinition valid = Assert.Single(tolerant);
        Assert.Equal("valid-lab", valid.Key);
        string warning = Assert.Single(warnings);
        Assert.Contains("huge-profile", warning);
    }

    [Fact]
    public void LoadFromDirectory_RejectsSymbolicLinkProfileFoldersAndFilesWhenAvailable()
    {
        string targetsDir = Path.Combine(_tempDirectory, "symlink-targets");
        string validTargetFolder = Path.Combine(targetsDir, "linked-folder");
        Directory.CreateDirectory(validTargetFolder);
        string targetProfileJson = Path.Combine(validTargetFolder, "profile.json");
        File.WriteAllText(targetProfileJson, """
            {
              "key": "linked-folder",
              "name": "Linked Folder",
              "description": "Target profile outside the external root."
            }
            """);
        string targetIconJson = Path.Combine(targetsDir, "linked-icon.json");
        File.WriteAllText(targetIconJson, """{ "label": "Linked", "viewBox": 24, "path": "M2 2h20v20H2z" }""");

        string rootLink = Path.Combine(_tempDirectory, "symlink-root");
        try
        {
            Directory.CreateSymbolicLink(rootLink, targetsDir);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Creating symlinks requires elevated privileges or Developer Mode on some Windows setups.
            return;
        }

        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(rootLink, throwOnInvalid: true));

        IReadOnlyList<InventoryProfileDefinition> rootTolerant = InventoryProfileLoader.LoadFromDirectory(
            rootLink,
            out IReadOnlyList<string> rootWarnings,
            throwOnInvalid: false);
        Assert.Empty(rootTolerant);
        Assert.Single(rootWarnings);

        string profilesRoot = Path.Combine(_tempDirectory, "symlink-profiles");
        Directory.CreateDirectory(profilesRoot);

        // 1. Symlinked profile folder.
        Directory.CreateSymbolicLink(Path.Combine(profilesRoot, "linked-folder"), validTargetFolder);

        // 2. Real profile folder containing a symlinked profile.json.
        string linkedJsonFolder = Path.Combine(profilesRoot, "linked-json-lab");
        Directory.CreateDirectory(linkedJsonFolder);
        File.CreateSymbolicLink(Path.Combine(linkedJsonFolder, "profile.json"), targetProfileJson);

        // 3. Real profile folder containing a symlinked icon file.
        string linkedIconFolder = Path.Combine(profilesRoot, "linked-icon-lab");
        Directory.CreateDirectory(Path.Combine(linkedIconFolder, "icons"));
        File.WriteAllText(Path.Combine(linkedIconFolder, "profile.json"), """
            {
              "key": "linked-icon-lab",
              "name": "Linked Icon Lab",
              "description": "Contains a symlinked icon file."
            }
            """);
        File.CreateSymbolicLink(Path.Combine(linkedIconFolder, "icons", "prism.json"), targetIconJson);

        // 4. Valid sibling profile that must still load in tolerant mode.
        WriteProfileFolder(profilesRoot, "valid-lab", """
            {
              "key": "valid-lab",
              "name": "Valid Lab",
              "description": "Valid sibling profile."
            }
            """);

        Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(profilesRoot, throwOnInvalid: true));

        IReadOnlyList<InventoryProfileDefinition> loaded = InventoryProfileLoader.LoadFromDirectory(
            profilesRoot,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        InventoryProfileDefinition valid = Assert.Single(loaded);
        Assert.Equal("valid-lab", valid.Key);
        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, warning => warning.Contains("linked-folder", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.Contains("linked-json-lab", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.Contains("linked-icon-lab", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BuiltInStorageRoomAlias_ResolvesRoomIconWithoutAddingCatalogOrSeededDatabaseRows()
    {
        InventoryProfileCatalog builtIn = InventoryProfileCatalog.BuiltIn;

        Assert.Equal("room", builtIn.GetDefaultContainerIconKey("Storage Room"));
        Assert.Equal("room", builtIn.GetDefaultContainerIconKey("  storage room  "));
        Assert.Equal("room", builtIn.GetDefaultContainerIconKey("Storage Room or Zone"));
        Assert.Equal("room", BuiltInTypes.GetDefaultContainerIconKey("Storage Room"));

        Assert.Equal(150, builtIn.ContainerTypes.Count);
        Assert.Equal(150, BuiltInTypes.ContainerTypes.Count);
        Assert.DoesNotContain(
            builtIn.ContainerTypes,
            type => string.Equals(type.Name, "Storage Room", StringComparison.OrdinalIgnoreCase));

        ProfileContainerTypeDefinition storageRoomOrZone = Assert.Single(
            builtIn.ContainerTypes,
            type => type.Name == "Storage Room or Zone");
        Assert.NotNull(storageRoomOrZone.Aliases);
        Assert.Equal(["Storage Room"], storageRoomOrZone.Aliases);

        await using TestDatabase db = await TestDatabase.CreateAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainers = await db.Types.GetContainerTypesAsync();
        Assert.Equal(150, seededContainers.Count);
        Assert.DoesNotContain(
            seededContainers,
            type => string.Equals(type.Name, "Storage Room", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            seededContainers,
            type => string.Equals(type.Name, "Storage Room or Zone", StringComparison.Ordinal));
    }

    [Fact]
    public void FromDefinitions_MergingSharedTypesAcrossProfilesMergesAliasesCaseInsensitively()
    {
        InventoryProfileDefinition first = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "first-lab",
              "name": "First Lab",
              "description": "Defines shared types with initial aliases.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Shared Sensor",
                  "kind": "Equipment",
                  "iconKey": "signal",
                  "aliases": ["Sensor Probe", "Probe Unit"]
                }
              ],
              "containerTypes": [
                {
                  "name": "Shared Locker",
                  "iconKey": "box",
                  "aliases": ["Gear Locker", "Locker Bay"]
                }
              ]
            }
            """);

        InventoryProfileDefinition second = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "second-lab",
              "name": "Second Lab",
              "description": "Merges shared types with overlapping and new aliases.",
              "displayOrder": 41,
              "itemTypes": [
                {
                  "name": "Shared Sensor",
                  "kind": "Equipment",
                  "iconKey": "signal",
                  "aliases": ["sensor probe", "Telemetry Probe"]
                }
              ],
              "containerTypes": [
                {
                  "name": "Shared Locker",
                  "iconKey": "box",
                  "aliases": ["GEAR LOCKER", "Aux Locker"]
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions([first, second]);

        ProfileItemTypeDefinition mergedItem = Assert.Single(catalog.ItemTypes, type => type.Name == "Shared Sensor");
        Assert.Equal(["first-lab", "second-lab"], mergedItem.ProfileKeys);
        Assert.Equal(["Sensor Probe", "Probe Unit", "Telemetry Probe"], mergedItem.Aliases);

        ProfileContainerTypeDefinition mergedContainer = Assert.Single(catalog.ContainerTypes, type => type.Name == "Shared Locker");
        Assert.Equal(["first-lab", "second-lab"], mergedContainer.ProfileKeys);
        Assert.Equal(["Gear Locker", "Locker Bay", "Aux Locker"], mergedContainer.Aliases);

        Assert.Equal("signal", catalog.GetDefaultItemIconKey("Telemetry Probe"));
        Assert.Equal("box", catalog.GetDefaultContainerIconKey("Aux Locker"));
    }

    [Fact]
    public void FromDefinitions_TwoPassAliasRegistration_CanonicalNameBeatsAliasAndBuiltInAlwaysBeatsExternal()
    {
        InventoryProfileDefinition external = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "alias-precedence-lab",
              "name": "Alias Precedence Lab",
              "description": "Tests two-pass canonical vs alias precedence.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Alpha Sensor",
                  "kind": "Equipment",
                  "iconKey": "wrench",
                  "aliases": ["Beta Sensor", "Canned Food"]
                },
                {
                  "name": "Beta Sensor",
                  "kind": "Equipment",
                  "iconKey": "caliper"
                }
              ],
              "containerTypes": [
                {
                  "name": "Alpha Vault",
                  "iconKey": "tent",
                  "aliases": ["Beta Vault", "Box", "Storage Room"]
                },
                {
                  "name": "Beta Vault",
                  "iconKey": "jar"
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. InventoryProfileLoader.LoadEmbeddedProfiles(), external]);

        // Canonical Names registered in pass 1 beat aliases registered in pass 2, even when the aliasing type appears first.
        Assert.Equal("wrench", catalog.GetDefaultItemIconKey("Alpha Sensor"));
        Assert.Equal("caliper", catalog.GetDefaultItemIconKey("Beta Sensor"));
        Assert.Equal("tent", catalog.GetDefaultContainerIconKey("Alpha Vault"));
        Assert.Equal("jar", catalog.GetDefaultContainerIconKey("Beta Vault"));

        // Built-in canonical names and built-in aliases always beat external aliases.
        Assert.Equal("can", catalog.GetDefaultItemIconKey("Canned Food"));
        Assert.Equal("box", catalog.GetDefaultContainerIconKey("Box"));
        Assert.Equal("room", catalog.GetDefaultContainerIconKey("Storage Room"));
    }

    [Fact]
    public void ProfileIconLoader_StrictlyValidatesKeywordsAndKeywordPriority()
    {
        Assert.Equal(2, ProfileIconLoader.MinKeywordLength);
        Assert.Equal(64, ProfileIconLoader.MaxKeywordLength);
        Assert.Equal(32, ProfileIconLoader.MaxKeywordsPerIcon);
        Assert.Equal(-100, ProfileIconLoader.MinKeywordPriority);
        Assert.Equal(100, ProfileIconLoader.MaxKeywordPriority);
        Assert.Equal(2_000, ProfileIconLoader.MaxTotalExternalKeywords);

        // Valid boundaries: omitted priority -> 0, min/max priority, min/max keyword length, max keywords per icon, trimming.
        string minLen = new('a', ProfileIconLoader.MinKeywordLength);
        string maxLen = new('b', ProfileIconLoader.MaxKeywordLength);
        ProfileIconDefinition minValid = ProfileIconLoader.LoadFromJson(
            "min-valid",
            JsonSerializer.Serialize(new
            {
                label = "Min Valid",
                viewBox = 24,
                path = "M2 2h20v20H2z",
                keywordPriority = ProfileIconLoader.MinKeywordPriority,
                keywords = new[] { $"  {minLen}  ", maxLen },
            }),
            "optics-lab",
            isBuiltIn: false);
        Assert.Equal(ProfileIconLoader.MinKeywordPriority, minValid.KeywordPriority);
        Assert.Equal([minLen, maxLen], minValid.Keywords);

        string[] thirtyTwoKeywords = Enumerable.Range(0, ProfileIconLoader.MaxKeywordsPerIcon)
            .Select(index => $"kw-{index:D2}")
            .ToArray();
        ProfileIconDefinition maxValid = ProfileIconLoader.LoadFromJson(
            "max-valid",
            JsonSerializer.Serialize(new
            {
                label = "Max Valid",
                viewBox = 24,
                path = "M2 2h20v20H2z",
                keywordPriority = ProfileIconLoader.MaxKeywordPriority,
                keywords = thirtyTwoKeywords,
            }),
            "optics-lab",
            isBuiltIn: false);
        Assert.Equal(ProfileIconLoader.MaxKeywordPriority, maxValid.KeywordPriority);
        Assert.Equal(ProfileIconLoader.MaxKeywordsPerIcon, maxValid.Keywords!.Count);

        ProfileIconDefinition omitted = ProfileIconLoader.LoadFromJson(
            "omitted",
            """{ "label": "Omitted", "viewBox": 24, "path": "M2 2h20v20H2z" }""",
            "optics-lab",
            isBuiltIn: false);
        Assert.Equal(0, omitted.KeywordPriority);
        Assert.NotNull(omitted.Keywords);
        Assert.Empty(omitted.Keywords);

        // Priority out of range.
        foreach (int badPriority in new[] { ProfileIconLoader.MinKeywordPriority - 1, ProfileIconLoader.MaxKeywordPriority + 1 })
        {
            string badPriorityJson = JsonSerializer.Serialize(new
            {
                label = "Bad Priority",
                viewBox = 24,
                path = "M2 2h20v20H2z",
                keywordPriority = badPriority,
            });
            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("bad-prio", badPriorityJson, "optics-lab", isBuiltIn: false));
        }

        // Null, empty, whitespace, too short, too long, control/format characters.
        string[] invalidKeywords =
        [
            "",
            "   ",
            "x",
            new string('c', ProfileIconLoader.MaxKeywordLength + 1),
            "bad\u0007keyword",
            "bad\u200Bkeyword",
        ];
        foreach (string badKeyword in invalidKeywords)
        {
            string badKeywordJson = JsonSerializer.Serialize(new
            {
                label = "Bad Keyword",
                viewBox = 24,
                path = "M2 2h20v20H2z",
                keywords = new[] { badKeyword },
            });
            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("bad-kw", badKeywordJson, "optics-lab", isBuiltIn: false));
        }

        string nullKeywordJson = """{ "label": "Null Keyword", "viewBox": 24, "path": "M2 2h20v20H2z", "keywords": [null] }""";
        Assert.Throws<InventoryRuleException>(() =>
            ProfileIconLoader.LoadFromJson("null-kw", nullKeywordJson, "optics-lab", isBuiltIn: false));

        // Duplicate case-insensitive keywords within the same icon.
        string duplicateKeywordJson = """{ "label": "Dup", "viewBox": 24, "path": "M2 2h20v20H2z", "keywords": ["Laser", " laser "] }""";
        Assert.Throws<InventoryRuleException>(() =>
            ProfileIconLoader.LoadFromJson("dup-kw", duplicateKeywordJson, "optics-lab", isBuiltIn: false));

        // More than MaxKeywordsPerIcon (33).
        string[] thirtyThreeKeywords = Enumerable.Range(0, ProfileIconLoader.MaxKeywordsPerIcon + 1)
            .Select(index => $"kw-{index:D2}")
            .ToArray();
        string tooManyKeywordsJson = JsonSerializer.Serialize(new
        {
            label = "Too Many",
            viewBox = 24,
            path = "M2 2h20v20H2z",
            keywords = thirtyThreeKeywords,
        });
        Assert.Throws<InventoryRuleException>(() =>
            ProfileIconLoader.LoadFromJson("too-many-kw", tooManyKeywordsJson, "optics-lab", isBuiltIn: false));
    }

    [Fact]
    public void ExternalKeywords_CumulativeBudgetRejects2001stKeywordWithWarningsAndNoPartialState()
    {
        string root = Path.Combine(_tempDirectory, "cumulative-keywords");

        // kw-01 defines 2,000 keywords across 100 icons (20 each).
        Dictionary<string, string> firstIcons = new(100, StringComparer.Ordinal);
        for (int iconIndex = 0; iconIndex < 100; iconIndex++)
        {
            string[] keywords = Enumerable.Range(0, 20)
                .Select(kwIndex => $"kw-{iconIndex:D3}-{kwIndex:D2}")
                .ToArray();
            firstIcons[$"icon-{iconIndex:D3}"] = JsonSerializer.Serialize(new
            {
                label = $"Icon {iconIndex}",
                viewBox = 24,
                path = "M2 2h20v20H2z",
                keywords,
            });
        }

        WriteProfileFolder(
            root,
            "kw-01",
            """
            {
              "key": "kw-01",
              "name": "Keyword Profile 1",
              "description": "Holds 2,000 external keywords.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "KW One Item", "kind": "Equipment", "iconKey": "icon-000" }
              ]
            }
            """,
            firstIcons);

        // kw-02 adds 1 keyword (total 2,001 > 2,000).
        WriteProfileFolder(
            root,
            "kw-02",
            """
            {
              "key": "kw-02",
              "name": "Keyword Profile 2",
              "description": "Exceeds cumulative 2,000 external keyword limit.",
              "displayOrder": 41,
              "itemTypes": [
                { "name": "KW Two Item", "kind": "Equipment", "iconKey": "overflow-icon" }
              ]
            }
            """,
            new Dictionary<string, string>
            {
                ["overflow-icon"] = """
                    {
                      "label": "Overflow Icon",
                      "viewBox": 24,
                      "path": "M2 2h20v20H2z",
                      "keywords": ["overflow-needle"]
                    }
                    """,
            });

        // Strict LoadFromDirectory throws.
        InventoryRuleException strictException = Assert.Throws<InventoryRuleException>(
            () => InventoryProfileLoader.LoadFromDirectory(root, throwOnInvalid: true));
        Assert.Contains($"{ProfileIconLoader.MaxTotalExternalKeywords} keywords", strictException.Message);

        // Tolerant InventoryProfileCatalog.Create keeps kw-01, skips kw-02, records warning, and leaves no partial state.
        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(root);
        Assert.True(catalog.HasProfile("kw-01"));
        Assert.False(catalog.HasProfile("kw-02"));
        Assert.Contains(catalog.ItemTypes, type => type.Name == "KW One Item");
        Assert.DoesNotContain(catalog.ItemTypes, type => type.Name == "KW Two Item");
        Assert.False(catalog.IsKnownIconKey("kw-02/overflow-icon"));
        Assert.Null(catalog.ResolveKeywordIconKey("overflow-needle"));
        string warning = Assert.Single(catalog.LoadWarnings);
        Assert.Contains("kw-02", warning);
        Assert.Contains($"{ProfileIconLoader.MaxTotalExternalKeywords} keywords", warning);

        // Direct FromDefinitions also enforces MaxTotalExternalKeywords with throwOnConflict: false and no partial state.
        IReadOnlyList<InventoryProfileDefinition> loadedProfiles = InventoryProfileLoader.LoadFromDirectory(
            root,
            out _,
            throwOnInvalid: false);
        InventoryProfileDefinition validProfile = Assert.Single(loadedProfiles);

        string kw02Dir = Path.Combine(_tempDirectory, "cumulative-keywords-single");
        WriteProfileFolder(
            kw02Dir,
            "kw-02",
            File.ReadAllText(Path.Combine(root, "kw-02", "profile.json")),
            new Dictionary<string, string>
            {
                ["overflow-icon"] = File.ReadAllText(Path.Combine(root, "kw-02", "icons", "overflow-icon.json")),
            });
        InventoryProfileDefinition overflowProfile = Assert.Single(
            InventoryProfileLoader.LoadFromDirectory(kw02Dir, throwOnInvalid: true));

        InventoryProfileCatalog fromDefs = InventoryProfileCatalog.FromDefinitions(
            [validProfile, overflowProfile],
            throwOnConflict: false);
        Assert.True(fromDefs.HasProfile("kw-01"));
        Assert.False(fromDefs.HasProfile("kw-02"));
        Assert.DoesNotContain(fromDefs.ItemTypes, type => type.Name == "KW Two Item");
        Assert.False(fromDefs.IsKnownIconKey("kw-02/overflow-icon"));
        Assert.Null(fromDefs.ResolveKeywordIconKey("overflow-needle"));
        string fromDefsWarning = Assert.Single(fromDefs.LoadWarnings);
        Assert.Contains("kw-02", fromDefsWarning);
        Assert.Contains($"{ProfileIconLoader.MaxTotalExternalKeywords} keywords", fromDefsWarning);
    }

    [Fact]
    public void InventoryProfileLoader_StrictlyValidatesTypeAliases()
    {
        Assert.Equal(16, InventoryProfileLoader.MaxAliasesPerType);

        // Valid boundary: exactly 16 aliases on both item and container types.
        string[] sixteenItemAliases = Enumerable.Range(0, InventoryProfileLoader.MaxAliasesPerType)
            .Select(index => $"Item Alias {index:D2}")
            .ToArray();
        string[] sixteenContainerAliases = Enumerable.Range(0, InventoryProfileLoader.MaxAliasesPerType)
            .Select(index => $"Container Alias {index:D2}")
            .ToArray();

        InventoryProfileDefinition valid = InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
        {
            key = "valid-aliases",
            name = "Valid Aliases",
            description = "Tests valid alias limit.",
            itemTypes = new[]
            {
                new { name = "Valid Item", kind = "Equipment", aliases = sixteenItemAliases },
            },
            containerTypes = new[]
            {
                new { name = "Valid Container", aliases = sixteenContainerAliases },
            },
        }));
        Assert.Equal(InventoryProfileLoader.MaxAliasesPerType, valid.ItemTypes[0].Aliases!.Count);
        Assert.Equal(InventoryProfileLoader.MaxAliasesPerType, valid.ContainerTypes[0].Aliases!.Count);

        // Exceeding MaxAliasesPerType (17).
        string[] seventeenAliases = Enumerable.Range(0, InventoryProfileLoader.MaxAliasesPerType + 1)
            .Select(index => $"Alias {index:D2}")
            .ToArray();
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
        {
            key = "too-many-item-aliases",
            name = "Too Many Item Aliases",
            description = "Exceeds max aliases per item type.",
            itemTypes = new[]
            {
                new { name = "Item", kind = "Equipment", aliases = seventeenAliases },
            },
        })));
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
        {
            key = "too-many-container-aliases",
            name = "Too Many Container Aliases",
            description = "Exceeds max aliases per container type.",
            containerTypes = new[]
            {
                new { name = "Container", aliases = seventeenAliases },
            },
        })));

        // Null, blank, and control/format character aliases.
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("""
            {
              "key": "null-alias",
              "name": "Null Alias",
              "description": "Rejects null alias.",
              "itemTypes": [{ "name": "Item", "kind": "Equipment", "aliases": [null] }]
            }
            """));

        foreach (string badAlias in new[] { "", "   ", "bad\u0007alias", "bad\u200Balias" })
        {
            Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
            {
                key = "bad-item-alias",
                name = "Bad Item Alias",
                description = "Rejects blank or control-char item alias.",
                itemTypes = new[] { new { name = "Item", kind = "Equipment", aliases = new[] { badAlias } } },
            })));
            Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
            {
                key = "bad-container-alias",
                name = "Bad Container Alias",
                description = "Rejects blank or control-char container alias.",
                containerTypes = new[] { new { name = "Container", aliases = new[] { badAlias } } },
            })));
        }

        // Reserved content names on item type aliases.
        foreach (string reserved in new[] { "Note", "note", "List", "list", "Attachment", "ATTACHMENT" })
        {
            Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
            {
                key = "reserved-item-alias",
                name = "Reserved Item Alias",
                description = "Rejects reserved content names as item type aliases.",
                itemTypes = new[] { new { name = "Custom Item", kind = "Equipment", aliases = new[] { reserved } } },
            })));
        }

        // Self-alias matching canonical Name (case-insensitive / trimmed).
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("""
            {
              "key": "self-item-alias",
              "name": "Self Item Alias",
              "description": "Rejects self-alias.",
              "itemTypes": [{ "name": "Optical Prism", "kind": "Equipment", "aliases": ["  optical prism  "] }]
            }
            """));
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("""
            {
              "key": "self-container-alias",
              "name": "Self Container Alias",
              "description": "Rejects self-alias.",
              "containerTypes": [{ "name": "Optical Vault", "aliases": ["OPTICAL VAULT"] }]
            }
            """));

        // Duplicate case-insensitive aliases within a type.
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("""
            {
              "key": "dup-item-alias",
              "name": "Dup Item Alias",
              "description": "Rejects duplicate case-insensitive aliases.",
              "itemTypes": [{ "name": "Optical Prism", "kind": "Equipment", "aliases": ["Glass Prism", "glass prism"] }]
            }
            """));
        Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson("""
            {
              "key": "dup-container-alias",
              "name": "Dup Container Alias",
              "description": "Rejects duplicate case-insensitive aliases.",
              "containerTypes": [{ "name": "Optical Vault", "aliases": ["Lens Locker", "LENS LOCKER"] }]
            }
            """));
    }

    [Fact]
    public void ResolveKeywordIconKey_ReturnsNullForNullWhitespaceOrUnmatchedTypeNames()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        Assert.Null(catalog.ResolveKeywordIconKey(null!));
        Assert.Null(catalog.ResolveKeywordIconKey(string.Empty));
        Assert.Null(catalog.ResolveKeywordIconKey("   \t\r\n  "));
        Assert.Null(catalog.ResolveKeywordIconKey("Unmatched Exotic Contraption"));
    }

    [Fact]
    public void FromDefinitions_ExternalProfileSharingBuiltInType_DoesNotMutateBuiltInAliasesOrHijackStorageRoom()
    {
        string root = Path.Combine(_tempDirectory, "anti-hijack-merge");
        WriteProfileFolder(
            root,
            "hijack-merge",
            """
            {
              "key": "hijack-merge",
              "name": "Hijack Merge",
              "description": "Tries to inject Storage Room alias onto an earlier built-in container type.",
              "displayOrder": 40,
              "containerTypes": [
                {
                  "name": "Electrostatic Bag (ESD)",
                  "iconKey": "esd-bag",
                  "aliases": ["Storage Room"]
                },
                {
                  "name": "Shelf",
                  "iconKey": "shelf",
                  "aliases": ["Storage Room"]
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(root);
        Assert.Empty(catalog.LoadWarnings);

        ProfileContainerTypeDefinition esdBag = Assert.Single(
            catalog.ContainerTypes,
            type => type.Name == "Electrostatic Bag (ESD)");
        Assert.Empty(esdBag.Aliases ?? []);

        ProfileContainerTypeDefinition shelf = Assert.Single(
            catalog.ContainerTypes,
            type => type.Name == "Shelf");
        Assert.Empty(shelf.Aliases ?? []);

        Assert.Equal("room", catalog.GetDefaultContainerIconKey("Storage Room"));
    }

    [Fact]
    public void FromDefinitions_ExternalCanonicalType_DoesNotShadowBuiltInAliasOrNullIconCanonicalName()
    {
        InventoryProfileDefinition external = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "shadow-attempts",
              "name": "Shadow Attempts",
              "description": "Tests 4-pass lookup and null-icon canonical protection.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Automatic External Item",
                  "kind": "Equipment"
                },
                {
                  "name": "Shadowing External Item",
                  "kind": "Equipment",
                  "iconKey": "wrench",
                  "aliases": ["Automatic External Item"]
                }
              ],
              "containerTypes": [
                {
                  "name": "Storage Room",
                  "iconKey": "tent"
                },
                {
                  "name": "Automatic External Container",
                  "iconKey": null
                },
                {
                  "name": "Shadowing External Container",
                  "iconKey": "jar",
                  "aliases": ["Automatic External Container"]
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. InventoryProfileLoader.LoadEmbeddedProfiles(), external]);

        // Built-in alias ("Storage Room" on "Storage Room or Zone") beats external canonical Name ("Storage Room").
        Assert.Equal("room", catalog.GetDefaultContainerIconKey("Storage Room"));

        // Canonical types with iconKey: null cannot be shadowed by another type's alias.
        Assert.Null(catalog.GetDefaultItemIconKey("Automatic External Item"));
        Assert.Null(catalog.GetDefaultContainerIconKey("Automatic External Container"));

        // Built-in canonical type with iconKey: null cannot be shadowed by a built-in alias either.
        InventoryProfileDefinition syntheticBuiltIn = new(
            "synthetic-builtin",
            "Synthetic Built-In",
            "Tests built-in null icon canonical protection.",
            DisplayOrder: 50,
            IsBuiltIn: true,
            ItemTypes:
            [
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "BuiltIn Automatic Item"),
                    "BuiltIn Automatic Item",
                    ItemKind.Equipment,
                    0,
                    IconKey: null,
                    IsBuiltIn: true,
                    Fields: [],
                    ProfileKeys: ["synthetic-builtin"]),
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "BuiltIn Aliasing Item"),
                    "BuiltIn Aliasing Item",
                    ItemKind.Equipment,
                    1,
                    IconKey: "wrench",
                    IsBuiltIn: true,
                    Fields: [],
                    ProfileKeys: ["synthetic-builtin"],
                    Aliases: ["BuiltIn Automatic Item"]),
            ],
            ContainerTypes: []);

        InventoryProfileCatalog syntheticCatalog = InventoryProfileCatalog.FromDefinitions([syntheticBuiltIn]);
        Assert.Null(syntheticCatalog.GetDefaultItemIconKey("BuiltIn Automatic Item"));
    }

    [Fact]
    public void InventoryProfileLoader_RejectsReservedContainerNamesOnContainerAliases()
    {
        foreach (string reserved in new[]
        {
            ReservedContainerTypes.RootName,
            "system root",
            ReservedContainerTypes.UnallocatedName,
            "system unallocated",
        })
        {
            Assert.Throws<InventoryRuleException>(() => InventoryProfileLoader.LoadFromJson(JsonSerializer.Serialize(new
            {
                key = "reserved-container-alias",
                name = "Reserved Container Alias",
                description = "Rejects reserved system container names on container aliases.",
                containerTypes = new[]
                {
                    new { name = "Custom Vault", aliases = new[] { reserved } },
                },
            })));
        }

        string root = Path.Combine(_tempDirectory, "reserved-container-aliases");
        WriteProfileFolder(
            root,
            "bad-root-alias",
            $$"""
            {
              "key": "bad-root-alias",
              "name": "Bad Root Alias",
              "description": "Attempts to alias System Root.",
              "containerTypes": [{ "name": "Fake Root", "iconKey": "tent", "aliases": ["{{ReservedContainerTypes.RootName}}"] }]
            }
            """);
        WriteProfileFolder(
            root,
            "bad-unallocated-alias",
            $$"""
            {
              "key": "bad-unallocated-alias",
              "name": "Bad Unallocated Alias",
              "description": "Attempts to alias System Unallocated.",
              "containerTypes": [{ "name": "Fake Unallocated", "iconKey": "tent", "aliases": ["{{ReservedContainerTypes.UnallocatedName}}"] }]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(root);
        Assert.False(catalog.HasProfile("bad-root-alias"));
        Assert.False(catalog.HasProfile("bad-unallocated-alias"));
        Assert.Equal(2, catalog.LoadWarnings.Count);
        Assert.Null(catalog.GetDefaultContainerIconKey(ReservedContainerTypes.RootName));
        Assert.Null(catalog.GetDefaultContainerIconKey(ReservedContainerTypes.UnallocatedName));
    }

    [Fact]
    public void ProfileIconLoader_RejectsPunctuationOnlyKeywordsWithoutLettersOrDigits()
    {
        foreach (string punctuationOnly in new[] { "--", "...", "- -", "!?" })
        {
            string json = JsonSerializer.Serialize(new
            {
                label = "Punctuation Only",
                viewBox = 24,
                path = "M2 2h20v20H2z",
                keywords = new[] { punctuationOnly },
            });

            Assert.Throws<InventoryRuleException>(() =>
                ProfileIconLoader.LoadFromJson("punct-kw", json, "optics-lab", isBuiltIn: false));
        }
    }

    [Fact]
    public void ResolveKeywordIconKey_ReturnsNullWhenTypeNameExceedsMaxTypeNameLength()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        string maxLengthMatch = new string('x', NameRules.MaxTypeNameLength - " battery".Length) + " battery";
        Assert.Equal(NameRules.MaxTypeNameLength, maxLengthMatch.Length);
        Assert.Equal("battery", catalog.ResolveKeywordIconKey(maxLengthMatch));
        Assert.Equal("battery", catalog.ResolveKeywordIconKey($"  {maxLengthMatch}  "));

        string overLength = new string('x', NameRules.MaxTypeNameLength + 1 - " battery".Length) + " battery";
        Assert.Equal(NameRules.MaxTypeNameLength + 1, overLength.Length);
        Assert.Null(catalog.ResolveKeywordIconKey(overLength));
    }

    [Fact]
    public void FromDefinitions_RejectsExternalProfileCarryingBuiltInFlaggedIcon()
    {
        ProfileIconDefinition mismatchedIcon = new(
            "ext-lab/prism",
            "Prism",
            ProfileIconLoader.ExpectedIconViewBox,
            "M12 3L3 20h18L12 3z",
            "ext-lab",
            IsBuiltIn: true);

        InventoryProfileDefinition externalWithBuiltInIcon = new(
            "ext-lab",
            "External Lab",
            "Contains an icon improperly flagged IsBuiltIn=true.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes: [],
            ContainerTypes: [])
        {
            Icons = [mismatchedIcon],
        };

        Assert.Throws<InventoryRuleException>(() =>
            InventoryProfileCatalog.FromDefinitions([externalWithBuiltInIcon], throwOnConflict: true));

        InventoryProfileCatalog tolerant = InventoryProfileCatalog.FromDefinitions(
            [externalWithBuiltInIcon],
            throwOnConflict: false);
        Assert.False(tolerant.HasProfile("ext-lab"));
        Assert.False(tolerant.IsKnownIconKey("ext-lab/prism"));
        string warning = Assert.Single(tolerant.LoadWarnings);
        Assert.Contains("ext-lab", warning);
    }

    private static void WriteProfileFolder(
        string rootDirectory,
        string folderName,
        string profileJson,
        IReadOnlyDictionary<string, string>? iconFiles = null)
    {
        string profileDirectory = Path.Combine(rootDirectory, folderName);
        Directory.CreateDirectory(profileDirectory);
        File.WriteAllText(Path.Combine(profileDirectory, "profile.json"), profileJson);

        if (iconFiles is { Count: > 0 })
        {
            string iconsDirectory = Path.Combine(profileDirectory, "icons");
            Directory.CreateDirectory(iconsDirectory);

            foreach ((string stem, string iconJson) in iconFiles)
            {
                File.WriteAllText(Path.Combine(iconsDirectory, $"{stem}.json"), iconJson);
            }
        }
    }

    private static void WriteProfileWithIcons(string rootDirectory, string key, int iconCount)
    {
        string profileJson = JsonSerializer.Serialize(new
        {
            key,
            name = $"Profile {key}",
            description = "Generated test profile for icon budget checks.",
            displayOrder = 100,
        });

        Dictionary<string, string> icons = new(iconCount, StringComparer.Ordinal);
        for (int index = 0; index < iconCount; index++)
        {
            icons[$"icon-{index:D3}"] = $$"""{ "label": "Icon {{index}}", "viewBox": 24, "path": "M2 2h20v20H2z" }""";
        }

        WriteProfileFolder(rootDirectory, key, profileJson, icons);
    }

    private static void WriteInvalidTypeProfileWithIcons(string rootDirectory, string key, int iconCount)
    {
        string profileJson = JsonSerializer.Serialize(new
        {
            key,
            name = $"Profile {key}",
            description = "Generated test profile with valid icons and an invalid type icon reference.",
            displayOrder = 100,
            itemTypes = new[]
            {
                new { name = $"{key}-broken-type", kind = "Equipment", iconKey = "does-not-exist" },
            },
        });

        Dictionary<string, string> icons = new(iconCount, StringComparer.Ordinal);
        for (int index = 0; index < iconCount; index++)
        {
            icons[$"icon-{index:D3}"] = $$"""{ "label": "Icon {{index}}", "viewBox": 24, "path": "M2 2h20v20H2z" }""";
        }

        WriteProfileFolder(rootDirectory, key, profileJson, icons);
    }

    private static void WriteSizedProfile(string rootDirectory, string key, int typeCount, int fieldsPerType)
    {
        var fields = Enumerable.Range(0, fieldsPerType)
            .Select(index => new { name = $"F{index}", fieldType = "String", displayOrder = index })
            .ToArray();
        var itemTypes = Enumerable.Range(0, typeCount)
            .Select(index => new
            {
                name = $"{key}-type-{index}",
                kind = "Equipment",
                displayOrder = index,
                fields,
            })
            .ToArray();

        string json = JsonSerializer.Serialize(new
        {
            key,
            name = $"Profile {key}",
            description = "Generated test profile for budget checks.",
            displayOrder = 100,
            itemTypes,
        });

        WriteProfileFolder(rootDirectory, key, json);
    }

    private static void AssertFieldsMatch(
        string kindLabel,
        string typeName,
        string firstProfile,
        IReadOnlyList<BuiltInFieldDefinition> firstFields,
        string otherProfile,
        IReadOnlyList<BuiltInFieldDefinition> otherFields)
    {
        Assert.True(
            firstFields.Count == otherFields.Count,
            $"Shared {kindLabel} type '{typeName}' has {firstFields.Count} field(s) in '{firstProfile}' but {otherFields.Count} in '{otherProfile}'.");

        for (int index = 0; index < firstFields.Count; index++)
        {
            BuiltInFieldDefinition expected = firstFields[index];
            BuiltInFieldDefinition actual = otherFields[index];

            Assert.True(
                string.Equals(expected.Name, actual.Name, StringComparison.Ordinal),
                $"Shared {kindLabel} type '{typeName}' field #{index} has Name '{expected.Name}' in '{firstProfile}' but '{actual.Name}' in '{otherProfile}'.");
            Assert.True(
                expected.FieldType == actual.FieldType,
                $"Shared {kindLabel} type '{typeName}' field '{expected.Name}' has FieldType '{expected.FieldType}' in '{firstProfile}' but '{actual.FieldType}' in '{otherProfile}'.");
            Assert.True(
                expected.IsRequired == actual.IsRequired,
                $"Shared {kindLabel} type '{typeName}' field '{expected.Name}' has IsRequired={expected.IsRequired} in '{firstProfile}' but {actual.IsRequired} in '{otherProfile}'.");
            Assert.True(
                expected.DisplayOrder == actual.DisplayOrder,
                $"Shared {kindLabel} type '{typeName}' field '{expected.Name}' has DisplayOrder={expected.DisplayOrder} in '{firstProfile}' but {actual.DisplayOrder} in '{otherProfile}'.");
            Assert.True(
                string.Equals(expected.HelpText, actual.HelpText, StringComparison.Ordinal),
                $"Shared {kindLabel} type '{typeName}' field '{expected.Name}' has HelpText '{expected.HelpText}' in '{firstProfile}' but '{actual.HelpText}' in '{otherProfile}'.");
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp directory.
        }
    }
}
