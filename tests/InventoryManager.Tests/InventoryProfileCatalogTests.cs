using System.Text;
using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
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
    public void BuiltInCatalog_LoadsAllSixteenProfilesInDisplayOrderWithDescriptionsAndTypes()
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
                "emergency-preparation",
            ],
            catalog.Profiles.Select(profile => profile.Key).ToArray());

        Assert.Equal(
            [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
            catalog.Profiles.Select(profile => profile.DisplayOrder).ToArray());
        Assert.Equal(214, catalog.ItemTypes.Count);
        Assert.Equal(122, catalog.ContainerTypes.Count);
        Assert.Equal(217, BuiltInTypes.ItemTypes.Count);
        Assert.Equal(122, BuiltInTypes.ContainerTypes.Count);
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

        ProfileContainerTypeDefinition box = Assert.Single(catalog.ContainerTypes, type => type.Name == "Box");
        Assert.Contains("emergency-preparation", box.ProfileKeys);
        Assert.Contains("electronics-workshop", box.ProfileKeys);
        Assert.Contains("plumbers-storeroom", box.ProfileKeys);
        Assert.Contains("painters-decorators", box.ProfileKeys);
        Assert.Contains("horticulture-landscaping", box.ProfileKeys);
        Assert.Contains("pest-control", box.ProfileKeys);
        Assert.Contains("videography-photography", box.ProfileKeys);
        Assert.Contains("product-reviewers", box.ProfileKeys);

        ProfileContainerTypeDefinition shelf = Assert.Single(catalog.ContainerTypes, type => type.Name == "Shelf");
        Assert.Contains("emergency-preparation", shelf.ProfileKeys);
        Assert.Contains("electricians-storeroom", shelf.ProfileKeys);
        Assert.Contains("metalworking-fabrication", shelf.ProfileKeys);
        Assert.Contains("builders-construction", shelf.ProfileKeys);
        Assert.Contains("machinists-precision-engineering", shelf.ProfileKeys);
        Assert.Contains("pest-control", shelf.ProfileKeys);
        Assert.Contains("videography-photography", shelf.ProfileKeys);
        Assert.Contains("product-reviewers", shelf.ProfileKeys);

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
    public void BuiltInProfiles_SharedItemAndContainerTypes_MatchIdenticallyAcrossAllDeclaringProfiles()
    {
        IReadOnlyList<InventoryProfileDefinition> profiles = InventoryProfileLoader.LoadEmbeddedProfiles();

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
        Assert.Equal("shelf", drawer.IconKey);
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

        Assert.Equal(16, safeCatalog.Profiles.Count);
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

        Assert.Equal(17, catalog.Profiles.Count);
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
    public void BuiltInCatalog_LoadsAll166EmbeddedIconsWithValidViewBoxLabelsAndPaths()
    {
        InventoryProfileCatalog catalog = InventoryProfileCatalog.BuiltIn;

        Assert.Equal(166, catalog.Icons.Count);
        Assert.Equal(166, TypeIconKeys.All.Count);
        Assert.Equal(
            TypeIconKeys.All,
            catalog.Icons.Select(icon => icon.Key).ToArray());
        Assert.Equal(
            catalog.Icons.Count,
            catalog.Icons.Select(icon => icon.Key).Distinct(StringComparer.Ordinal).Count());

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
