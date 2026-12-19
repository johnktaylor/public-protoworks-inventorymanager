using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Database profile persistence, additive seeding, external profile seeding,
/// and transfer boundaries (JSONL and external DB import).
/// </summary>
public sealed class DatabaseProfileTests : DatabaseTest
{
    [Fact]
    public async Task CreateAsync_WithExplicitProfile_PersistsDefaultProfileAcrossCloseAndReopen()
    {
        await using TestDatabase created = await TestDatabase.CreateWithProfileAsync("electronics-workshop");

        Assert.Equal("electronics-workshop", await created.Profiles.GetDefaultProfileKeyAsync());

        await created.Workspace.CloseAsync();
        await created.Workspace.OpenAsync(created.DatabasePath);

        Assert.Equal("electronics-workshop", await created.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task CreateAsync_WithoutProfile_DefaultsToEmergencyPreparation()
    {
        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task ReopeningSeededDatabase_PreservesUserTypesFieldEditsAndIconOverrides()
    {
        Guid userTypeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "User Gear",
            ItemKind.Equipment,
            [],
            IconKey: "wrench"));

        ItemTypeDetails cannedFoodBefore = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == TestInventory.CannedFoodTypeId);
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            cannedFoodBefore.Id,
            cannedFoodBefore.Name,
            cannedFoodBefore.Kind,
            [new FieldDefinitionRequest(null, "User Custom Field", FieldType.String, false, 0, null)],
            ConfirmRemoveFields: true));

        ContainerTypeDetails boxBefore = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Id == TestInventory.BoxContainerTypeId);
        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            boxBefore.Id,
            boxBefore.Name,
            boxBefore.Fields
                .Select(f => new FieldDefinitionRequest(f.Id, f.Name, f.FieldType, f.IsRequired, f.DisplayOrder, f.HelpText))
                .ToList(),
            IconKey: "tent"));

        await Db.Workspace.CloseAsync();
        await Db.Workspace.OpenAsync(Db.DatabasePath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ItemTypeDetails> itemTypes = await Db.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> containerTypes = await Db.Types.GetContainerTypesAsync();

        Assert.Contains(itemTypes, type => type.Name == "Resistors" && type.IsBuiltIn);
        Assert.Contains(itemTypes, type => type.Name == "Lumber and Timber" && type.IsBuiltIn);
        Assert.Contains(containerTypes, type => type.Name == "Electrostatic Bag (ESD)" && type.IsBuiltIn);
        Assert.Contains(containerTypes, type => type.Name == "Pipe Rack" && type.IsBuiltIn);

        ItemTypeDetails userGear = Assert.Single(itemTypes, type => type.Id == userTypeId);
        Assert.Equal("User Gear", userGear.Name);
        Assert.Equal("wrench", userGear.IconKey);
        Assert.False(userGear.IsBuiltIn);

        ItemTypeDetails cannedFood = Assert.Single(itemTypes, type => type.Id == TestInventory.CannedFoodTypeId);
        FieldDefinitionDetails preservedField = Assert.Single(cannedFood.Fields);
        Assert.Equal("User Custom Field", preservedField.Name);

        ContainerTypeDetails box = Assert.Single(containerTypes, type => type.Id == TestInventory.BoxContainerTypeId);
        Assert.Equal("tent", box.IconKey);
    }

    [Fact]
    public async Task SetDefaultProfileAsync_UpdatesPersistedProfileAndRejectsUnknownOrBlankKeys()
    {
        await Db.Profiles.SetDefaultProfileAsync("woodworking-carpentry");
        Assert.Equal("woodworking-carpentry", await Db.Profiles.GetDefaultProfileKeyAsync());

        await Db.Workspace.CloseAsync();
        await Db.Workspace.OpenAsync(Db.DatabasePath);
        Assert.Equal("woodworking-carpentry", await Db.Profiles.GetDefaultProfileKeyAsync());

        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Profiles.SetDefaultProfileAsync("does-not-exist"));
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Profiles.SetDefaultProfileAsync(string.Empty));
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Profiles.SetDefaultProfileAsync("   "));
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Profiles.SetDefaultProfileAsync("Invalid Key!"));

        Assert.Equal("woodworking-carpentry", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task ExternalProfileTypes_AreSeededAsNonBuiltInWithConfiguredIconKeys()
    {
        string profilesDir = Path.Combine(Db.Directory, "external-profiles");
        string cameraProfileDir = Path.Combine(profilesDir, "camera-kit");
        Directory.CreateDirectory(cameraProfileDir);
        await File.WriteAllTextAsync(Path.Combine(cameraProfileDir, "profile.json"), """
            {
              "key": "camera-kit",
              "name": "Camera Kit",
              "description": "Cameras, lenses, batteries, filters, and protective cases.",
              "displayOrder": 50,
              "itemTypes": [
                {
                  "name": "Camera Lenses",
                  "kind": "Equipment",
                  "displayOrder": 700,
                  "iconKey": "caliper",
                  "fields": [
                    { "name": "Focal length", "fieldType": "String", "displayOrder": 0 }
                  ]
                }
              ],
              "containerTypes": [
                {
                  "name": "Dry Cabinet",
                  "displayOrder": 700,
                  "iconKey": "fridge",
                  "fields": [
                    { "name": "Humidity target (%)", "fieldType": "Number", "displayOrder": 0 }
                  ]
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        await using TestDatabase customDb = await TestDatabase.CreateWithProfileAsync(
            "camera-kit",
            Clock,
            catalog);

        Assert.Equal("camera-kit", await customDb.Profiles.GetDefaultProfileKeyAsync());

        ItemTypeDetails lenses = Assert.Single(
            await customDb.Types.GetItemTypesAsync(),
            type => type.Name == "Camera Lenses");
        Assert.False(lenses.IsBuiltIn);
        Assert.Equal("caliper", lenses.IconKey);
        Assert.NotNull(lenses.ProfileKeys);
        Assert.Equal(["camera-kit"], lenses.ProfileKeys);

        ContainerTypeDetails dryCabinet = Assert.Single(
            await customDb.Types.GetContainerTypesAsync(),
            type => type.Name == "Dry Cabinet");
        Assert.False(dryCabinet.IsBuiltIn);
        Assert.Equal("fridge", dryCabinet.IconKey);
        Assert.NotNull(dryCabinet.ProfileKeys);
        Assert.Equal(["camera-kit"], dryCabinet.ProfileKeys);
    }

    [Fact]
    public async Task JsonLinesRoundTrip_PreservesWorkshopProfileTypesFieldsAndIcons()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("electronics-workshop");

        Guid esdBagTypeId = TestInventory.ContainerTypeId("Electrostatic Bag (ESD)");
        Guid esdRatingFieldId = TestInventory.ContainerFieldId("Electrostatic Bag (ESD)", "ESD rating");
        Guid resistorsTypeId = TestInventory.ItemTypeId("Resistors");
        Guid resistanceFieldId = TestInventory.ItemFieldId("Resistors", "Resistance");
        Guid powerFieldId = TestInventory.ItemFieldId("Resistors", "Power rating (W)");

        Guid bagId = await source.AddContainerAsync(
            "SMD Resistors Bag",
            ReservedContainers.MainId,
            esdBagTypeId,
            [TestInventory.Text(esdRatingFieldId, "10^6 ohm")]);
        await source.AddItemAsync(
            "10k 0805",
            bagId,
            resistorsTypeId,
            quantity: 250,
            fieldValues:
            [
                TestInventory.Text(resistanceFieldId, "10k"),
                TestInventory.Number(powerFieldId, 0.125),
            ]);

        string exportPath = Path.Combine(source.Directory, "electronics.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        // Import into the default Emergency Preparation database.
        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedBagChoice = Assert.Single(choices, choice => choice.Name == "SMD Resistors Bag");
        NodeDetails importedBag = await Db.GetNodeAsync(importedBagChoice.Id);
        Assert.Equal("Electrostatic Bag (ESD)", importedBag.TypeName);
        Assert.Equal("esd-bag", NodeIconKey.Resolve(NodeKind.Container, importedBag.TypeName, importedBag.Id, importedBag.TypeIconKey));
        Assert.Equal(
            "10^6 ohm",
            importedBag.FieldValues.Single(field => field.Name == "ESD rating").TextValue);

        NodeSummary importedItemSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedBag.Id));
        NodeDetails importedItem = await Db.GetNodeAsync(importedItemSummary.Id);
        Assert.Equal("10k 0805", importedItem.Name);
        Assert.Equal("Resistors", importedItem.TypeName);
        Assert.Equal(250, importedItem.Quantity);
        Assert.Equal("resistor", NodeIconKey.Resolve(NodeKind.Item, importedItem.TypeName, importedItem.Id, importedItem.TypeIconKey));
        Assert.Equal("10k", importedItem.FieldValues.Single(field => field.Name == "Resistance").TextValue);
        Assert.Equal(0.125, importedItem.FieldValues.Single(field => field.Name == "Power rating (W)").NumberValue);
    }

    [Fact]
    public async Task ExternalDatabaseImport_ImportsWorkshopContentAndPreservesTargetDefaultProfile()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("plumbers-storeroom");
        await using TestDatabase target = await TestDatabase.CreateWithProfileAsync("electronics-workshop");

        Guid pipeRackTypeId = TestInventory.ContainerTypeId("Pipe Rack");
        Guid pipesTypeId = TestInventory.ItemTypeId("Pipes and Tubing");
        Guid nominalSizeFieldId = TestInventory.ItemFieldId("Pipes and Tubing", "Nominal size");

        Guid rackId = await source.AddContainerAsync("Copper Rack", ReservedContainers.MainId, pipeRackTypeId);
        await source.AddItemAsync(
            "15mm Copper",
            rackId,
            pipesTypeId,
            quantity: 12,
            fieldValues: [TestInventory.Text(nominalSizeFieldId, "15mm")]);

        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);

        ImportResult result = await target.Importer.ImportDatabaseAsync(source.DatabasePath);
        Assert.True(result.Containers >= 2);
        Assert.Equal(1, result.Items);

        // Target retains its own electronics-workshop default profile.
        Assert.Equal("electronics-workshop", await target.Profiles.GetDefaultProfileKeyAsync());
        Assert.Equal("plumbers-storeroom", await source.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> targetChoices = await target.Tree.GetContainerChoicesAsync();
        ContainerChoice importedRack = Assert.Single(targetChoices, choice => choice.Name == "Copper Rack");
        NodeSummary importedPipeSummary = Assert.Single(await target.Tree.GetChildrenAsync(importedRack.Id));
        NodeDetails importedPipe = await target.GetNodeAsync(importedPipeSummary.Id);

        Assert.Equal("15mm Copper", importedPipe.Name);
        Assert.Equal("Pipes and Tubing", importedPipe.TypeName);
        Assert.Equal("15mm", importedPipe.FieldValues.Single(field => field.Name == "Nominal size").TextValue);

        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
    }

    [Fact]
    public async Task NewTradeProfiles_SeedAllBuiltInTypesPersistDefaultProfileAndSupportPickAndMixJsonLinesRoundTrip()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("glazing-fenestration");

        Assert.Equal("glazing-fenestration", await source.Profiles.GetDefaultProfileKeyAsync());
        Assert.Equal(272, (await source.Types.GetItemTypesAsync()).Count);
        Assert.Equal(150, (await source.Types.GetContainerTypesAsync()).Count);

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("glazing-fenestration", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid stillageTypeId = TestInventory.ContainerTypeId("Glass A-Frame Stillage");
        Guid stillageMaxLoadFieldId = TestInventory.ContainerFieldId("Glass A-Frame Stillage", "Max load (kg)");
        Guid glazedUnitTypeId = TestInventory.ItemTypeId("Double and Triple Glazed Units");
        Guid glazedDimensionsFieldId = TestInventory.ItemFieldId("Double and Triple Glazed Units", "Width x Height (mm)");
        Guid glazedThicknessFieldId = TestInventory.ItemFieldId("Double and Triple Glazed Units", "Unit thickness (mm)");
        Guid glazedSpecFieldId = TestInventory.ItemFieldId("Double and Triple Glazed Units", "Glass spec");

        Guid carouselTypeId = TestInventory.ContainerTypeId("Tool Holder Carousel Rack");
        Guid carouselTaperFieldId = TestInventory.ContainerFieldId("Tool Holder Carousel Rack", "Taper");
        Guid carouselSlotsFieldId = TestInventory.ContainerFieldId("Tool Holder Carousel Rack", "Slots");
        Guid endMillTypeId = TestInventory.ItemTypeId("End Mills and Milling Cutters");
        Guid endMillDiameterFieldId = TestInventory.ItemFieldId("End Mills and Milling Cutters", "Diameter (mm)");
        Guid endMillFlutesFieldId = TestInventory.ItemFieldId("End Mills and Milling Cutters", "Flutes");
        Guid endMillMaterialFieldId = TestInventory.ItemFieldId("End Mills and Milling Cutters", "Material or coating");

        Guid stillageId = await source.AddContainerAsync(
            "Bay A Glass Stillage",
            ReservedContainers.MainId,
            stillageTypeId,
            [TestInventory.Number(stillageMaxLoadFieldId, 500)]);
        await source.AddItemAsync(
            "1200x1000 Low-E Unit",
            stillageId,
            glazedUnitTypeId,
            quantity: 4,
            fieldValues:
            [
                TestInventory.Text(glazedDimensionsFieldId, "1200x1000"),
                TestInventory.Number(glazedThicknessFieldId, 28),
                TestInventory.Text(glazedSpecFieldId, "4-20-4 Low-E"),
            ]);

        // Pick-and-mix from another new trade profile (machinists-precision-engineering) in the same database.
        Guid carouselId = await source.AddContainerAsync(
            "VMC Tool Carousel",
            ReservedContainers.MainId,
            carouselTypeId,
            [
                TestInventory.Text(carouselTaperFieldId, "BT40"),
                TestInventory.Number(carouselSlotsFieldId, 24),
            ]);
        await source.AddItemAsync(
            "10mm 4-Flute Carbide",
            carouselId,
            endMillTypeId,
            quantity: 6,
            fieldValues:
            [
                TestInventory.Number(endMillDiameterFieldId, 10),
                TestInventory.Number(endMillFlutesFieldId, 4),
                TestInventory.Text(endMillMaterialFieldId, "AlTiN Carbide"),
            ]);

        string exportPath = Path.Combine(source.Directory, "new-trade-profiles.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await using TestDatabase target = await TestDatabase.CreateWithProfileAsync("machinists-precision-engineering");
        await target.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal("machinists-precision-engineering", await target.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> targetChoices = await target.Tree.GetContainerChoicesAsync();

        ContainerChoice importedStillageChoice = Assert.Single(targetChoices, choice => choice.Name == "Bay A Glass Stillage");
        NodeDetails importedStillage = await target.GetNodeAsync(importedStillageChoice.Id);
        Assert.Equal("Glass A-Frame Stillage", importedStillage.TypeName);
        Assert.Equal(
            "window-pane",
            NodeIconKey.Resolve(NodeKind.Container, importedStillage.TypeName, importedStillage.Id, importedStillage.TypeIconKey));
        Assert.Equal(500, importedStillage.FieldValues.Single(field => field.Name == "Max load (kg)").NumberValue);

        NodeSummary importedGlazedSummary = Assert.Single(await target.Tree.GetChildrenAsync(importedStillage.Id));
        NodeDetails importedGlazed = await target.GetNodeAsync(importedGlazedSummary.Id);
        Assert.Equal("1200x1000 Low-E Unit", importedGlazed.Name);
        Assert.Equal("Double and Triple Glazed Units", importedGlazed.TypeName);
        Assert.Equal(4, importedGlazed.Quantity);
        Assert.Equal(
            "window-pane",
            NodeIconKey.Resolve(NodeKind.Item, importedGlazed.TypeName, importedGlazed.Id, importedGlazed.TypeIconKey));
        Assert.Equal("1200x1000", importedGlazed.FieldValues.Single(field => field.Name == "Width x Height (mm)").TextValue);
        Assert.Equal(28, importedGlazed.FieldValues.Single(field => field.Name == "Unit thickness (mm)").NumberValue);
        Assert.Equal("4-20-4 Low-E", importedGlazed.FieldValues.Single(field => field.Name == "Glass spec").TextValue);

        ContainerChoice importedCarouselChoice = Assert.Single(targetChoices, choice => choice.Name == "VMC Tool Carousel");
        NodeDetails importedCarousel = await target.GetNodeAsync(importedCarouselChoice.Id);
        Assert.Equal("Tool Holder Carousel Rack", importedCarousel.TypeName);
        Assert.Equal(
            "end-mill",
            NodeIconKey.Resolve(NodeKind.Container, importedCarousel.TypeName, importedCarousel.Id, importedCarousel.TypeIconKey));
        Assert.Equal("BT40", importedCarousel.FieldValues.Single(field => field.Name == "Taper").TextValue);
        Assert.Equal(24, importedCarousel.FieldValues.Single(field => field.Name == "Slots").NumberValue);

        NodeSummary importedEndMillSummary = Assert.Single(await target.Tree.GetChildrenAsync(importedCarousel.Id));
        NodeDetails importedEndMill = await target.GetNodeAsync(importedEndMillSummary.Id);
        Assert.Equal("10mm 4-Flute Carbide", importedEndMill.Name);
        Assert.Equal("End Mills and Milling Cutters", importedEndMill.TypeName);
        Assert.Equal(6, importedEndMill.Quantity);
        Assert.Equal(
            "end-mill",
            NodeIconKey.Resolve(NodeKind.Item, importedEndMill.TypeName, importedEndMill.Id, importedEndMill.TypeIconKey));
        Assert.Equal(10, importedEndMill.FieldValues.Single(field => field.Name == "Diameter (mm)").NumberValue);
        Assert.Equal(4, importedEndMill.FieldValues.Single(field => field.Name == "Flutes").NumberValue);
        Assert.Equal("AlTiN Carbide", importedEndMill.FieldValues.Single(field => field.Name == "Material or coating").TextValue);
    }

    [Fact]
    public async Task PestControlProfile_SeedsBuiltInTypesPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("pest-control");

        Assert.Equal("pest-control", await source.Profiles.GetDefaultProfileKeyAsync());
        Assert.Equal(272, (await source.Types.GetItemTypesAsync()).Count);
        Assert.Equal(150, (await source.Types.GetContainerTypesAsync()).Count);

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("pest-control", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid vaultTypeId = TestInventory.ContainerTypeId("COSHH and Chemical Vault");
        Guid vaultLabelFieldId = TestInventory.ContainerFieldId("COSHH and Chemical Vault", "Label");
        Guid vaultBundFieldId = TestInventory.ContainerFieldId("COSHH and Chemical Vault", "Bund capacity (l)");
        Guid vaultLockFieldId = TestInventory.ContainerFieldId("COSHH and Chemical Vault", "Lock type");

        Guid rodenticideTypeId = TestInventory.ItemTypeId("Rodenticides and Bait Blocks");
        Guid ingredientFieldId = TestInventory.ItemFieldId("Rodenticides and Bait Blocks", "Active ingredient");
        Guid formulationFieldId = TestInventory.ItemFieldId("Rodenticides and Bait Blocks", "Formulation");
        Guid weightFieldId = TestInventory.ItemFieldId("Rodenticides and Bait Blocks", "Weight (kg)");

        Guid vaultId = await source.AddContainerAsync(
            "Main Chemical Vault",
            ReservedContainers.MainId,
            vaultTypeId,
            [
                TestInventory.Text(vaultLabelFieldId, "COSHH-01"),
                TestInventory.Number(vaultBundFieldId, 60),
                TestInventory.Text(vaultLockFieldId, "Keyed padlock"),
            ]);
        await source.AddItemAsync(
            "Brodifacoum Wax Blocks",
            vaultId,
            rodenticideTypeId,
            quantity: 12,
            fieldValues:
            [
                TestInventory.Text(ingredientFieldId, "Brodifacoum 0.005%"),
                TestInventory.Text(formulationFieldId, "Wax block"),
                TestInventory.Number(weightFieldId, 5),
            ]);

        string exportPath = Path.Combine(source.Directory, "pest-control.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedVaultChoice = Assert.Single(choices, choice => choice.Name == "Main Chemical Vault");
        NodeDetails importedVault = await Db.GetNodeAsync(importedVaultChoice.Id);
        Assert.Equal("COSHH and Chemical Vault", importedVault.TypeName);
        Assert.Equal(
            "chemical-vault",
            NodeIconKey.Resolve(NodeKind.Container, importedVault.TypeName, importedVault.Id, importedVault.TypeIconKey));
        Assert.Equal("COSHH-01", importedVault.FieldValues.Single(field => field.Name == "Label").TextValue);
        Assert.Equal(60, importedVault.FieldValues.Single(field => field.Name == "Bund capacity (l)").NumberValue);
        Assert.Equal("Keyed padlock", importedVault.FieldValues.Single(field => field.Name == "Lock type").TextValue);

        NodeSummary importedItemSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedVault.Id));
        NodeDetails importedItem = await Db.GetNodeAsync(importedItemSummary.Id);
        Assert.Equal("Brodifacoum Wax Blocks", importedItem.Name);
        Assert.Equal("Rodenticides and Bait Blocks", importedItem.TypeName);
        Assert.Equal(12, importedItem.Quantity);
        Assert.Equal(
            "bait-station",
            NodeIconKey.Resolve(NodeKind.Item, importedItem.TypeName, importedItem.Id, importedItem.TypeIconKey));
        Assert.Equal("Brodifacoum 0.005%", importedItem.FieldValues.Single(field => field.Name == "Active ingredient").TextValue);
        Assert.Equal("Wax block", importedItem.FieldValues.Single(field => field.Name == "Formulation").TextValue);
        Assert.Equal(5, importedItem.FieldValues.Single(field => field.Name == "Weight (kg)").NumberValue);
    }

    [Fact]
    public async Task VideographyPhotographyProfile_SeedsBuiltInTypesMainContainerPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("videography-photography");

        Assert.Equal("videography-photography", await source.Profiles.GetDefaultProfileKeyAsync());

        NodeDetails mainContainer = await source.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", mainContainer.Name);
        Assert.Equal("Storage Room or Zone", mainContainer.TypeName);

        IReadOnlyList<ItemTypeDetails> seededItemTypes = await source.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainerTypes = await source.Types.GetContainerTypesAsync();
        Assert.Equal(272, seededItemTypes.Count);
        Assert.Equal(150, seededContainerTypes.Count);
        Assert.Equal(
            15,
            seededItemTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("videography-photography", StringComparer.Ordinal)));
        Assert.Equal(
            11,
            seededContainerTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("videography-photography", StringComparer.Ordinal)));

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("videography-photography", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid flightCaseTypeId = TestInventory.ContainerTypeId("Pelican or Hard Flight Case");
        Guid caseLabelFieldId = TestInventory.ContainerFieldId("Pelican or Hard Flight Case", "Label");
        Guid caseDimensionsFieldId = TestInventory.ContainerFieldId("Pelican or Hard Flight Case", "Dimensions");
        Guid caseFoamFieldId = TestInventory.ContainerFieldId("Pelican or Hard Flight Case", "Foam or dividers");

        Guid lensesTypeId = TestInventory.ItemTypeId("Prime and Zoom Lenses");
        Guid lensMountFieldId = TestInventory.ItemFieldId("Prime and Zoom Lenses", "Mount");
        Guid lensFocalFieldId = TestInventory.ItemFieldId("Prime and Zoom Lenses", "Focal length");
        Guid lensApertureFieldId = TestInventory.ItemFieldId("Prime and Zoom Lenses", "Max aperture");
        Guid lensThreadFieldId = TestInventory.ItemFieldId("Prime and Zoom Lenses", "Filter thread (mm)");

        Guid caseId = await source.AddContainerAsync(
            "Pelican 1510 A-Cam Case",
            ReservedContainers.MainId,
            flightCaseTypeId,
            [
                TestInventory.Text(caseLabelFieldId, "CAM-CASE-01"),
                TestInventory.Text(caseDimensionsFieldId, "559x351x229mm"),
                TestInventory.Text(caseFoamFieldId, "TrekPak dividers"),
            ]);
        await source.AddItemAsync(
            "50mm T1.5 Cine Prime",
            caseId,
            lensesTypeId,
            quantity: 2,
            fieldValues:
            [
                TestInventory.Text(lensMountFieldId, "PL"),
                TestInventory.Text(lensFocalFieldId, "50mm"),
                TestInventory.Text(lensApertureFieldId, "T1.5"),
                TestInventory.Number(lensThreadFieldId, 77),
            ]);

        string exportPath = Path.Combine(source.Directory, "videography-photography.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedCaseChoice = Assert.Single(choices, choice => choice.Name == "Pelican 1510 A-Cam Case");
        NodeDetails importedCase = await Db.GetNodeAsync(importedCaseChoice.Id);
        Assert.Equal("Pelican or Hard Flight Case", importedCase.TypeName);
        Assert.Equal(
            "flight-case",
            NodeIconKey.Resolve(NodeKind.Container, importedCase.TypeName, importedCase.Id, importedCase.TypeIconKey));
        Assert.Equal("CAM-CASE-01", importedCase.FieldValues.Single(field => field.Name == "Label").TextValue);
        Assert.Equal("559x351x229mm", importedCase.FieldValues.Single(field => field.Name == "Dimensions").TextValue);
        Assert.Equal("TrekPak dividers", importedCase.FieldValues.Single(field => field.Name == "Foam or dividers").TextValue);

        NodeSummary importedLensSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedCase.Id));
        NodeDetails importedLens = await Db.GetNodeAsync(importedLensSummary.Id);
        Assert.Equal("50mm T1.5 Cine Prime", importedLens.Name);
        Assert.Equal("Prime and Zoom Lenses", importedLens.TypeName);
        Assert.Equal(2, importedLens.Quantity);
        Assert.Equal(
            "camera-lens",
            NodeIconKey.Resolve(NodeKind.Item, importedLens.TypeName, importedLens.Id, importedLens.TypeIconKey));
        Assert.Equal("PL", importedLens.FieldValues.Single(field => field.Name == "Mount").TextValue);
        Assert.Equal("50mm", importedLens.FieldValues.Single(field => field.Name == "Focal length").TextValue);
        Assert.Equal("T1.5", importedLens.FieldValues.Single(field => field.Name == "Max aperture").TextValue);
        Assert.Equal(77, importedLens.FieldValues.Single(field => field.Name == "Filter thread (mm)").NumberValue);
    }

    [Fact]
    public async Task ProductReviewersProfile_SeedsBuiltInTypesMainContainerPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("product-reviewers");

        Assert.Equal("product-reviewers", await source.Profiles.GetDefaultProfileKeyAsync());

        NodeDetails mainContainer = await source.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", mainContainer.Name);
        Assert.Equal("Storage Room or Zone", mainContainer.TypeName);

        IReadOnlyList<ItemTypeDetails> seededItemTypes = await source.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainerTypes = await source.Types.GetContainerTypesAsync();
        Assert.Equal(272, seededItemTypes.Count);
        Assert.Equal(150, seededContainerTypes.Count);
        Assert.Equal(
            13,
            seededItemTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("product-reviewers", StringComparer.Ordinal)));
        Assert.Equal(
            12,
            seededContainerTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("product-reviewers", StringComparer.Ordinal)));

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("product-reviewers", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid cartonTypeId = TestInventory.ContainerTypeId("Loaner Return Shipping Carton");
        Guid cartonLabelFieldId = TestInventory.ContainerFieldId("Loaner Return Shipping Carton", "Label");
        Guid cartonRecipientFieldId = TestInventory.ContainerFieldId("Loaner Return Shipping Carton", "Recipient or PR agency");
        Guid cartonAddressFieldId = TestInventory.ContainerFieldId("Loaner Return Shipping Carton", "Destination address");
        Guid cartonDispatchDateFieldId = TestInventory.ContainerFieldId("Loaner Return Shipping Carton", "Dispatch date");

        Guid loanerTypeId = TestInventory.ItemTypeId("Review Loaner Units");
        Guid brandModelFieldId = TestInventory.ItemFieldId("Review Loaner Units", "Brand and model");
        Guid embargoDateFieldId = TestInventory.ItemFieldId("Review Loaner Units", "Embargo date and time");
        Guid returnDueFieldId = TestInventory.ItemFieldId("Review Loaner Units", "Return or forward due date");
        Guid dispositionFieldId = TestInventory.ItemFieldId("Review Loaner Units", "Disposition");
        Guid addressFieldId = TestInventory.ItemFieldId("Review Loaner Units", "Return or forwarding address");
        Guid retailValueFieldId = TestInventory.ItemFieldId("Review Loaner Units", "Retail value");

        Guid cartonId = await source.AddContainerAsync(
            "Outbound PR Return Carton #14",
            ReservedContainers.MainId,
            cartonTypeId,
            [
                TestInventory.Text(cartonLabelFieldId, "RET-2026-014"),
                TestInventory.Text(cartonRecipientFieldId, "Northstar Press Relations"),
                TestInventory.Text(cartonAddressFieldId, "Unit 4, Media Park, London W12 7SL"),
                TestInventory.Text(cartonDispatchDateFieldId, "2026-12-10"),
            ]);
        await source.AddItemAsync(
            "Acme Pro Studio Headphones",
            cartonId,
            loanerTypeId,
            quantity: 1,
            fieldValues:
            [
                TestInventory.Text(brandModelFieldId, "Acme Studio Pro MK2"),
                TestInventory.Text(embargoDateFieldId, "2026-12-03 14:00 UTC"),
                TestInventory.Text(returnDueFieldId, "2026-12-12"),
                TestInventory.Text(dispositionFieldId, "Forward to next reviewer"),
                TestInventory.Text(addressFieldId, "Audio Monthly Lab, 22 Press Way, Bristol BS1 4TR"),
                TestInventory.Number(retailValueFieldId, 499),
            ]);

        string exportPath = Path.Combine(source.Directory, "product-reviewers.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedCartonChoice = Assert.Single(
            choices,
            choice => choice.Name == "Outbound PR Return Carton #14");
        NodeDetails importedCarton = await Db.GetNodeAsync(importedCartonChoice.Id);
        Assert.Equal("Loaner Return Shipping Carton", importedCarton.TypeName);
        Assert.Equal(
            "shipping-label",
            NodeIconKey.Resolve(NodeKind.Container, importedCarton.TypeName, importedCarton.Id, importedCarton.TypeIconKey));
        Assert.Equal("RET-2026-014", importedCarton.FieldValues.Single(field => field.Name == "Label").TextValue);
        Assert.Equal("Northstar Press Relations", importedCarton.FieldValues.Single(field => field.Name == "Recipient or PR agency").TextValue);
        Assert.Equal("Unit 4, Media Park, London W12 7SL", importedCarton.FieldValues.Single(field => field.Name == "Destination address").TextValue);
        Assert.Equal("2026-12-10", importedCarton.FieldValues.Single(field => field.Name == "Dispatch date").TextValue);

        NodeSummary importedLoanerSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedCarton.Id));
        NodeDetails importedLoaner = await Db.GetNodeAsync(importedLoanerSummary.Id);
        Assert.Equal("Acme Pro Studio Headphones", importedLoaner.Name);
        Assert.Equal("Review Loaner Units", importedLoaner.TypeName);
        Assert.Equal(1, importedLoaner.Quantity);
        Assert.Equal(
            "review-unit",
            NodeIconKey.Resolve(NodeKind.Item, importedLoaner.TypeName, importedLoaner.Id, importedLoaner.TypeIconKey));
        Assert.Equal("Acme Studio Pro MK2", importedLoaner.FieldValues.Single(field => field.Name == "Brand and model").TextValue);
        Assert.Equal("2026-12-03 14:00 UTC", importedLoaner.FieldValues.Single(field => field.Name == "Embargo date and time").TextValue);
        Assert.Equal("2026-12-12", importedLoaner.FieldValues.Single(field => field.Name == "Return or forward due date").TextValue);
        Assert.Equal("Forward to next reviewer", importedLoaner.FieldValues.Single(field => field.Name == "Disposition").TextValue);
        Assert.Equal("Audio Monthly Lab, 22 Press Way, Bristol BS1 4TR", importedLoaner.FieldValues.Single(field => field.Name == "Return or forwarding address").TextValue);
        Assert.Equal(499, importedLoaner.FieldValues.Single(field => field.Name == "Retail value").NumberValue);
    }

    [Fact]
    public async Task SmallRetailerProfile_SeedsBuiltInTypesMainContainerPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("small-retailer");

        Assert.Equal("small-retailer", await source.Profiles.GetDefaultProfileKeyAsync());

        NodeDetails mainContainer = await source.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", mainContainer.Name);
        Assert.Equal("Storage Room or Zone", mainContainer.TypeName);

        IReadOnlyList<ItemTypeDetails> seededItemTypes = await source.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainerTypes = await source.Types.GetContainerTypesAsync();
        Assert.Equal(272, seededItemTypes.Count);
        Assert.Equal(150, seededContainerTypes.Count);
        Assert.Equal(
            13,
            seededItemTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("small-retailer", StringComparer.Ordinal)));
        Assert.Equal(
            13,
            seededContainerTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("small-retailer", StringComparer.Ordinal)));

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("small-retailer", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid pickingBinTypeId = TestInventory.ContainerTypeId("SKU Picking Bin or Location Bay");
        Guid locationCodeFieldId = TestInventory.ContainerFieldId("SKU Picking Bin or Location Bay", "Location code");
        Guid skuRangeFieldId = TestInventory.ContainerFieldId("SKU Picking Bin or Location Bay", "SKU range or category");
        Guid binNotesFieldId = TestInventory.ContainerFieldId("SKU Picking Bin or Location Bay", "Notes");

        Guid listingTypeId = TestInventory.ItemTypeId("Online Marketplace Listings");
        Guid skuFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "SKU");
        Guid marketplaceFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Marketplace");
        Guid listingIdFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Listing ID or item number");
        Guid listingStatusFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Listing status");
        Guid conditionGradeFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Condition grade");
        Guid purchaseCostFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Purchase cost");
        Guid listingPriceFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Listing price");
        Guid packedWeightFieldId = TestInventory.ItemFieldId("Online Marketplace Listings", "Packed weight (g)");

        Guid binId = await source.AddContainerAsync(
            "Aisle A Picking Bay",
            ReservedContainers.MainId,
            pickingBinTypeId,
            [
                TestInventory.Text(locationCodeFieldId, "A1-B3"),
                TestInventory.Text(skuRangeFieldId, "RET-001 to RET-099"),
                TestInventory.Text(binNotesFieldId, "Fast-moving online orders"),
            ]);
        await source.AddItemAsync(
            "Vintage Mechanical Keyboard",
            binId,
            listingTypeId,
            quantity: 2,
            fieldValues:
            [
                TestInventory.Text(skuFieldId, "RET-042"),
                TestInventory.Text(marketplaceFieldId, "eBay"),
                TestInventory.Text(listingIdFieldId, "123456789012"),
                TestInventory.Text(listingStatusFieldId, "Listed"),
                TestInventory.Text(conditionGradeFieldId, "Used - very good"),
                TestInventory.Number(purchaseCostFieldId, 35),
                TestInventory.Number(listingPriceFieldId, 89.99),
                TestInventory.Number(packedWeightFieldId, 1150),
            ]);

        string exportPath = Path.Combine(source.Directory, "small-retailer.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedBinChoice = Assert.Single(
            choices,
            choice => choice.Name == "Aisle A Picking Bay");
        NodeDetails importedBin = await Db.GetNodeAsync(importedBinChoice.Id);
        Assert.Equal("SKU Picking Bin or Location Bay", importedBin.TypeName);
        Assert.Equal(
            "sku-bin",
            NodeIconKey.Resolve(NodeKind.Container, importedBin.TypeName, importedBin.Id, importedBin.TypeIconKey));
        Assert.Equal("A1-B3", importedBin.FieldValues.Single(field => field.Name == "Location code").TextValue);
        Assert.Equal("RET-001 to RET-099", importedBin.FieldValues.Single(field => field.Name == "SKU range or category").TextValue);
        Assert.Equal("Fast-moving online orders", importedBin.FieldValues.Single(field => field.Name == "Notes").TextValue);

        NodeSummary importedListingSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedBin.Id));
        NodeDetails importedListing = await Db.GetNodeAsync(importedListingSummary.Id);
        Assert.Equal("Vintage Mechanical Keyboard", importedListing.Name);
        Assert.Equal("Online Marketplace Listings", importedListing.TypeName);
        Assert.Equal(2, importedListing.Quantity);
        Assert.Equal(
            "online-listing",
            NodeIconKey.Resolve(NodeKind.Item, importedListing.TypeName, importedListing.Id, importedListing.TypeIconKey));
        Assert.Equal("RET-042", importedListing.FieldValues.Single(field => field.Name == "SKU").TextValue);
        Assert.Equal("eBay", importedListing.FieldValues.Single(field => field.Name == "Marketplace").TextValue);
        Assert.Equal("123456789012", importedListing.FieldValues.Single(field => field.Name == "Listing ID or item number").TextValue);
        Assert.Equal("Listed", importedListing.FieldValues.Single(field => field.Name == "Listing status").TextValue);
        Assert.Equal("Used - very good", importedListing.FieldValues.Single(field => field.Name == "Condition grade").TextValue);
        Assert.Equal(35, importedListing.FieldValues.Single(field => field.Name == "Purchase cost").NumberValue);
        Assert.Equal(89.99, importedListing.FieldValues.Single(field => field.Name == "Listing price").NumberValue);
        Assert.Equal(1150, importedListing.FieldValues.Single(field => field.Name == "Packed weight (g)").NumberValue);
    }

    [Fact]
    public async Task HomeSmallOfficeProfile_SeedsBuiltInTypesMainContainerPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("home-small-office");

        Assert.Equal("home-small-office", await source.Profiles.GetDefaultProfileKeyAsync());

        NodeDetails mainContainer = await source.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", mainContainer.Name);
        Assert.Equal("Storage Room or Zone", mainContainer.TypeName);

        IReadOnlyList<ItemTypeDetails> seededItemTypes = await source.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainerTypes = await source.Types.GetContainerTypesAsync();
        Assert.Equal(272, seededItemTypes.Count);
        Assert.Equal(150, seededContainerTypes.Count);
        Assert.Equal(
            14,
            seededItemTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("home-small-office", StringComparer.Ordinal)));
        Assert.Equal(
            14,
            seededContainerTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("home-small-office", StringComparer.Ordinal)));

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("home-small-office", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid rackTypeId = TestInventory.ContainerTypeId("Server or Network Rack");
        Guid rackLabelFieldId = TestInventory.ContainerFieldId("Server or Network Rack", "Label");
        Guid rackSizeFieldId = TestInventory.ContainerFieldId("Server or Network Rack", "Rack size (U)");
        Guid rackLocationFieldId = TestInventory.ContainerFieldId("Server or Network Rack", "Location");
        Guid rackNotesFieldId = TestInventory.ContainerFieldId("Server or Network Rack", "Notes");

        Guid routerTypeId = TestInventory.ItemTypeId("Networking, Routers and Wi-Fi Hardware");
        Guid deviceTypeFieldId = TestInventory.ItemFieldId("Networking, Routers and Wi-Fi Hardware", "Device type");
        Guid brandModelFieldId = TestInventory.ItemFieldId("Networking, Routers and Wi-Fi Hardware", "Brand and model");
        Guid serialMacFieldId = TestInventory.ItemFieldId("Networking, Routers and Wi-Fi Hardware", "Serial or MAC address");
        Guid portSpeedFieldId = TestInventory.ItemFieldId("Networking, Routers and Wi-Fi Hardware", "Port speed or Wi-Fi spec");
        Guid mgmtIpFieldId = TestInventory.ItemFieldId("Networking, Routers and Wi-Fi Hardware", "Management IP or VLAN");
        Guid warrantyFieldId = TestInventory.ItemFieldId("Networking, Routers and Wi-Fi Hardware", "Warranty expiry");

        Guid rackId = await source.AddContainerAsync(
            "Studio Comms Cabinet",
            ReservedContainers.MainId,
            rackTypeId,
            [
                TestInventory.Text(rackLabelFieldId, "RACK-01"),
                TestInventory.Number(rackSizeFieldId, 12),
                TestInventory.Text(rackLocationFieldId, "Under stairs cupboard"),
                TestInventory.Text(rackNotesFieldId, "Core office LAN and PoE switch"),
            ]);
        await source.AddItemAsync(
            "24-Port PoE+ Switch",
            rackId,
            routerTypeId,
            quantity: 1,
            fieldValues:
            [
                TestInventory.Text(deviceTypeFieldId, "Managed switch"),
                TestInventory.Text(brandModelFieldId, "UniFi Pro 24 PoE"),
                TestInventory.Text(serialMacFieldId, "AA:BB:CC:DD:EE:FF"),
                TestInventory.Text(portSpeedFieldId, "1GbE + 2x 10G SFP+"),
                TestInventory.Text(mgmtIpFieldId, "10.10.0.2 / VLAN 10"),
                TestInventory.Text(warrantyFieldId, "2028-06-30"),
            ]);

        string exportPath = Path.Combine(source.Directory, "home-small-office.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedRackChoice = Assert.Single(
            choices,
            choice => choice.Name == "Studio Comms Cabinet");
        NodeDetails importedRack = await Db.GetNodeAsync(importedRackChoice.Id);
        Assert.Equal("Server or Network Rack", importedRack.TypeName);
        Assert.Equal(
            "server-rack",
            NodeIconKey.Resolve(NodeKind.Container, importedRack.TypeName, importedRack.Id, importedRack.TypeIconKey));
        Assert.Equal("RACK-01", importedRack.FieldValues.Single(field => field.Name == "Label").TextValue);
        Assert.Equal(12, importedRack.FieldValues.Single(field => field.Name == "Rack size (U)").NumberValue);
        Assert.Equal("Under stairs cupboard", importedRack.FieldValues.Single(field => field.Name == "Location").TextValue);
        Assert.Equal("Core office LAN and PoE switch", importedRack.FieldValues.Single(field => field.Name == "Notes").TextValue);

        NodeSummary importedRouterSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedRack.Id));
        NodeDetails importedRouter = await Db.GetNodeAsync(importedRouterSummary.Id);
        Assert.Equal("24-Port PoE+ Switch", importedRouter.Name);
        Assert.Equal("Networking, Routers and Wi-Fi Hardware", importedRouter.TypeName);
        Assert.Equal(1, importedRouter.Quantity);
        Assert.Equal(
            "network-router",
            NodeIconKey.Resolve(NodeKind.Item, importedRouter.TypeName, importedRouter.Id, importedRouter.TypeIconKey));
        Assert.Equal("Managed switch", importedRouter.FieldValues.Single(field => field.Name == "Device type").TextValue);
        Assert.Equal("UniFi Pro 24 PoE", importedRouter.FieldValues.Single(field => field.Name == "Brand and model").TextValue);
        Assert.Equal("AA:BB:CC:DD:EE:FF", importedRouter.FieldValues.Single(field => field.Name == "Serial or MAC address").TextValue);
        Assert.Equal("1GbE + 2x 10G SFP+", importedRouter.FieldValues.Single(field => field.Name == "Port speed or Wi-Fi spec").TextValue);
        Assert.Equal("10.10.0.2 / VLAN 10", importedRouter.FieldValues.Single(field => field.Name == "Management IP or VLAN").TextValue);
        Assert.Equal("2028-06-30", importedRouter.FieldValues.Single(field => field.Name == "Warranty expiry").TextValue);
    }

    [Fact]
    public async Task TailorsSeamstressesProfile_SeedsBuiltInTypesMainContainerPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("tailors-seamstresses");

        Assert.Equal("tailors-seamstresses", await source.Profiles.GetDefaultProfileKeyAsync());

        NodeDetails mainContainer = await source.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", mainContainer.Name);
        Assert.Equal("Storage Room or Zone", mainContainer.TypeName);

        IReadOnlyList<ItemTypeDetails> seededItemTypes = await source.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainerTypes = await source.Types.GetContainerTypesAsync();
        Assert.Equal(272, seededItemTypes.Count);
        Assert.Equal(150, seededContainerTypes.Count);
        Assert.Equal(
            14,
            seededItemTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("tailors-seamstresses", StringComparer.Ordinal)));
        Assert.Equal(
            14,
            seededContainerTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("tailors-seamstresses", StringComparer.Ordinal)));

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("tailors-seamstresses", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid boltRackTypeId = TestInventory.ContainerTypeId("Fabric Bolt Rack");
        Guid rackLabelFieldId = TestInventory.ContainerFieldId("Fabric Bolt Rack", "Label");
        Guid rackCategoryFieldId = TestInventory.ContainerFieldId("Fabric Bolt Rack", "Fabric category");
        Guid rackLocationFieldId = TestInventory.ContainerFieldId("Fabric Bolt Rack", "Location");
        Guid rackNotesFieldId = TestInventory.ContainerFieldId("Fabric Bolt Rack", "Notes");

        Guid fabricTypeId = TestInventory.ItemTypeId("Woven and Dressmaking Fabrics");
        Guid fibreFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Fibre content");
        Guid colourPatternFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Colour and pattern");
        Guid weightFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Weight (gsm)");
        Guid widthFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Width (cm)");
        Guid lengthFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Length (m)");
        Guid millFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Mill or supplier");
        Guid dyeLotFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Bolt or dye lot");
        Guid careFieldId = TestInventory.ItemFieldId("Woven and Dressmaking Fabrics", "Care instructions");

        Guid boltRackId = await source.AddContainerAsync(
            "Suiting Bolt Rack A",
            ReservedContainers.MainId,
            boltRackTypeId,
            [
                TestInventory.Text(rackLabelFieldId, "BOLT-A1"),
                TestInventory.Text(rackCategoryFieldId, "Worsted Wool & Tailoring"),
                TestInventory.Text(rackLocationFieldId, "Cutting room west wall"),
                TestInventory.Text(rackNotesFieldId, "Keep clear of direct sunlight"),
            ]);
        await source.AddItemAsync(
            "Navy Super 120s Barathea",
            boltRackId,
            fabricTypeId,
            quantity: 1,
            fieldValues:
            [
                TestInventory.Text(fibreFieldId, "100% Virgin Wool"),
                TestInventory.Text(colourPatternFieldId, "Midnight Navy Solid"),
                TestInventory.Number(weightFieldId, 310),
                TestInventory.Number(widthFieldId, 150),
                TestInventory.Number(lengthFieldId, 18.5),
                TestInventory.Text(millFieldId, "Huddersfield Fine Worsteds"),
                TestInventory.Text(dyeLotFieldId, "LOT-2026-884"),
                TestInventory.Text(careFieldId, "Dry clean only; steam press on wool setting"),
            ]);

        string exportPath = Path.Combine(source.Directory, "tailors-seamstresses.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedRackChoice = Assert.Single(
            choices,
            choice => choice.Name == "Suiting Bolt Rack A");
        NodeDetails importedRack = await Db.GetNodeAsync(importedRackChoice.Id);
        Assert.Equal("Fabric Bolt Rack", importedRack.TypeName);
        Assert.Equal(
            "bolt-rack",
            NodeIconKey.Resolve(NodeKind.Container, importedRack.TypeName, importedRack.Id, importedRack.TypeIconKey));
        Assert.Equal("BOLT-A1", importedRack.FieldValues.Single(field => field.Name == "Label").TextValue);
        Assert.Equal("Worsted Wool & Tailoring", importedRack.FieldValues.Single(field => field.Name == "Fabric category").TextValue);
        Assert.Equal("Cutting room west wall", importedRack.FieldValues.Single(field => field.Name == "Location").TextValue);
        Assert.Equal("Keep clear of direct sunlight", importedRack.FieldValues.Single(field => field.Name == "Notes").TextValue);

        NodeSummary importedFabricSummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedRack.Id));
        NodeDetails importedFabric = await Db.GetNodeAsync(importedFabricSummary.Id);
        Assert.Equal("Navy Super 120s Barathea", importedFabric.Name);
        Assert.Equal("Woven and Dressmaking Fabrics", importedFabric.TypeName);
        Assert.Equal(1, importedFabric.Quantity);
        Assert.Equal(
            "fabric-bolt",
            NodeIconKey.Resolve(NodeKind.Item, importedFabric.TypeName, importedFabric.Id, importedFabric.TypeIconKey));
        Assert.Equal("100% Virgin Wool", importedFabric.FieldValues.Single(field => field.Name == "Fibre content").TextValue);
        Assert.Equal("Midnight Navy Solid", importedFabric.FieldValues.Single(field => field.Name == "Colour and pattern").TextValue);
        Assert.Equal(310, importedFabric.FieldValues.Single(field => field.Name == "Weight (gsm)").NumberValue);
        Assert.Equal(150, importedFabric.FieldValues.Single(field => field.Name == "Width (cm)").NumberValue);
        Assert.Equal(18.5, importedFabric.FieldValues.Single(field => field.Name == "Length (m)").NumberValue);
        Assert.Equal("Huddersfield Fine Worsteds", importedFabric.FieldValues.Single(field => field.Name == "Mill or supplier").TextValue);
        Assert.Equal("LOT-2026-884", importedFabric.FieldValues.Single(field => field.Name == "Bolt or dye lot").TextValue);
        Assert.Equal("Dry clean only; steam press on wool setting", importedFabric.FieldValues.Single(field => field.Name == "Care instructions").TextValue);
    }

    [Fact]
    public async Task DronesUavsSubmersiblesProfile_SeedsBuiltInTypesMainContainerPersistsDefaultProfileAndRoundTripsThroughJsonLines()
    {
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("drones-uavs-submersibles");

        Assert.Equal("drones-uavs-submersibles", await source.Profiles.GetDefaultProfileKeyAsync());

        NodeDetails mainContainer = await source.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", mainContainer.Name);
        Assert.Equal("Storage Room or Zone", mainContainer.TypeName);

        IReadOnlyList<ItemTypeDetails> seededItemTypes = await source.Types.GetItemTypesAsync();
        IReadOnlyList<ContainerTypeDetails> seededContainerTypes = await source.Types.GetContainerTypesAsync();
        Assert.Equal(272, seededItemTypes.Count);
        Assert.Equal(150, seededContainerTypes.Count);
        Assert.Equal(
            14,
            seededItemTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("drones-uavs-submersibles", StringComparer.Ordinal)));
        Assert.Equal(
            14,
            seededContainerTypes.Count(type =>
                type.ProfileKeys is not null &&
                type.ProfileKeys.Contains("drones-uavs-submersibles", StringComparer.Ordinal)));

        await source.Workspace.CloseAsync();
        await source.Workspace.OpenAsync(source.DatabasePath);
        Assert.Equal("drones-uavs-submersibles", await source.Profiles.GetDefaultProfileKeyAsync());

        Guid bunkerTypeId = TestInventory.ContainerTypeId("LiPo Fireproof Bunker or Battery Cabinet");
        Guid bunkerLabelFieldId = TestInventory.ContainerFieldId("LiPo Fireproof Bunker or Battery Cabinet", "Label");
        Guid bunkerSpecFieldId = TestInventory.ContainerFieldId("LiPo Fireproof Bunker or Battery Cabinet", "Fire rating or spec");
        Guid bunkerVoltageFieldId = TestInventory.ContainerFieldId("LiPo Fireproof Bunker or Battery Cabinet", "Storage voltage target");
        Guid bunkerNotesFieldId = TestInventory.ContainerFieldId("LiPo Fireproof Bunker or Battery Cabinet", "Notes");

        Guid batteryTypeId = TestInventory.ItemTypeId("LiPo, Li-Ion and Smart Flight Batteries");
        Guid chemistryFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "Chemistry and cell count");
        Guid capacityFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "Capacity (mAh)");
        Guid energyFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "Energy (Wh)");
        Guid cRatingFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "C rating");
        Guid connectorFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "Connector");
        Guid cycleFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "Cycle count");
        Guid idFieldId = TestInventory.ItemFieldId("LiPo, Li-Ion and Smart Flight Batteries", "Battery ID");

        Guid bunkerId = await source.AddContainerAsync(
            "Flight Battery Bunker 1",
            ReservedContainers.MainId,
            bunkerTypeId,
            [
                TestInventory.Text(bunkerLabelFieldId, "LIPO-01"),
                TestInventory.Text(bunkerSpecFieldId, "EN 14470-1 90 min"),
                TestInventory.Text(bunkerVoltageFieldId, "3.85 V/cell"),
                TestInventory.Text(bunkerNotesFieldId, "Keep away from hangar bench"),
            ]);
        await source.AddItemAsync(
            "Tattu R-Line 6S 1300mAh",
            bunkerId,
            batteryTypeId,
            quantity: 4,
            fieldValues:
            [
                TestInventory.Text(chemistryFieldId, "6S LiPo"),
                TestInventory.Number(capacityFieldId, 1300),
                TestInventory.Number(energyFieldId, 28.86),
                TestInventory.Number(cRatingFieldId, 130),
                TestInventory.Text(connectorFieldId, "XT60"),
                TestInventory.Number(cycleFieldId, 18),
                TestInventory.Text(idFieldId, "BAT-6S-04"),
            ]);

        string exportPath = Path.Combine(source.Directory, "drones-uavs-submersibles.jsonl");
        ExportResult exported = await source.Exporter.ExportJsonLinesAsync(exportPath);
        Assert.True(exported.RecordCount > 0);

        await Db.Importer.ImportJsonLinesAsync(exportPath);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice importedBunkerChoice = Assert.Single(
            choices,
            choice => choice.Name == "Flight Battery Bunker 1");
        NodeDetails importedBunker = await Db.GetNodeAsync(importedBunkerChoice.Id);
        Assert.Equal("LiPo Fireproof Bunker or Battery Cabinet", importedBunker.TypeName);
        Assert.Equal(
            "lipo-safe",
            NodeIconKey.Resolve(NodeKind.Container, importedBunker.TypeName, importedBunker.Id, importedBunker.TypeIconKey));
        Assert.Equal("LIPO-01", importedBunker.FieldValues.Single(field => field.Name == "Label").TextValue);
        Assert.Equal("EN 14470-1 90 min", importedBunker.FieldValues.Single(field => field.Name == "Fire rating or spec").TextValue);
        Assert.Equal("3.85 V/cell", importedBunker.FieldValues.Single(field => field.Name == "Storage voltage target").TextValue);
        Assert.Equal("Keep away from hangar bench", importedBunker.FieldValues.Single(field => field.Name == "Notes").TextValue);

        NodeSummary importedBatterySummary = Assert.Single(await Db.Tree.GetChildrenAsync(importedBunker.Id));
        NodeDetails importedBattery = await Db.GetNodeAsync(importedBatterySummary.Id);
        Assert.Equal("Tattu R-Line 6S 1300mAh", importedBattery.Name);
        Assert.Equal("LiPo, Li-Ion and Smart Flight Batteries", importedBattery.TypeName);
        Assert.Equal(4, importedBattery.Quantity);
        Assert.Equal(
            "lipo-pack",
            NodeIconKey.Resolve(NodeKind.Item, importedBattery.TypeName, importedBattery.Id, importedBattery.TypeIconKey));
        Assert.Equal("6S LiPo", importedBattery.FieldValues.Single(field => field.Name == "Chemistry and cell count").TextValue);
        Assert.Equal(1300, importedBattery.FieldValues.Single(field => field.Name == "Capacity (mAh)").NumberValue);
        Assert.Equal(28.86, importedBattery.FieldValues.Single(field => field.Name == "Energy (Wh)").NumberValue);
        Assert.Equal(130, importedBattery.FieldValues.Single(field => field.Name == "C rating").NumberValue);
        Assert.Equal("XT60", importedBattery.FieldValues.Single(field => field.Name == "Connector").TextValue);
        Assert.Equal(18, importedBattery.FieldValues.Single(field => field.Name == "Cycle count").NumberValue);
        Assert.Equal("BAT-6S-04", importedBattery.FieldValues.Single(field => field.Name == "Battery ID").TextValue);
    }

    [Fact]
    public async Task ExternalProfile_JsonLinesRoundTripBetweenSharedExternalProfileDatabases_PreservesIdsAndAvoidsNameCollisions()
    {
        InventoryProfileCatalog catalog = await CreateOpticsLabCatalogAsync("optics-jsonl");
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);
        await using TestDatabase target = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);

        ContainerTypeDetails lensCaseType = Assert.Single(
            await source.Types.GetContainerTypesAsync(),
            type => type.Name == "Lens Case");
        ItemTypeDetails lensesType = Assert.Single(
            await source.Types.GetItemTypesAsync(),
            type => type.Name == "Lenses");

        Guid casePaddingFieldId = lensCaseType.Fields.Single(field => field.Name == "Foam insert").Id;
        Guid focalLengthFieldId = lensesType.Fields.Single(field => field.Name == "Focal length (mm)").Id;

        Guid caseId = await source.AddContainerAsync(
            "Prime Case",
            ReservedContainers.MainId,
            lensCaseType.Id,
            [TestInventory.Text(casePaddingFieldId, "Pluck foam")]);
        Guid lensId = await source.AddItemAsync(
            "50mm f/1.4",
            caseId,
            lensesType.Id,
            quantity: 2,
            fieldValues: [TestInventory.Number(focalLengthFieldId, 50)]);

        string exportPath = Path.Combine(source.Directory, "optics.jsonl");
        await source.Exporter.ExportJsonLinesAsync(exportPath);

        // The empty target already has the external profile seeded; import must treat
        // those external profile types as non-user data (preserveIds = true) and reuse
        // them without colliding on their names.
        await target.Importer.ImportJsonLinesAsync(exportPath);

        NodeDetails importedCase = await target.GetNodeAsync(caseId);
        Assert.Equal("Prime Case", importedCase.Name);
        Assert.Equal(lensCaseType.Id, importedCase.TypeId);
        Assert.Equal("box", importedCase.TypeIconKey);
        Assert.Equal(
            "Pluck foam",
            importedCase.FieldValues.Single(field => field.Name == "Foam insert").TextValue);

        NodeDetails importedLens = await target.GetNodeAsync(lensId);
        Assert.Equal("50mm f/1.4", importedLens.Name);
        Assert.Equal(lensesType.Id, importedLens.TypeId);
        Assert.Equal(caseId, importedLens.ParentContainerId);
        Assert.Equal("caliper", importedLens.TypeIconKey);
        Assert.Equal(
            50,
            importedLens.FieldValues.Single(field => field.Name == "Focal length (mm)").NumberValue);

        Assert.Single(await target.Types.GetContainerTypesAsync(), type => type.Name == "Lens Case");
        Assert.Single(await target.Types.GetItemTypesAsync(), type => type.Name == "Lenses");
    }

    [Fact]
    public async Task ExternalProfile_ExternalDatabaseImportBetweenSharedExternalProfileDatabases_PreservesIdsAndAvoidsNameCollisions()
    {
        InventoryProfileCatalog catalog = await CreateOpticsLabCatalogAsync("optics-db");
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);
        await using TestDatabase target = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);

        ContainerTypeDetails lensCaseType = Assert.Single(
            await source.Types.GetContainerTypesAsync(),
            type => type.Name == "Lens Case");
        ItemTypeDetails lensesType = Assert.Single(
            await source.Types.GetItemTypesAsync(),
            type => type.Name == "Lenses");

        Guid casePaddingFieldId = lensCaseType.Fields.Single(field => field.Name == "Foam insert").Id;
        Guid focalLengthFieldId = lensesType.Fields.Single(field => field.Name == "Focal length (mm)").Id;

        Guid caseId = await source.AddContainerAsync(
            "Telephoto Case",
            ReservedContainers.MainId,
            lensCaseType.Id,
            [TestInventory.Text(casePaddingFieldId, "Custom EVA")]);
        Guid lensId = await source.AddItemAsync(
            "200mm f/2.8",
            caseId,
            lensesType.Id,
            quantity: 1,
            fieldValues: [TestInventory.Number(focalLengthFieldId, 200)]);

        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);

        await target.Importer.ImportDatabaseAsync(source.DatabasePath);

        // External profile types seeded on the empty target do not mark HasUserData,
        // so user-created container and item IDs are preserved cleanly.
        NodeDetails importedCase = await target.GetNodeAsync(caseId);
        Assert.Equal("Telephoto Case", importedCase.Name);
        Assert.Equal(lensCaseType.Id, importedCase.TypeId);
        Assert.Equal(
            "Custom EVA",
            importedCase.FieldValues.Single(field => field.Name == "Foam insert").TextValue);

        NodeDetails importedLens = await target.GetNodeAsync(lensId);
        Assert.Equal("200mm f/2.8", importedLens.Name);
        Assert.Equal(lensesType.Id, importedLens.TypeId);
        Assert.Equal(caseId, importedLens.ParentContainerId);
        Assert.Equal(
            200,
            importedLens.FieldValues.Single(field => field.Name == "Focal length (mm)").NumberValue);

        Assert.Single(await target.Types.GetContainerTypesAsync(), type => type.Name == "Lens Case");
        Assert.Single(await target.Types.GetItemTypesAsync(), type => type.Name == "Lenses");
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
    }

    [Fact]
    public async Task GetDefaultProfileKeyAsync_SanitizesInvalidStoredKeyAndPreservesRemovedValidSlug()
    {
        // Bypass the SQLite CHECK constraint to simulate a crafted/corrupt database
        // holding an invalid value with ANSI control characters.
        await Db.ExecuteSqlIgnoringChecksAsync(
            $"UPDATE DatabaseSettings SET DefaultProfileKey = {"bad\u001b[31mkey"} WHERE Id = {DatabaseSettings.SingletonId};");

        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());

        // A valid slug for a removed external profile is preserved as-is so the UI
        // and APIs can surface it cleanly and let the user switch away.
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE DatabaseSettings SET DefaultProfileKey = {"removed-lab"} WHERE Id = {DatabaseSettings.SingletonId};");

        Assert.Equal("removed-lab", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task ExternalProfileWithCustomIcon_SeedsNamespacedIconKeyAndTypeServiceAcceptsLoadedAndRejectsUnknown()
    {
        InventoryProfileCatalog catalog = await CreateOpticsLabWithCustomIconCatalogAsync("optics-custom-icon");
        await using TestDatabase customDb = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);

        ItemTypeDetails prisms = Assert.Single(
            await customDb.Types.GetItemTypesAsync(),
            type => type.Name == "Prisms");
        Assert.False(prisms.IsBuiltIn);
        Assert.Equal("optics-lab/prism", prisms.IconKey);
        Assert.NotNull(prisms.ProfileKeys);
        Assert.Equal(["optics-lab"], prisms.ProfileKeys);

        ContainerTypeDetails vault = Assert.Single(
            await customDb.Types.GetContainerTypesAsync(),
            type => type.Name == "Optical Vault");
        Assert.False(vault.IsBuiltIn);
        Assert.Equal("optics-lab/prism", vault.IconKey);
        Assert.NotNull(vault.ProfileKeys);
        Assert.Equal(["optics-lab"], vault.ProfileKeys);

        // InventoryTypeService accepts the loaded external icon for new custom types.
        Guid customItemTypeId = await customDb.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Spectrometers",
            ItemKind.Equipment,
            [],
            IconKey: "optics-lab/prism"));
        ItemTypeDetails savedItemType = Assert.Single(
            await customDb.Types.GetItemTypesAsync(),
            type => type.Id == customItemTypeId);
        Assert.Equal("optics-lab/prism", savedItemType.IconKey);

        Guid customContainerTypeId = await customDb.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Prism Tray",
            [],
            IconKey: "optics-lab/prism"));
        ContainerTypeDetails savedContainerType = Assert.Single(
            await customDb.Types.GetContainerTypesAsync(),
            type => type.Id == customContainerTypeId);
        Assert.Equal("optics-lab/prism", savedContainerType.IconKey);

        // Unknown bare or uninstalled namespaced icon keys are rejected by SaveItemTypeAsync / SaveContainerTypeAsync.
        await Assert.ThrowsAsync<InventoryRuleException>(() => customDb.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Bad Bare Icon Item",
            ItemKind.Equipment,
            [],
            IconKey: "not-a-real-icon")));
        await Assert.ThrowsAsync<InventoryRuleException>(() => customDb.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Unloaded Profile Icon Item",
            ItemKind.Equipment,
            [],
            IconKey: "other-lab/prism")));
        await Assert.ThrowsAsync<InventoryRuleException>(() => customDb.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Bad Bare Icon Container",
            [],
            IconKey: "not-a-real-icon")));
        await Assert.ThrowsAsync<InventoryRuleException>(() => customDb.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Unloaded Profile Icon Container",
            [],
            IconKey: "other-lab/prism")));

        // A database without optics-lab loaded rejects "optics-lab/prism" when saving types.
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Missing Profile Icon Item",
            ItemKind.Equipment,
            [],
            IconKey: "optics-lab/prism")));
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Missing Profile Icon Container",
            [],
            IconKey: "optics-lab/prism")));
    }

    [Fact]
    public async Task CrossMachinePortability_JsonLinesAndExternalDbImportPreserveUninstalledExternalIconKeyAndRejectMalformedKeys()
    {
        InventoryProfileCatalog externalCatalog = await CreateOpticsLabWithCustomIconCatalogAsync("optics-portable");
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, externalCatalog);

        ContainerTypeDetails vaultType = Assert.Single(
            await source.Types.GetContainerTypesAsync(),
            type => type.Name == "Optical Vault");
        ItemTypeDetails prismsType = Assert.Single(
            await source.Types.GetItemTypesAsync(),
            type => type.Name == "Prisms");

        Guid vaultId = await source.AddContainerAsync("Bench Vault", ReservedContainers.MainId, vaultType.Id);
        Guid prismId = await source.AddItemAsync("BK7 Right-Angle Prism", vaultId, prismsType.Id, quantity: 4);

        string exportPath = Path.Combine(source.Directory, "optics-portable.jsonl");
        await source.Exporter.ExportJsonLinesAsync(exportPath);

        string exportedContent = await File.ReadAllTextAsync(exportPath);
        Assert.Contains("\"iconKey\":\"optics-lab/prism\"", exportedContent);

        // 1. JSONL import into a target whose catalog does NOT have optics-lab installed.
        await using TestDatabase jsonlTarget = await TestDatabase.CreateAsync(Clock);
        await jsonlTarget.Importer.ImportJsonLinesAsync(exportPath);

        ContainerTypeDetails jsonlVaultType = Assert.Single(
            await jsonlTarget.Types.GetContainerTypesAsync(),
            type => type.Name == "Optical Vault");
        Assert.Equal("optics-lab/prism", jsonlVaultType.IconKey);

        ItemTypeDetails jsonlPrismsType = Assert.Single(
            await jsonlTarget.Types.GetItemTypesAsync(),
            type => type.Name == "Prisms");
        Assert.Equal("optics-lab/prism", jsonlPrismsType.IconKey);

        NodeDetails jsonlVault = await jsonlTarget.GetNodeAsync(vaultId);
        Assert.Equal("optics-lab/prism", jsonlVault.TypeIconKey);

        NodeDetails jsonlPrism = await jsonlTarget.GetNodeAsync(prismId);
        Assert.Equal("optics-lab/prism", jsonlPrism.TypeIconKey);

        // 2. External DB import into a target whose catalog does NOT have optics-lab installed.
        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);
        await using TestDatabase dbTarget = await TestDatabase.CreateAsync(Clock);
        await dbTarget.Importer.ImportDatabaseAsync(source.DatabasePath);

        ContainerTypeDetails dbVaultType = Assert.Single(
            await dbTarget.Types.GetContainerTypesAsync(),
            type => type.Name == "Optical Vault");
        Assert.Equal("optics-lab/prism", dbVaultType.IconKey);

        ItemTypeDetails dbPrismsType = Assert.Single(
            await dbTarget.Types.GetItemTypesAsync(),
            type => type.Name == "Prisms");
        Assert.Equal("optics-lab/prism", dbPrismsType.IconKey);

        NodeDetails dbVault = await dbTarget.GetNodeAsync(vaultId);
        Assert.Equal("optics-lab/prism", dbVault.TypeIconKey);

        NodeDetails dbPrism = await dbTarget.GetNodeAsync(prismId);
        Assert.Equal("optics-lab/prism", dbPrism.TypeIconKey);
        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);

        // 3. Malformed or unknown bare icon keys are still rejected by ImportValidator.
        await using TestDatabase rejectTarget = await TestDatabase.CreateAsync(Clock);

        string unknownBarePath = Path.Combine(source.Directory, "bad-bare-icon.jsonl");
        await File.WriteAllTextAsync(
            unknownBarePath,
            exportedContent.Replace("\"iconKey\":\"optics-lab/prism\"", "\"iconKey\":\"not-a-real-icon\""));
        await Assert.ThrowsAsync<ImportException>(() => rejectTarget.Importer.ImportJsonLinesAsync(unknownBarePath));

        string traversalPath = Path.Combine(source.Directory, "bad-traversal-icon.jsonl");
        await File.WriteAllTextAsync(
            traversalPath,
            exportedContent.Replace("\"iconKey\":\"optics-lab/prism\"", "\"iconKey\":\"../evil\""));
        await Assert.ThrowsAsync<ImportException>(() => rejectTarget.Importer.ImportJsonLinesAsync(traversalPath));
    }

    [Fact]
    public async Task CrossMachinePortability_PopulatedTargetImportRemapsIdsAndPreservesUninstalledExternalIconKey()
    {
        InventoryProfileCatalog externalCatalog = await CreateOpticsLabWithCustomIconCatalogAsync("optics-populated-target");
        await using TestDatabase source = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, externalCatalog);

        Guid customItemTypeId = await source.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Custom Spectrometers",
            ItemKind.Equipment,
            [],
            IconKey: "optics-lab/prism"));
        Guid customContainerTypeId = await source.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Custom Prism Tray",
            [],
            IconKey: "optics-lab/prism"));

        Guid sourceTrayId = await source.AddContainerAsync(
            "Source Prism Tray",
            ReservedContainers.MainId,
            customContainerTypeId);
        Guid sourceItemId = await source.AddItemAsync(
            "UV Spectrometer",
            sourceTrayId,
            customItemTypeId,
            quantity: 3);

        string exportPath = Path.Combine(source.Directory, "optics-populated.jsonl");
        await source.Exporter.ExportJsonLinesAsync(exportPath);

        // 1. JSONL import into a populated target running on InventoryProfileCatalog.BuiltIn.
        await using TestDatabase jsonlTarget = await TestDatabase.CreateAsync(Clock);
        Guid existingJsonlShelfId = await jsonlTarget.AddContainerAsync("Existing Garage Shelf", ReservedContainers.MainId);
        Guid existingJsonlSoupId = await jsonlTarget.AddItemAsync("Existing Soup", existingJsonlShelfId, quantity: 6);

        ImportResult jsonlResult = await jsonlTarget.Importer.ImportJsonLinesAsync(exportPath);
        Assert.True(jsonlResult.Containers >= 1);
        Assert.True(jsonlResult.Items >= 1);

        Assert.Equal("Existing Garage Shelf", (await jsonlTarget.GetNodeAsync(existingJsonlShelfId)).Name);
        Assert.Equal("Existing Soup", (await jsonlTarget.GetNodeAsync(existingJsonlSoupId)).Name);

        ItemTypeDetails jsonlCustomItemType = Assert.Single(
            await jsonlTarget.Types.GetItemTypesAsync(),
            type => type.Name == "Custom Spectrometers");
        Assert.NotEqual(customItemTypeId, jsonlCustomItemType.Id);
        Assert.Equal("optics-lab/prism", jsonlCustomItemType.IconKey);

        ContainerTypeDetails jsonlCustomContainerType = Assert.Single(
            await jsonlTarget.Types.GetContainerTypesAsync(),
            type => type.Name == "Custom Prism Tray");
        Assert.NotEqual(customContainerTypeId, jsonlCustomContainerType.Id);
        Assert.Equal("optics-lab/prism", jsonlCustomContainerType.IconKey);

        ContainerChoice jsonlTrayChoice = Assert.Single(
            await jsonlTarget.Tree.GetContainerChoicesAsync(),
            choice => choice.Name == "Source Prism Tray");
        Assert.NotEqual(sourceTrayId, jsonlTrayChoice.Id);
        NodeDetails jsonlTray = await jsonlTarget.GetNodeAsync(jsonlTrayChoice.Id);
        Assert.Equal(jsonlCustomContainerType.Id, jsonlTray.TypeId);
        Assert.Equal("optics-lab/prism", jsonlTray.TypeIconKey);

        NodeSummary jsonlItemSummary = Assert.Single(await jsonlTarget.Tree.GetChildrenAsync(jsonlTray.Id));
        Assert.NotEqual(sourceItemId, jsonlItemSummary.Id);
        NodeDetails jsonlItem = await jsonlTarget.GetNodeAsync(jsonlItemSummary.Id);
        Assert.Equal("UV Spectrometer", jsonlItem.Name);
        Assert.Equal(3, jsonlItem.Quantity);
        Assert.Equal(jsonlCustomItemType.Id, jsonlItem.TypeId);
        Assert.Equal("optics-lab/prism", jsonlItem.TypeIconKey);

        // 2. External DB import into a populated target running on InventoryProfileCatalog.BuiltIn.
        string sourceBefore = await DatabaseSnapshot.CaptureAsync(source);
        await using TestDatabase dbTarget = await TestDatabase.CreateAsync(Clock);
        Guid existingDbRackId = await dbTarget.AddContainerAsync("Existing Basement Rack", ReservedContainers.MainId);
        Guid existingDbLightId = await dbTarget.AddItemAsync("Existing Flashlight", existingDbRackId, quantity: 2);

        ImportResult dbResult = await dbTarget.Importer.ImportDatabaseAsync(source.DatabasePath);
        Assert.True(dbResult.Containers >= 1);
        Assert.True(dbResult.Items >= 1);

        Assert.Equal("Existing Basement Rack", (await dbTarget.GetNodeAsync(existingDbRackId)).Name);
        Assert.Equal("Existing Flashlight", (await dbTarget.GetNodeAsync(existingDbLightId)).Name);

        ItemTypeDetails dbCustomItemType = Assert.Single(
            await dbTarget.Types.GetItemTypesAsync(),
            type => type.Name == "Custom Spectrometers");
        Assert.NotEqual(customItemTypeId, dbCustomItemType.Id);
        Assert.Equal("optics-lab/prism", dbCustomItemType.IconKey);

        ContainerTypeDetails dbCustomContainerType = Assert.Single(
            await dbTarget.Types.GetContainerTypesAsync(),
            type => type.Name == "Custom Prism Tray");
        Assert.NotEqual(customContainerTypeId, dbCustomContainerType.Id);
        Assert.Equal("optics-lab/prism", dbCustomContainerType.IconKey);

        ContainerChoice dbTrayChoice = Assert.Single(
            await dbTarget.Tree.GetContainerChoicesAsync(),
            choice => choice.Name == "Source Prism Tray");
        Assert.NotEqual(sourceTrayId, dbTrayChoice.Id);
        NodeDetails dbTray = await dbTarget.GetNodeAsync(dbTrayChoice.Id);
        Assert.Equal(dbCustomContainerType.Id, dbTray.TypeId);
        Assert.Equal("optics-lab/prism", dbTray.TypeIconKey);

        NodeSummary dbItemSummary = Assert.Single(await dbTarget.Tree.GetChildrenAsync(dbTray.Id));
        Assert.NotEqual(sourceItemId, dbItemSummary.Id);
        NodeDetails dbItem = await dbTarget.GetNodeAsync(dbItemSummary.Id);
        Assert.Equal("UV Spectrometer", dbItem.Name);
        Assert.Equal(3, dbItem.Quantity);
        Assert.Equal(dbCustomItemType.Id, dbItem.TypeId);
        Assert.Equal("optics-lab/prism", dbItem.TypeIconKey);

        await DatabaseSnapshot.AssertUnchangedAsync(source, sourceBefore);
    }

    private async Task<InventoryProfileCatalog> CreateOpticsLabCatalogAsync(string folderName)
    {
        string profilesDir = Path.Combine(Db.Directory, folderName);
        string opticsProfileDir = Path.Combine(profilesDir, "optics-lab");
        Directory.CreateDirectory(opticsProfileDir);
        await File.WriteAllTextAsync(Path.Combine(opticsProfileDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision lenses, optical filters, and protective cases.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Lenses",
                  "kind": "Equipment",
                  "displayOrder": 700,
                  "iconKey": "caliper",
                  "fields": [
                    { "name": "Focal length (mm)", "fieldType": "Number", "displayOrder": 0 }
                  ]
                }
              ],
              "containerTypes": [
                {
                  "name": "Lens Case",
                  "displayOrder": 700,
                  "iconKey": "box",
                  "fields": [
                    { "name": "Foam insert", "fieldType": "String", "displayOrder": 0 }
                  ]
                }
              ]
            }
            """);

        return InventoryProfileCatalog.Create(profilesDir);
    }

    [Fact]
    public async Task CreateAsync_SeedsMainContainerAsStorageWithStorageRoomTypeAcrossProfiles()
    {
        NodeDetails defaultMain = await Db.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", defaultMain.Name);
        Assert.Equal(BuiltInTypes.StorageRoomContainerTypeId, defaultMain.TypeId);
        Assert.Equal("Storage Room or Zone", defaultMain.TypeName);

        await using TestDatabase workshop = await TestDatabase.CreateWithProfileAsync("electronics-workshop");
        NodeDetails workshopMain = await workshop.GetNodeAsync(ReservedContainers.MainId);
        Assert.Equal("Storage", workshopMain.Name);
        Assert.Equal(BuiltInTypes.StorageRoomContainerTypeId, workshopMain.TypeId);
        Assert.Equal("Storage Room or Zone", workshopMain.TypeName);
    }

    private async Task<InventoryProfileCatalog> CreateOpticsLabWithCustomIconCatalogAsync(string folderName)
    {
        string profilesDir = Path.Combine(Db.Directory, folderName);
        string opticsProfileDir = Path.Combine(profilesDir, "optics-lab");
        string iconsDir = Path.Combine(opticsProfileDir, "icons");
        Directory.CreateDirectory(iconsDir);

        await File.WriteAllTextAsync(Path.Combine(iconsDir, "prism.json"), """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z"
            }
            """);

        await File.WriteAllTextAsync(Path.Combine(opticsProfileDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision prisms, optical vaults, and lenses.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Prisms",
                  "kind": "Equipment",
                  "displayOrder": 700,
                  "iconKey": "prism"
                }
              ],
              "containerTypes": [
                {
                  "name": "Optical Vault",
                  "displayOrder": 700,
                  "iconKey": "optics-lab/prism"
                }
              ]
            }
            """);

        return InventoryProfileCatalog.Create(profilesDir);
    }
}
