using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Services;
using InventoryManager.Mcp;
using InventoryManager.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace InventoryManager.Tests;

public sealed class McpServerTests : DatabaseTest
{
    private static readonly string[] ExpectedRemovedNotesFieldNames = ["Notes"];
    [Fact]
    public async Task ListTools_ExposesReadWriteAndTransferTools()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        IList<McpClientTool> tools = await host.Client.ListToolsAsync();

        string[] expected =
        [
            "get_workspace",
            "list_children",
            "get_node",
            "get_path",
            "search",
            "list_container_choices",
            "get_subtree_summary",
            "list_profiles",
            "set_default_profile",
            "list_item_types",
            "list_container_types",
            "create_container",
            "create_item",
            "update_container",
            "update_item",
            "move_container",
            "move_item",
            "duplicate_container",
            "duplicate_item",
            "save_item_type",
            "save_container_type",
            "delete_item_type",
            "delete_container_type",
            "delete_container",
            "delete_item",
            "export_jsonl",
            "import_jsonl",
            "import_database",
        ];

        Assert.Equal(
            expected.OrderBy(name => name, StringComparer.Ordinal),
            tools.Select(tool => tool.Name).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task GetWorkspace_ReportsOnlyTheFileNameAndReadOnly()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db, readOnly: true);

        CallToolResult result = await host.CallAsync("get_workspace");

        WorkspaceInfo info = McpTestHost.Read<WorkspaceInfo>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal(Path.GetFileName(Db.DatabasePath), info.DatabaseFileName);
        Assert.DoesNotContain(Db.Directory, McpTestHost.Text(result), StringComparison.OrdinalIgnoreCase);
        Assert.True(info.ReadOnly);
        Assert.NotEmpty(info.AppliedMigrations);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, info.DefaultProfileKey);
    }

    [Fact]
    public async Task GetWorkspace_ReportsTheDatabasesConfiguredDefaultProfileKey()
    {
        await Db.Profiles.SetDefaultProfileAsync("electronics-workshop");
        await using McpTestHost host = await McpTestHost.CreateAsync(Db, readOnly: true);

        CallToolResult result = await host.CallAsync("get_workspace");

        WorkspaceInfo info = McpTestHost.Read<WorkspaceInfo>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal("electronics-workshop", info.DefaultProfileKey);
    }

    [Fact]
    public async Task ListProfiles_ReturnsAllNineteenBuiltInProfilesAndTheDefaultProfileKey()
    {
        await Db.Profiles.SetDefaultProfileAsync("plumbers-storeroom");
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync("list_profiles");

        ProfileCatalogInfo catalog = McpTestHost.Read<ProfileCatalogInfo>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal("plumbers-storeroom", catalog.DefaultProfileKey);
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
    }

    [Fact]
    public async Task ListItemTypes_WithProfileKey_FiltersToMatchingProfilePlusContentAndCustomTypes()
    {
        Guid customId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Custom Sensor",
            ItemKind.Equipment,
            []));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult allResult = await host.CallAsync("list_item_types");
        ItemTypeDetails[] allTypes = McpTestHost.Read<ItemTypeDetails[]>(allResult);
        Assert.False(allResult.IsError ?? false);
        Assert.Contains(allTypes, type => type.Name == "Canned Food");
        Assert.Contains(allTypes, type => type.Name == "Resistors");
        Assert.Contains(allTypes, type => type.Id == customId);

        CallToolResult filteredResult = await host.CallAsync(
            "list_item_types",
            new Dictionary<string, object?> { ["profileKey"] = "electronics-workshop" });
        ItemTypeDetails[] filteredTypes = McpTestHost.Read<ItemTypeDetails[]>(filteredResult);
        Assert.False(filteredResult.IsError ?? false);
        Assert.Contains(filteredTypes, type => type.Name == "Resistors");
        Assert.Contains(filteredTypes, type => type.Id == customId);
        Assert.Contains(filteredTypes, type => type.Kind == ItemKind.Note);
        Assert.Contains(filteredTypes, type => type.Kind == ItemKind.List);
        Assert.Contains(filteredTypes, type => type.Kind == ItemKind.Attachment);
        Assert.DoesNotContain(filteredTypes, type => type.Name == "Canned Food");
        Assert.DoesNotContain(filteredTypes, type => type.Name == "Lumber and Timber");

        CallToolResult unknownResult = await host.CallAsync(
            "list_item_types",
            new Dictionary<string, object?> { ["profileKey"] = "unknown-profile" });
        Assert.True(unknownResult.IsError ?? false);
        ToolError error = McpTestHost.ReadError(unknownResult);
        Assert.Equal(ToolErrorCodes.InvalidRequest, error.Code);
        Assert.Contains("Unknown inventory profile", error.Message);
    }

    [Fact]
    public async Task ListContainerTypes_WithProfileKey_FiltersToMatchingProfilePlusCustomTypes()
    {
        Guid customId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Custom Locker",
            []));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult allResult = await host.CallAsync("list_container_types");
        ContainerTypeDetails[] allTypes = McpTestHost.Read<ContainerTypeDetails[]>(allResult);
        Assert.False(allResult.IsError ?? false);
        Assert.Contains(allTypes, type => type.Name == "Electrostatic Bag (ESD)");
        Assert.Contains(allTypes, type => type.Name == "Pipe Rack");
        Assert.Contains(allTypes, type => type.Id == customId);

        CallToolResult filteredResult = await host.CallAsync(
            "list_container_types",
            new Dictionary<string, object?> { ["profileKey"] = "plumbers-storeroom" });
        ContainerTypeDetails[] filteredTypes = McpTestHost.Read<ContainerTypeDetails[]>(filteredResult);
        Assert.False(filteredResult.IsError ?? false);
        Assert.Contains(filteredTypes, type => type.Name == "Pipe Rack");
        Assert.Contains(filteredTypes, type => type.Name == "Box");
        Assert.Contains(filteredTypes, type => type.Id == customId);
        Assert.DoesNotContain(filteredTypes, type => type.Name == "Electrostatic Bag (ESD)");
        Assert.DoesNotContain(filteredTypes, type => type.Name == "Lumber Rack");

        CallToolResult unknownResult = await host.CallAsync(
            "list_container_types",
            new Dictionary<string, object?> { ["profileKey"] = "unknown-profile" });
        Assert.True(unknownResult.IsError ?? false);
        ToolError error = McpTestHost.ReadError(unknownResult);
        Assert.Equal(ToolErrorCodes.InvalidRequest, error.Code);
        Assert.Contains("Unknown inventory profile", error.Message);
    }

    [Fact]
    public async Task SetDefaultProfile_UpdatesDefaultProfileAndRejectsUnknownKeys()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult updateResult = await host.CallAsync(
            "set_default_profile",
            new Dictionary<string, object?> { ["profileKey"] = "electronics-workshop" });

        DatabaseProfileInfo updated = McpTestHost.Read<DatabaseProfileInfo>(updateResult);
        Assert.False(updateResult.IsError ?? false);
        Assert.Equal("electronics-workshop", updated.DefaultProfileKey);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());

        CallToolResult listResult = await host.CallAsync("list_profiles");
        Assert.Equal("electronics-workshop", McpTestHost.Read<ProfileCatalogInfo>(listResult).DefaultProfileKey);

        CallToolResult unknownResult = await host.CallAsync(
            "set_default_profile",
            new Dictionary<string, object?> { ["profileKey"] = "does-not-exist" });
        Assert.True(unknownResult.IsError ?? false);
        ToolError error = McpTestHost.ReadError(unknownResult);
        Assert.Equal(ToolErrorCodes.InvalidRequest, error.Code);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task SetDefaultProfile_UnderReadOnly_FailsWithReadOnlyErrorAndLeavesProfileUnchanged()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db, readOnly: true);

        CallToolResult result = await host.CallAsync(
            "set_default_profile",
            new Dictionary<string, object?> { ["profileKey"] = "woodworking-carpentry" });

        Assert.True(result.IsError ?? false);
        ToolError error = McpTestHost.ReadError(result);
        Assert.Equal(ToolErrorCodes.ReadOnly, error.Code);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task RemovedExternalProfile_IsReportedByWorkspaceAndListProfilesAndCanBeSwitched()
    {
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE DatabaseSettings SET DefaultProfileKey = {"removed-lab"} WHERE Id = {DatabaseSettings.SingletonId};");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult workspaceResult = await host.CallAsync("get_workspace");
        Assert.False(workspaceResult.IsError ?? false);
        Assert.Equal("removed-lab", McpTestHost.Read<WorkspaceInfo>(workspaceResult).DefaultProfileKey);

        CallToolResult profilesResult = await host.CallAsync("list_profiles");
        Assert.False(profilesResult.IsError ?? false);
        Assert.Equal("removed-lab", McpTestHost.Read<ProfileCatalogInfo>(profilesResult).DefaultProfileKey);

        CallToolResult switchResult = await host.CallAsync(
            "set_default_profile",
            new Dictionary<string, object?> { ["profileKey"] = "electronics-workshop" });
        Assert.False(switchResult.IsError ?? false);
        Assert.Equal("electronics-workshop", McpTestHost.Read<DatabaseProfileInfo>(switchResult).DefaultProfileKey);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task ListChildren_OfRoot_ReturnsTheMainContainerAndUnallocated()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "list_children",
            new Dictionary<string, object?> { ["containerId"] = ReservedContainers.RootId });

        NodeSummary[] children = McpTestHost.Read<NodeSummary[]>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal(
            new[] { ReservedContainers.MainId, ReservedContainers.UnallocatedId }.OrderBy(id => id),
            children.Select(child => child.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task CreateContainerThenItem_AreReachableThroughSearchAndPath()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult createdContainer = await host.CallAsync(
            "create_container",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    name = "Top Shelf",
                    containerTypeId = TestInventory.ShelfContainerTypeId,
                    parentContainerId = ReservedContainers.MainId,
                    fieldValues = Array.Empty<object>(),
                },
            });

        NodeLocation shelf = McpTestHost.Read<NodeLocation>(createdContainer);
        Assert.False(createdContainer.IsError ?? false);

        CallToolResult createdItem = await host.CallAsync(
            "create_item",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    name = "Rice",
                    itemTypeId = TestInventory.DryGoodsTypeId,
                    containerId = shelf.Id,
                    quantity = 2.5,
                    expiryDate = "2030-06-01",
                    maintenanceDate = (string?)null,
                    fieldValues = new[]
                    {
                        new
                        {
                            fieldDefinitionId = TestInventory.DryGoodsBrandFieldId,
                            numberValue = (double?)null,
                            textValue = "Sunrise",
                        },
                    },
                },
            });

        NodeLocation rice = McpTestHost.Read<NodeLocation>(createdItem);
        Assert.False(createdItem.IsError ?? false);

        CallToolResult nodeResult = await host.CallAsync(
            "get_node",
            new Dictionary<string, object?> { ["nodeId"] = rice.Id });

        NodeDetails riceDetails = McpTestHost.Read<NodeDetails>(nodeResult);
        Assert.Equal("Sunrise", Assert.Single(riceDetails.FieldValues).TextValue);

        CallToolResult pathResult = await host.CallAsync(
            "get_path",
            new Dictionary<string, object?> { ["nodeId"] = rice.Id });

        ContainerPathNode[] path = McpTestHost.Read<ContainerPathNode[]>(pathResult);
        Assert.Equal("Top Shelf", path[^1].Name);

        CallToolResult searchResult = await host.CallAsync(
            "search",
            new Dictionary<string, object?> { ["query"] = "rice" });

        InventorySearchPayload search = McpTestHost.Read<InventorySearchPayload>(searchResult);
        Assert.Contains(rice.Id, search.MatchIds);
        Assert.Contains(search.Nodes, node => node.Id == shelf.Id);
    }

    [Fact]
    public async Task UpdateItem_RenameOnly_PreservesQuantityDatesAndFieldValues()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            quantity: 4,
            expiryDate: new DateOnly(2030, 1, 2),
            maintenanceDate: new DateOnly(2031, 3, 4),
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Number(TestInventory.NetWeightFieldId, 0.4),
            ]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new { id = itemId, name = "Renamed beans" },
            });

        NodeDetails updated = McpTestHost.Read<NodeDetails>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal("Renamed beans", updated.Name);
        Assert.Equal(4, updated.Quantity);
        Assert.Equal(new DateOnly(2030, 1, 2), updated.ExpiryDate);
        Assert.Equal(new DateOnly(2031, 3, 4), updated.MaintenanceDate);
        Assert.Equal(2, updated.FieldValues.Count);
        Assert.Equal("Acme", updated.FieldValues.Single(value => value.Name == "Brand").TextValue);
        Assert.Equal(0.4, updated.FieldValues.Single(value => value.Name == "Net weight (kg)").NumberValue);
    }

    [Fact]
    public async Task UpdateItem_WithoutAMinimumQuantity_PreservesTheStoredValue()
    {
        // The MCP update request carries no minimum, so the service must keep the
        // stored value rather than clear it.
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 2, minimumQuantity: 7);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new { id = itemId, name = "Renamed beans" },
            });

        NodeDetails updated = McpTestHost.Read<NodeDetails>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal("Renamed beans", updated.Name);
        Assert.Equal(7, updated.MinimumQuantity);
    }

    [Fact]
    public async Task UpdateItem_AddingOneField_KeepsEveryOtherValue()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Text(TestInventory.NotesFieldId, "Keep dry"),
            ]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    id = itemId,
                    fieldValues = new[]
                    {
                        new
                        {
                            fieldDefinitionId = TestInventory.NetWeightFieldId,
                            numberValue = (double?)0.5,
                            textValue = (string?)null,
                        },
                    },
                },
            });

        NodeDetails updated = McpTestHost.Read<NodeDetails>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal(3, updated.FieldValues.Count);
        Assert.Equal("Acme", updated.FieldValues.Single(value => value.Name == "Brand").TextValue);
        Assert.Equal("Keep dry", updated.FieldValues.Single(value => value.Name == "Notes").TextValue);
        Assert.Equal(0.5, updated.FieldValues.Single(value => value.Name == "Net weight (kg)").NumberValue);
    }

    [Fact]
    public async Task UpdateItem_RemovingOneDefinition_RemovesOnlyThatValue()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Number(TestInventory.NetWeightFieldId, 0.4),
                TestInventory.Text(TestInventory.NotesFieldId, "Keep dry"),
            ]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    id = itemId,
                    removeFieldDefinitionIds = new[] { TestInventory.BrandFieldId },
                },
            });

        NodeDetails updated = McpTestHost.Read<NodeDetails>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal(2, updated.FieldValues.Count);
        Assert.DoesNotContain(updated.FieldValues, value => value.Name == "Brand");
        Assert.Contains(updated.FieldValues, value => value.Name == "Notes");
    }

    [Fact]
    public async Task UpdateItem_RetypeWithoutConfirmation_IsRejected_AndWithConfirmationSucceeds()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult rejected = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    id = itemId,
                    itemTypeId = TestInventory.LightingTypeId,
                },
            });

        Assert.True(rejected.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(rejected).Code);
        Assert.Equal(TestInventory.CannedFoodTypeId, (await Db.GetNodeAsync(itemId)).TypeId);

        CallToolResult confirmed = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    id = itemId,
                    itemTypeId = TestInventory.LightingTypeId,
                    confirmTypeChange = true,
                    fieldValues = new[]
                    {
                        new
                        {
                            fieldDefinitionId = TestInventory.LightingModelFieldId,
                            numberValue = (double?)null,
                            textValue = "Lamp",
                        },
                    },
                },
            });

        NodeDetails updated = McpTestHost.Read<NodeDetails>(confirmed);

        Assert.False(confirmed.IsError ?? false);
        Assert.Equal(TestInventory.LightingTypeId, updated.TypeId);
        Assert.Equal("Lamp", Assert.Single(updated.FieldValues).TextValue);
    }

    [Fact]
    public async Task UpdateItem_WithAnEmptyIdOrConflictingFieldChange_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult emptyId = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new { id = Guid.Empty, name = "Renamed" },
            });

        Assert.True(emptyId.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(emptyId).Code);

        CallToolResult conflicting = await host.CallAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    id = itemId,
                    fieldValues = new[]
                    {
                        new
                        {
                            fieldDefinitionId = TestInventory.BrandFieldId,
                            numberValue = (double?)null,
                            textValue = "Replaced",
                        },
                    },
                    removeFieldDefinitionIds = new[] { TestInventory.BrandFieldId },
                },
            });

        Assert.True(conflicting.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(conflicting).Code);
        Assert.Equal("Beans", (await Db.GetNodeAsync(itemId)).Name);
        Assert.Equal("Acme", Assert.Single((await Db.GetNodeAsync(itemId)).FieldValues).TextValue);
    }

    [Fact]
    public async Task UpdateContainer_RenameOnly_PreservesParentTypeAndFieldValues()
    {
        Guid containerId = await Db.AddContainerAsync(
            "Old box",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BoxLabelFieldId, "B-1")]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "update_container",
            new Dictionary<string, object?>
            {
                ["request"] = new { id = containerId, name = "New box" },
            });

        NodeDetails updated = McpTestHost.Read<NodeDetails>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal("New box", updated.Name);
        Assert.Equal(ReservedContainers.MainId, updated.ParentContainerId);
        Assert.Equal(TestInventory.BoxContainerTypeId, updated.TypeId);
        Assert.Equal("B-1", Assert.Single(updated.FieldValues).TextValue);
    }

    [Fact]
    public async Task MoveItem_MovesToTheTarget_AndAnUnknownTargetIsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult rejected = await host.CallAsync(
            "move_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["newContainerId"] = Guid.NewGuid(),
            });

        Assert.True(rejected.IsError);
        Assert.Equal(ReservedContainers.UnallocatedId, await Db.GetContainerOfItemAsync(itemId));

        CallToolResult moved = await host.CallAsync(
            "move_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["newContainerId"] = target,
            });

        Assert.False(moved.IsError ?? false);
        Assert.Equal(target, await Db.GetContainerOfItemAsync(itemId));
    }

    [Fact]
    public async Task DuplicateContainer_CopiesTheSubtree_AndSystemContainersAreRejected()
    {
        Guid source = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", source);
        Guid nested = await Db.AddContainerAsync("Nested", source);
        await Db.AddItemAsync("Rice", nested);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult duplicated = await host.CallAsync(
            "duplicate_container",
            new Dictionary<string, object?> { ["containerId"] = source });

        NodeLocation copy = McpTestHost.Read<NodeLocation>(duplicated);
        Assert.False(duplicated.IsError ?? false);
        Assert.NotEqual(source, copy.Id);
        Assert.Equal(7, await Db.CountContainersAsync());
        Assert.Equal(4, await Db.CountItemsAsync());

        CallToolResult rejected = await host.CallAsync(
            "duplicate_container",
            new Dictionary<string, object?> { ["containerId"] = ReservedContainers.MainId });

        Assert.True(rejected.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(rejected).Code);
    }

    [Fact]
    public async Task DuplicateItem_CopiesValuesIntoTheSameContainer()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult duplicated = await host.CallAsync(
            "duplicate_item",
            new Dictionary<string, object?> { ["itemId"] = itemId });

        NodeLocation copy = McpTestHost.Read<NodeLocation>(duplicated);
        NodeDetails copyDetails = await Db.GetNodeAsync(copy.Id);

        Assert.False(duplicated.IsError ?? false);
        Assert.NotEqual(itemId, copy.Id);
        Assert.Equal("Beans", copyDetails.Name);
        Assert.Equal("Acme", Assert.Single(copyDetails.FieldValues).TextValue);
        Assert.Equal(ReservedContainers.MainId, copyDetails.ParentContainerId);

        CallToolResult customDuplicated = await host.CallAsync(
            "duplicate_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["newName"] = "Spare Beans",
            });

        NodeLocation customCopy = McpTestHost.Read<NodeLocation>(customDuplicated);
        Assert.False(customDuplicated.IsError ?? false);
        Assert.NotEqual(itemId, customCopy.Id);
        Assert.Equal("Spare Beans", (await Db.GetNodeAsync(customCopy.Id)).Name);
    }

    [Fact]
    public async Task DeleteItem_RequiresConfirmationAndMatchingName()
    {
        Guid itemId = await Db.AddItemAsync("Doomed", ReservedContainers.MainId);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult unconfirmed = await host.CallAsync(
            "delete_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["confirm"] = false,
                ["expectedName"] = "Doomed",
            });

        Assert.True(unconfirmed.IsError);
        Assert.Equal(ToolErrorCodes.ConfirmationRequired, McpTestHost.ReadError(unconfirmed).Code);

        CallToolResult missingName = await host.CallAsync(
            "delete_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["confirm"] = true,
            });

        Assert.True(missingName.IsError);
        Assert.NotNull(await Db.Tree.GetNodeAsync(itemId));

        CallToolResult wrongName = await host.CallAsync(
            "delete_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["confirm"] = true,
                ["expectedName"] = "Something else",
            });

        Assert.True(wrongName.IsError);
        Assert.Equal(ToolErrorCodes.NameMismatch, McpTestHost.ReadError(wrongName).Code);
        Assert.NotNull(await Db.Tree.GetNodeAsync(itemId));

        CallToolResult deleted = await host.CallAsync(
            "delete_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["confirm"] = true,
                ["expectedName"] = "Doomed",
            });

        Assert.False(deleted.IsError ?? false);
        Assert.Null(await Db.Tree.GetNodeAsync(itemId));
    }

    [Fact]
    public async Task DeleteContainer_RequiresConfirmationAndMatchingName()
    {
        Guid containerId = await Db.AddContainerAsync("Doomed", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult unconfirmed = await host.CallAsync(
            "delete_container",
            new Dictionary<string, object?>
            {
                ["containerId"] = containerId,
                ["confirm"] = false,
                ["expectedName"] = "Doomed",
            });

        Assert.True(unconfirmed.IsError);
        Assert.Equal(ToolErrorCodes.ConfirmationRequired, McpTestHost.ReadError(unconfirmed).Code);

        CallToolResult wrongName = await host.CallAsync(
            "delete_container",
            new Dictionary<string, object?>
            {
                ["containerId"] = containerId,
                ["mode"] = "reparentChildren",
                ["confirm"] = true,
                ["expectedName"] = "Something else",
            });

        Assert.True(wrongName.IsError);
        Assert.Equal(ToolErrorCodes.NameMismatch, McpTestHost.ReadError(wrongName).Code);
        Assert.NotNull(await Db.Tree.GetNodeAsync(containerId));

        CallToolResult deleted = await host.CallAsync(
            "delete_container",
            new Dictionary<string, object?>
            {
                ["containerId"] = containerId,
                ["mode"] = "reparentChildren",
                ["confirm"] = true,
                ["expectedName"] = "Doomed",
            });

        DeletedContainer deletedResult = McpTestHost.Read<DeletedContainer>(deleted);

        Assert.False(deleted.IsError ?? false);
        Assert.Equal(containerId, deletedResult.Id);
        Assert.Null(await Db.Tree.GetNodeAsync(containerId));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("deleteContents,reparentChildren")]
    public async Task DeleteContainer_RejectsNumericOrCombinedModes(string mode)
    {
        Guid containerId = await Db.AddContainerAsync("Doomed", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "delete_container",
            new Dictionary<string, object?>
            {
                ["containerId"] = containerId,
                ["mode"] = mode,
                ["confirm"] = true,
                ["expectedName"] = "Doomed",
            });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        Assert.NotNull(await Db.Tree.GetNodeAsync(containerId));
    }

    [Fact]
    public async Task DeleteContainer_WithDeleteContents_ReturnsTheResolvedCounts()
    {
        Guid containerId = await Db.AddContainerAsync("Doomed", ReservedContainers.MainId);
        Guid nested = await Db.AddContainerAsync("Nested", containerId);
        await Db.AddItemAsync("Beans", containerId);
        await Db.AddItemAsync("Rice", nested);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "delete_container",
            new Dictionary<string, object?>
            {
                ["containerId"] = containerId,
                ["mode"] = " deleteContents ",
                ["confirm"] = true,
                ["expectedName"] = "Doomed",
            });

        DeletedContainer deleted = McpTestHost.Read<DeletedContainer>(result);

        Assert.False(result.IsError ?? false);
        Assert.Equal(2, deleted.Result.DeletedContainers);
        Assert.Equal(2, deleted.Result.DeletedItems);
        Assert.Equal(0, deleted.Result.ReparentedContainers);
        Assert.Equal(0, deleted.Result.ReparentedItems);
        Assert.Null(await Db.Tree.GetNodeAsync(nested));
    }

    [Fact]
    public async Task GetNode_ForAnUnknownId_ReturnsNotFound()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "get_node",
            new Dictionary<string, object?> { ["nodeId"] = Guid.NewGuid() });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.NotFound, McpTestHost.ReadError(result).Code);
    }

    [Fact]
    public async Task SaveItemType_AppearsInTheTypeList()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult saved = await host.CallAsync(
            "save_item_type",
            new Dictionary<string, object?>
            {
                ["request"] = new
                {
                    name = "Homebrew",
                    kind = "Food",
                    fields = new[]
                    {
                        new
                        {
                            name = "ABV",
                            fieldType = "Number",
                            isRequired = false,
                            displayOrder = 0,
                            helpText = (string?)null,
                        },
                    },
                },
            });

        SavedType type = McpTestHost.Read<SavedType>(saved);
        Assert.False(saved.IsError ?? false);
        Assert.Empty(type.RemovedFieldNames);

        CallToolResult listed = await host.CallAsync("list_item_types");
        ItemTypeDetails[] types = McpTestHost.Read<ItemTypeDetails[]>(listed);

        ItemTypeDetails created = Assert.Single(types, itemType => itemType.Id == type.Id);
        Assert.Equal("Homebrew", created.Name);
        Assert.Equal("ABV", Assert.Single(created.Fields).Name);
    }

    [Fact]
    public async Task SaveItemType_RemovingAFieldWithoutEchoingIt_FailsAndDeletesNothing()
    {
        Guid typeId = await CreateTwoFieldItemTypeAsync();
        ItemTypeDetails before = await GetItemTypeAsync(typeId);
        FieldDefinitionDetails kept = Assert.Single(before.Fields, field => field.Name == "ABV");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        // The echo is missing: the save would delete "Notes" and its values.
        CallToolResult missingEcho = await SaveTypeKeepingOnlyAsync(host, typeId, kept, confirm: true);

        Assert.True(missingEcho.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(missingEcho).Code);
        Assert.Equal(2, (await GetItemTypeAsync(typeId)).Fields.Count);

        CallToolResult wrongNames = await SaveTypeKeepingOnlyAsync(
            host,
            typeId,
            kept,
            confirm: true,
            expectedRemovedFieldNames: ["Something else"]);

        Assert.True(wrongNames.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(wrongNames).Code);
        Assert.Equal(2, (await GetItemTypeAsync(typeId)).Fields.Count);

        // The names match, so the removal is allowed and reported.
        CallToolResult confirmed = await SaveTypeKeepingOnlyAsync(
            host,
            typeId,
            kept,
            confirm: true,
            expectedRemovedFieldNames: ["notes"]);

        SavedType saved = McpTestHost.Read<SavedType>(confirmed);

        Assert.False(confirmed.IsError ?? false);
        Assert.Equal(["Notes"], saved.RemovedFieldNames);
        ItemTypeDetails after = await GetItemTypeAsync(typeId);
        FieldDefinitionDetails remaining = Assert.Single(after.Fields);
        Assert.Equal("ABV", remaining.Name);
    }

    [Fact]
    public async Task SaveItemType_AddingAndRenamingFields_NeedsNoRemovalEcho()
    {
        Guid typeId = await CreateTwoFieldItemTypeAsync();
        ItemTypeDetails before = await GetItemTypeAsync(typeId);
        FieldDefinitionDetails abv = Assert.Single(before.Fields, field => field.Name == "ABV");
        FieldDefinitionDetails notes = Assert.Single(before.Fields, field => field.Name == "Notes");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "save_item_type",
            Args(
                ("request", new
                {
                    id = typeId,
                    name = "Homebrew",
                    kind = "Food",
                    fields = new object[]
                    {
                        new
                        {
                            id = (Guid?)abv.Id,
                            name = "Strength (ABV)",
                            fieldType = "Number",
                            isRequired = false,
                            displayOrder = 0,
                            helpText = (string?)null,
                        },
                        new
                        {
                            id = (Guid?)notes.Id,
                            name = notes.Name,
                            fieldType = "Text",
                            isRequired = false,
                            displayOrder = 1,
                            helpText = (string?)null,
                        },
                        new
                        {
                            id = (Guid?)null,
                            name = "Batch",
                            fieldType = "String",
                            isRequired = false,
                            displayOrder = 2,
                            helpText = (string?)null,
                        },
                    },
                })));

        SavedType saved = McpTestHost.Read<SavedType>(result);

        Assert.False(result.IsError ?? false);
        Assert.Empty(saved.RemovedFieldNames);

        ItemTypeDetails after = await GetItemTypeAsync(typeId);
        Assert.Equal(3, after.Fields.Count);
        Assert.Contains(after.Fields, field => field.Name == "Strength (ABV)");
        Assert.Equal(abv.Id, Assert.Single(after.Fields, field => field.Name == "Strength (ABV)").Id);
    }

    [Fact]
    public async Task SaveItemType_WhenAFieldIsAddedBetweenTheReadAndTheSave_RejectsTheSaveAndKeepsTheField()
    {
        Guid typeId = await CreateTwoFieldItemTypeAsync();
        ItemTypeDetails stored = await GetItemTypeAsync(typeId);
        FieldDefinitionDetails abv = Assert.Single(stored.Fields, field => field.Name == "ABV");
        FieldDefinitionDetails notes = Assert.Single(stored.Fields, field => field.Name == "Notes");

        Guid itemId = await Db.AddItemAsync(
            "Stout",
            typeId: typeId,
            fieldValues: [TestInventory.Text(notes.Id, "Coffee and chocolate")]);

        // A second writer adds "Batch" after the tool reads the catalogue but
        // before the service writes, so the removal the caller approved ("Notes")
        // is no longer the removal the save would perform.
        RacingFieldTypeService types = new(new InventoryTypeService(Db.Contexts), typeId, "Batch");
        InventoryTypeTools tools = new(
            types,
            new ToolExecutor(new McpHostOptions(ReadOnly: false), NullLogger<ToolExecutor>.Instance));

        CallToolResult result = await tools.SaveItemTypeAsync(
            new SaveItemTypeRequest(
                typeId,
                "Homebrew",
                ItemKind.Food,
                [new FieldDefinitionRequest(abv.Id, "ABV", FieldType.Number, false, 0, null)],
                ConfirmRemoveFields: true),
            expectedRemovedFieldNames: ["Notes"]);

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);

        ItemTypeDetails after = await GetItemTypeAsync(typeId);
        Assert.Equal(["ABV", "Notes", "Batch"], after.Fields.Select(field => field.Name).ToArray());
        Assert.Equal("Coffee and chocolate", Assert.Single((await Db.GetNodeAsync(itemId)).FieldValues).TextValue);
    }

    [Fact]
    public async Task Host_WithoutClientArguments_StillServesTools_AndLogsAtWarningOrAbove()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        ILogger<ToolExecutor> logger = host.Services.GetRequiredService<ILogger<ToolExecutor>>();

        // The host is built with no argument array, so a client cannot raise the
        // verbosity through configuration keys. Only warnings and worse are kept.
        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.True(logger.IsEnabled(LogLevel.Warning));

        WorkspaceInfo info = McpTestHost.Read<WorkspaceInfo>(await host.CallAsync("get_workspace"));
        Assert.Equal(Path.GetFileName(Db.DatabasePath), info.DatabaseFileName);
    }

    [Fact]
    public async Task DeleteItemType_RequiresTheExactCurrentName()
    {
        Guid typeId = await CreateTwoFieldItemTypeAsync();

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult missingName = await host.CallAsync(
            "delete_item_type",
            Args(("itemTypeId", typeId), ("confirm", true)));

        Assert.True(missingName.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(missingName).Code);
        Assert.NotNull(await GetItemTypeOrNullAsync(typeId));

        CallToolResult wrongName = await host.CallAsync(
            "delete_item_type",
            Args(("itemTypeId", typeId), ("confirm", true), ("expectedName", "Something else")));

        Assert.True(wrongName.IsError);
        Assert.Equal(ToolErrorCodes.NameMismatch, McpTestHost.ReadError(wrongName).Code);
        Assert.NotNull(await GetItemTypeOrNullAsync(typeId));

        CallToolResult deleted = await host.CallAsync(
            "delete_item_type",
            Args(("itemTypeId", typeId), ("confirm", true), ("expectedName", "Homebrew")));

        Assert.False(deleted.IsError ?? false);
        Assert.Null(await GetItemTypeOrNullAsync(typeId));
    }

    [Fact]
    public async Task DeleteContainerType_RequiresTheExactCurrentName()
    {
        Guid typeId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Sample tray",
            [new FieldDefinitionRequest(null, "Label", FieldType.String, false, 0, null)]));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult wrongName = await host.CallAsync(
            "delete_container_type",
            Args(("containerTypeId", typeId), ("confirm", true), ("expectedName", "Box")));

        Assert.True(wrongName.IsError);
        Assert.Equal(ToolErrorCodes.NameMismatch, McpTestHost.ReadError(wrongName).Code);
        Assert.NotNull(await GetContainerTypeOrNullAsync(typeId));

        CallToolResult deleted = await host.CallAsync(
            "delete_container_type",
            Args(("containerTypeId", typeId), ("confirm", true), ("expectedName", "Sample tray")));

        Assert.False(deleted.IsError ?? false);
        Assert.Null(await GetContainerTypeOrNullAsync(typeId));
    }

    [Fact]
    public async Task SaveContainerType_RemovingAFieldWithoutEchoingIt_FailsAndDeletesNothing()
    {
        Guid typeId = await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Sample tray",
            [
                new FieldDefinitionRequest(null, "Label", FieldType.String, false, 0, null),
                new FieldDefinitionRequest(null, "Notes", FieldType.Text, false, 1, null),
            ]));
        ContainerTypeDetails before = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Id == typeId);
        FieldDefinitionDetails label = Assert.Single(before.Fields, field => field.Name == "Label");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult missingEcho = await host.CallAsync(
            "save_container_type",
            Args(
                ("request", new
                {
                    id = typeId,
                    name = "Sample tray",
                    fields = new object[]
                    {
                        new
                        {
                            id = (Guid?)label.Id,
                            name = label.Name,
                            fieldType = "String",
                            isRequired = false,
                            displayOrder = 0,
                            helpText = (string?)null,
                        },
                    },
                    confirmRemoveFields = true,
                })));

        Assert.True(missingEcho.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(missingEcho).Code);
        Assert.Equal(
            2,
            Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Id == typeId).Fields.Count);

        CallToolResult confirmed = await host.CallAsync(
            "save_container_type",
            Args(
                ("request", new
                {
                    id = typeId,
                    name = "Sample tray",
                    fields = new object[]
                    {
                        new
                        {
                            id = (Guid?)label.Id,
                            name = label.Name,
                            fieldType = "String",
                            isRequired = false,
                            displayOrder = 0,
                            helpText = (string?)null,
                        },
                    },
                    confirmRemoveFields = true,
                }),
                ("expectedRemovedFieldNames", ExpectedRemovedNotesFieldNames)));

        SavedType saved = McpTestHost.Read<SavedType>(confirmed);

        Assert.False(confirmed.IsError ?? false);
        Assert.Equal(["Notes"], saved.RemovedFieldNames);
        Assert.Single(
            Assert.Single(await Db.Types.GetContainerTypesAsync(), type => type.Id == typeId).Fields);
    }

    private async Task<Guid> CreateTwoFieldItemTypeAsync() =>
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(null, "ABV", FieldType.Number, false, 0, null),
                new FieldDefinitionRequest(null, "Notes", FieldType.Text, false, 1, null),
            ]));

    private async Task<ItemTypeDetails> GetItemTypeAsync(Guid typeId) =>
        Assert.Single(await Db.Types.GetItemTypesAsync(), type => type.Id == typeId);

    private async Task<ItemTypeDetails?> GetItemTypeOrNullAsync(Guid typeId) =>
        (await Db.Types.GetItemTypesAsync()).SingleOrDefault(type => type.Id == typeId);

    private async Task<ContainerTypeDetails?> GetContainerTypeOrNullAsync(Guid typeId) =>
        (await Db.Types.GetContainerTypesAsync()).SingleOrDefault(type => type.Id == typeId);

    private static async Task<CallToolResult> SaveTypeKeepingOnlyAsync(
        McpTestHost host,
        Guid typeId,
        FieldDefinitionDetails kept,
        bool confirm,
        IReadOnlyList<string>? expectedRemovedFieldNames = null)
    {
        Dictionary<string, object?> arguments = Args(
            ("request", new
            {
                id = typeId,
                name = "Homebrew",
                kind = "Food",
                fields = new object[]
                {
                    new
                    {
                        id = (Guid?)kept.Id,
                        name = kept.Name,
                        fieldType = "Number",
                        isRequired = false,
                        displayOrder = 0,
                        helpText = (string?)null,
                    },
                },
                confirmRemoveFields = confirm,
            }));

        if (expectedRemovedFieldNames is not null)
        {
            arguments["expectedRemovedFieldNames"] = expectedRemovedFieldNames;
        }

        return await host.CallAsync("save_item_type", arguments);
    }

    [Fact]
    public async Task ExportJsonLines_LeavesAttachmentsOutByDefault_AndRequiresConfirmationToIncludeThem()
    {
        byte[] bytes = [1, 2, 3, 4];
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            containerId, "kit.txt", null, new MemoryStream(bytes));
        await Db.AddItemAsync("Beans", ReservedContainers.MainId);

        string withoutAttachments = Path.Combine(Db.Directory, "without.jsonl");
        string withAttachments = Path.Combine(Db.Directory, "with.jsonl");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult defaultExport = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?> { ["destinationPath"] = withoutAttachments });

        Assert.False(defaultExport.IsError ?? false);
        string defaultText = await File.ReadAllTextAsync(withoutAttachments);
        Assert.DoesNotContain("itemAttachment", defaultText, StringComparison.Ordinal);
        Assert.DoesNotContain(
            attachment.Id.ToString(),
            defaultText,
            StringComparison.OrdinalIgnoreCase);

        CallToolResult unconfirmed = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = withAttachments,
                ["includeAttachments"] = true,
            });

        Assert.True(unconfirmed.IsError);
        Assert.Equal(ToolErrorCodes.ConfirmationRequired, McpTestHost.ReadError(unconfirmed).Code);
        Assert.False(File.Exists(withAttachments));

        CallToolResult confirmed = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = withAttachments,
                ["includeAttachments"] = true,
                ["confirm"] = true,
            });

        Assert.False(confirmed.IsError ?? false);
        string withText = await File.ReadAllTextAsync(withAttachments);
        Assert.Contains("itemAttachment", withText, StringComparison.Ordinal);
        Assert.Contains(Convert.ToBase64String(bytes), withText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportJsonLines_WritesASnapshot()
    {
        await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        string destination = Path.Combine(Db.Directory, "export.jsonl");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = destination,
                ["overwrite"] = false,
            });

        ExportResult export = McpTestHost.Read<ExportResult>(result);

        Assert.False(result.IsError ?? false);
        Assert.True(File.Exists(destination));
        Assert.True(export.RecordCount > 0);
        Assert.StartsWith("{\"recordType\":\"manifest\"", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task ExportJsonLines_RequiresJsonLinesExtension()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = Path.Combine(Db.Directory, "export.txt"),
                ["overwrite"] = true,
            });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        Assert.False(File.Exists(Path.Combine(Db.Directory, "export.txt")));
    }

    [Fact]
    public async Task ExportJsonLines_RefusesToReplaceAnExistingFileWithoutOverwrite()
    {
        string destination = Path.Combine(Db.Directory, "existing.jsonl");
        await File.WriteAllTextAsync(destination, "sentinel");

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult refused = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = destination,
                ["overwrite"] = false,
            });

        Assert.True(refused.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(refused).Code);
        Assert.Equal("sentinel", await File.ReadAllTextAsync(destination));

        CallToolResult replaced = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = destination,
                ["overwrite"] = true,
            });

        Assert.False(replaced.IsError ?? false);
        Assert.StartsWith("{\"recordType\":\"manifest\"", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task ExportJsonLines_RefusesTheActiveDatabaseSettingsAndBackups()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        string[] refused =
        [
            Db.DatabasePath,
            InventoryManagerPaths.SettingsPath,
            Db.DatabasePath + ".bak-20260101000000000.jsonl",
        ];

        foreach (string destination in refused)
        {
            CallToolResult result = await host.CallAsync(
                "export_jsonl",
                new Dictionary<string, object?>
                {
                    ["destinationPath"] = destination,
                    ["overwrite"] = true,
                });

            Assert.True(result.IsError, destination);
            Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        }

        Assert.True(File.Exists(Db.DatabasePath));
    }

    [Fact]
    public async Task ExportJsonLines_RefusesASymbolicLinkToTheActiveDatabase()
    {
        string alias = Path.Combine(Db.Directory, "alias.jsonl");

        try
        {
            File.CreateSymbolicLink(alias, Db.DatabasePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Symbolic links need a privilege on some Windows setups.
            return;
        }

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = alias,
                ["overwrite"] = true,
            });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        Assert.Equal(Db.DatabasePath, new FileInfo(alias).LinkTarget);
        Assert.NotNull(await Db.Tree.GetNodeAsync(ReservedContainers.RootId));
    }

    [Fact]
    public async Task ExportJsonLines_RefusesAHardLinkToTheActiveDatabase()
    {
        string alias = Path.Combine(Db.Directory, "alias.jsonl");

        if (!HardLink.TryCreate(alias, Db.DatabasePath))
        {
            // Hard links need the Windows API, which this platform or volume lacks.
            return;
        }

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = alias,
                ["overwrite"] = true,
            });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        Assert.NotNull(await Db.Tree.GetNodeAsync(ReservedContainers.RootId));
    }

    [Fact]
    public async Task ExportJsonLines_RefusesAnAlternateDataStreamPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            // A colon is an ordinary filename character elsewhere.
            return;
        }

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "export_jsonl",
            new Dictionary<string, object?>
            {
                ["destinationPath"] = Db.DatabasePath + ":hidden.jsonl",
                ["overwrite"] = true,
            });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
    }

    [Fact]
    public async Task ImportJsonLines_RequiresConfirmation()
    {
        string source = Path.Combine(Db.Directory, "source.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(source);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "import_jsonl",
            new Dictionary<string, object?>
            {
                ["sourcePath"] = source,
                ["confirm"] = false,
            });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.ConfirmationRequired, McpTestHost.ReadError(result).Code);
    }

    [Fact]
    public async Task ImportJsonLines_RejectsAMissingFileADirectoryAndTheWrongExtension()
    {
        string directory = Path.Combine(Db.Directory, "a-directory");
        Directory.CreateDirectory(directory);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        string[] rejected =
        [
            Path.Combine(Db.Directory, "missing.jsonl"),
            directory,
            Path.Combine(Db.Directory, "snapshot.txt"),
        ];

        foreach (string source in rejected)
        {
            CallToolResult result = await host.CallAsync(
                "import_jsonl",
                new Dictionary<string, object?>
                {
                    ["sourcePath"] = source,
                    ["confirm"] = true,
                });

            Assert.True(result.IsError, source);
            Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        }
    }

    [Fact]
    public async Task ImportJsonLines_ImportsASnapshotUnderUnallocated()
    {
        Guid box = await Db.AddContainerAsync("Imported box", ReservedContainers.MainId);
        await Db.AddItemAsync("Imported beans", box);
        string source = Path.Combine(Db.Directory, "snapshot.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(source);

        int containersBefore = await Db.CountContainersAsync();
        int itemsBefore = await Db.CountItemsAsync();

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "import_jsonl",
            new Dictionary<string, object?>
            {
                ["sourcePath"] = source,
                ["confirm"] = true,
            });

        ImportResult imported = McpTestHost.Read<ImportResult>(result);

        Assert.False(result.IsError ?? false);
        Assert.True(imported.Containers > 0);
        Assert.True(imported.Items > 0);
        Assert.True(await Db.CountContainersAsync() > containersBefore);
        Assert.True(await Db.CountItemsAsync() > itemsBefore);

        NodeDetails unallocated = await Db.GetNodeAsync(ReservedContainers.UnallocatedId);
        Assert.Equal(containersBefore + imported.Containers, await Db.CountContainersAsync());
        Assert.True(unallocated.ChildCount > 0);
    }

    [Fact]
    public async Task ImportDatabase_RejectsTheWrongExtensionAndImportsAValidDatabase()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync();
        await source.AddItemAsync("Imported beans", ReservedContainers.MainId);
        SqliteTestPools.ClearPool(source.DatabasePath);
        byte[] sourceBytes = await File.ReadAllBytesAsync(source.DatabasePath);

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult wrongExtension = await host.CallAsync(
            "import_database",
            new Dictionary<string, object?>
            {
                ["sourcePath"] = Path.ChangeExtension(source.DatabasePath, ".jsonl"),
                ["confirm"] = true,
            });

        Assert.True(wrongExtension.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(wrongExtension).Code);

        int itemsBefore = await Db.CountItemsAsync();

        CallToolResult imported = await host.CallAsync(
            "import_database",
            new Dictionary<string, object?>
            {
                ["sourcePath"] = source.DatabasePath,
                ["confirm"] = true,
            });

        ImportResult result = McpTestHost.Read<ImportResult>(imported);

        Assert.False(imported.IsError ?? false);
        Assert.Equal(1, result.Items);
        Assert.Equal(itemsBefore + 1, await Db.CountItemsAsync());
        Assert.Equal(sourceBytes, await File.ReadAllBytesAsync(source.DatabasePath));
    }

    [Fact]
    public async Task ReadOnlyServer_RejectsEveryMutatingToolFamily()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db, readOnly: true);

        int containersBefore = await Db.CountContainersAsync();
        int itemsBefore = await Db.CountItemsAsync();
        int typesBefore = (await Db.Types.GetItemTypesAsync()).Count;

        var calls = new (string Tool, Dictionary<string, object?> Arguments)[]
        {
            ("create_container", Args(("request", new
            {
                name = "Blocked",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = (Guid?)null,
                fieldValues = Array.Empty<object>(),
            }))),
            ("create_item", Args(("request", new
            {
                name = "Blocked",
                itemTypeId = TestInventory.CannedFoodTypeId,
                containerId = (Guid?)null,
                quantity = 1.0,
                expiryDate = (string?)null,
                maintenanceDate = (string?)null,
                fieldValues = Array.Empty<object>(),
            }))),
            ("update_container", Args(("request", new { id = ReservedContainers.MainId, name = "Blocked" }))),
            ("update_item", Args(("request", new { id = Guid.NewGuid(), name = "Blocked" }))),
            ("move_container", Args(("containerId", Guid.NewGuid()), ("newParentContainerId", ReservedContainers.MainId))),
            ("move_item", Args(("itemId", Guid.NewGuid()), ("newContainerId", ReservedContainers.MainId))),
            ("duplicate_container", Args(("containerId", Guid.NewGuid()))),
            ("duplicate_item", Args(("itemId", Guid.NewGuid()))),
            ("save_item_type", Args(("request", new { name = "Blocked", kind = "Food", fields = Array.Empty<object>() }))),
            ("save_container_type", Args(("request", new { name = "Blocked", fields = Array.Empty<object>() }))),
            ("delete_item_type", Args(("itemTypeId", Guid.NewGuid()), ("confirm", true))),
            ("delete_container_type", Args(("containerTypeId", Guid.NewGuid()), ("confirm", true))),
            ("delete_container", Args(("containerId", Guid.NewGuid()), ("confirm", true), ("expectedName", "x"))),
            ("delete_item", Args(("itemId", Guid.NewGuid()), ("confirm", true), ("expectedName", "x"))),
            ("import_jsonl", Args(("sourcePath", "blocked.jsonl"), ("confirm", true))),
            ("import_database", Args(("sourcePath", "blocked.db"), ("confirm", true))),
        };

        foreach ((string tool, Dictionary<string, object?> arguments) in calls)
        {
            CallToolResult result = await host.CallAsync(tool, arguments);

            Assert.True(result.IsError, tool);
            Assert.Equal(ToolErrorCodes.ReadOnly, McpTestHost.ReadError(result).Code);
        }

        Assert.Equal(containersBefore, await Db.CountContainersAsync());
        Assert.Equal(itemsBefore, await Db.CountItemsAsync());
        Assert.Equal(typesBefore, (await Db.Types.GetItemTypesAsync()).Count);
        Assert.False(File.Exists(Path.Combine(Db.Directory, "blocked.jsonl")));
    }

    [Fact]
    public async Task UpdateItem_ClearingDates_RemovesThemAndKeepsQuantity()
    {
        Guid itemId = await Db.AddItemAsync(
            "Beans",
            quantity: 3,
            expiryDate: new DateOnly(2030, 1, 2),
            maintenanceDate: new DateOnly(2031, 3, 4));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult cleared = await host.CallAsync(
            "update_item",
            Args(("request", new { id = itemId, clearExpiryDate = true, clearMaintenanceDate = true })));

        NodeDetails updated = McpTestHost.Read<NodeDetails>(cleared);

        Assert.False(cleared.IsError ?? false);
        Assert.Null(updated.ExpiryDate);
        Assert.Null(updated.MaintenanceDate);
        Assert.Equal(3, updated.Quantity);

        CallToolResult conflicting = await host.CallAsync(
            "update_item",
            Args(("request", new { id = itemId, expiryDate = "2032-05-06", clearExpiryDate = true })));

        Assert.True(conflicting.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(conflicting).Code);
        Assert.Null((await Db.GetNodeAsync(itemId)).ExpiryDate);
    }

    [Fact]
    public async Task UpdateItem_WithAStaleExpectedUpdatedAt_IsRejectedAndDoesNotOverwrite()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        NodeDetails asRead = await Db.GetNodeAsync(itemId);

        // Another writer edits the item between the caller's read and its update.
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            itemId,
            "Renamed by the app",
            TestInventory.CannedFoodTypeId,
            ReservedContainers.MainId,
            1,
            null,
            null,
            []));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult stale = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = itemId,
                name = "Stale overwrite",
                expectedUpdatedAt = asRead.UpdatedAt,
            })));

        Assert.True(stale.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(stale).Code);

        NodeDetails after = await Db.GetNodeAsync(itemId);
        Assert.Equal("Renamed by the app", after.Name);

        CallToolResult fresh = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = itemId,
                name = "Fresh edit",
                expectedUpdatedAt = after.UpdatedAt,
            })));

        Assert.False(fresh.IsError ?? false);
        Assert.Equal("Fresh edit", (await Db.GetNodeAsync(itemId)).Name);
    }

    [Fact]
    public async Task UpdateContainer_WithAStaleExpectedUpdatedAt_IsRejectedAndDoesNotOverwrite()
    {
        Guid containerId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        NodeDetails asRead = await Db.GetNodeAsync(containerId);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateContainerAsync(new UpdateContainerRequest(
            containerId,
            "Renamed by the app",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult stale = await host.CallAsync(
            "update_container",
            Args(("request", new
            {
                id = containerId,
                name = "Stale overwrite",
                expectedUpdatedAt = asRead.UpdatedAt,
            })));

        Assert.True(stale.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(stale).Code);
        Assert.Equal("Renamed by the app", (await Db.GetNodeAsync(containerId)).Name);
    }

    [Fact]
    public async Task UpdateItem_WithAnUnknownMember_IsRejectedInsteadOfIgnoringTheTypo()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        // The SDK reports the rejected argument shape as a tool error rather
        // than running the tool with the typo silently ignored. The important
        // part is that the update never happens.
        CallToolResult result = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = itemId,
                name = "Renamed beans",
                expectedUpdateAt = DateTimeOffset.UtcNow,
            })));

        Assert.True(result.IsError);
        Assert.Equal("Beans", (await Db.GetNodeAsync(itemId)).Name);
    }

    [Fact]
    public async Task UpdateItem_OverTheFieldValuesCap_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        object[] values = Enumerable.Range(0, ToolLimits.MaxFieldValues + 1)
            .Select(_ => (object)new { fieldDefinitionId = Guid.NewGuid(), textValue = "x" })
            .ToArray();

        CallToolResult result = await host.CallAsync(
            "update_item",
            Args(("request", new { id = itemId, fieldValues = values })));

        Assert.True(result.IsError);
        Assert.Contains("at most", McpTestHost.ReadError(result).Message);
    }

    [Fact]
    public async Task UpdateItem_OverTheListEntriesCap_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        object[] entries = Enumerable.Range(0, ToolLimits.MaxListEntries + 1)
            .Select(index => (object)new { text = $"Item {index}", isChecked = false })
            .ToArray();

        CallToolResult result = await host.CallAsync(
            "update_item",
            Args(("request", new { id = itemId, listEntries = entries })));

        Assert.True(result.IsError);
        Assert.Contains("at most", McpTestHost.ReadError(result).Message);
    }

    [Fact]
    public async Task SaveItemType_OverTheExpectedRemovedNamesCap_IsRejected()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        string[] names = Enumerable.Range(0, ToolLimits.MaxExpectedRemovedNames + 1)
            .Select(index => $"field-{index}")
            .ToArray();

        CallToolResult result = await host.CallAsync(
            "save_item_type",
            Args(
                ("request", new { name = "Too many removals", kind = "Food", fields = Array.Empty<object>() }),
                ("expectedRemovedFieldNames", names)));

        Assert.True(result.IsError);
        Assert.Contains("at most", McpTestHost.ReadError(result).Message);
    }

    [Fact]
    public async Task DeleteItem_ForAContainer_IsRejectedAsTheWrongNodeKind()
    {
        Guid containerId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "delete_item",
            Args(("itemId", containerId), ("confirm", true), ("expectedName", "Box")));

        Assert.True(result.IsError);
        Assert.Contains("expected kind (item)", McpTestHost.ReadError(result).Message);
        Assert.NotNull(await Db.Tree.GetNodeAsync(containerId));
    }

    [Fact]
    public async Task DeleteContainer_ForAnItem_IsRejectedAsTheWrongNodeKind()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "delete_container",
            Args(("containerId", itemId), ("confirm", true), ("expectedName", "Beans")));

        Assert.True(result.IsError);
        Assert.Contains("expected kind (container)", McpTestHost.ReadError(result).Message);
        Assert.NotNull(await Db.Tree.GetNodeAsync(itemId));
    }

    [Fact]
    public async Task DeleteItem_WithAControlCharacterInTheExpectedName_EchoesItSafely()
    {
        Guid itemId = await Db.AddItemAsync("Doomed", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "delete_item",
            Args(("itemId", itemId), ("confirm", true), ("expectedName", "evil\u0007name")));

        ToolError error = McpTestHost.ReadError(result);
        Assert.Equal(ToolErrorCodes.NameMismatch, error.Code);
        Assert.DoesNotContain(error.Message, char.IsControl);
        Assert.NotNull(await Db.Tree.GetNodeAsync(itemId));
    }

    [Fact]
    public async Task ExportJsonLines_InReadOnlyMode_RefusesAttachmentBytes()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db, readOnly: true);
        string destination = Path.Combine(Db.Directory, "read-only-export.jsonl");

        CallToolResult result = await host.CallAsync(
            "export_jsonl",
            Args(
                ("destinationPath", destination),
                ("includeAttachments", true),
                ("confirm", true)));

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.ReadOnly, McpTestHost.ReadError(result).Code);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task ExportJsonLines_PassesTheRecentDatabaseListToTheExportGuard()
    {
        string recent = Path.Combine(Db.Directory, "recent-inventory-data");
        FakeExportService exporter = new();
        InventoryTransferTools tools = new(
            exporter,
            new FakeImportService(),
            new TestWorkspace(Db.Workspace, Db.DatabasePath)
            {
                SettingsOverride = new WorkspaceSettings(Db.DatabasePath, [recent]),
            },
            new ToolExecutor(new McpHostOptions(ReadOnly: false), NullLogger<ToolExecutor>.Instance));

        CallToolResult result = await tools.ExportJsonLinesAsync(
            Path.Combine(Db.Directory, "snapshot.jsonl"),
            overwrite: false,
            includeAttachments: false,
            confirm: false,
            CancellationToken.None);

        Assert.False(result.IsError ?? false);
        Assert.NotNull(exporter.LastKnownDatabasePaths);
        Assert.Contains(recent, exporter.LastKnownDatabasePaths!);
    }

    [Fact]
    public void ToolErrorMapper_DoesNotEchoAFileNotFoundPath()
    {
        ToolError error = ToolErrorMapper.Map(
            new FileNotFoundException("Could not find file 'C:\\Users\\secret\\inventory.db'."));

        Assert.Equal(ToolErrorCodes.NotFound, error.Code);
        Assert.DoesNotContain("secret", error.Message);
        Assert.DoesNotContain("inventory.db", error.Message);
    }

    [Fact]
    public async Task Search_RequiresAMinimumQueryLength()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync("search", Args(("query", "a")));

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
    }

    [Fact]
    public async Task Search_IsPagedAndReportsTruncation()
    {
        await Db.AddItemAsync("Alpha", ReservedContainers.MainId);
        await Db.AddItemAsync("Alpine", ReservedContainers.MainId);
        await Db.AddItemAsync("Alps", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        SearchToolResult all = McpTestHost.Read<SearchToolResult>(
            await host.CallAsync("search", Args(("query", "alp"), ("limit", 100))));

        Assert.Equal(3, all.TotalMatches);
        Assert.Equal(3, all.MatchIds.Count);
        Assert.False(all.Truncated);

        SearchToolResult firstPage = McpTestHost.Read<SearchToolResult>(
            await host.CallAsync("search", Args(("query", "alp"), ("limit", 2))));

        Assert.Equal(2, firstPage.Nodes.Count);
        Assert.True(firstPage.Truncated);
        Assert.Equal(3, firstPage.TotalMatches);

        // MatchIds must describe this page only, never the full result set.
        Assert.True(firstPage.MatchIds.Count <= firstPage.Nodes.Count);
        Assert.Subset(firstPage.Nodes.Select(node => node.Id).ToHashSet(), firstPage.MatchIds.ToHashSet());
    }

    [Fact]
    public async Task ListContainerChoices_IsPagedAndReportsTruncation()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        ContainerChoicePage firstPage = McpTestHost.Read<ContainerChoicePage>(
            await host.CallAsync("list_container_choices", Args(("limit", 1))));

        Assert.Single(firstPage.Containers);
        Assert.True(firstPage.Truncated);

        ContainerChoicePage secondPage = McpTestHost.Read<ContainerChoicePage>(
            await host.CallAsync("list_container_choices", Args(("limit", 1), ("offset", 1))));

        Assert.Single(secondPage.Containers);
        Assert.NotEqual(firstPage.Containers[0].Id, secondPage.Containers[0].Id);
    }

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => pair.Value);

    private sealed record InventorySearchPayload(
        IReadOnlyList<NodeSummary> Nodes,
        IReadOnlyList<Guid> MatchIds);

    /// <summary>
    /// Delegates every call to the real type service, but adds one field to the
    /// type the first time the catalogue is read. That reproduces, without
    /// timing, the race this test needs: a second writer adds a field after the
    /// tool read the type and before the tool's save reaches the service.
    /// </summary>
    private sealed class RacingFieldTypeService : IInventoryTypeService
    {
        private readonly IInventoryTypeService _inner;
        private readonly Guid _typeId;
        private readonly string _fieldName;
        private bool _raced;

        public RacingFieldTypeService(IInventoryTypeService inner, Guid typeId, string fieldName)
        {
            _inner = inner;
            _typeId = typeId;
            _fieldName = fieldName;
        }

        public async Task<IReadOnlyList<ItemTypeDetails>> GetItemTypesAsync(
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ItemTypeDetails> snapshot = await _inner.GetItemTypesAsync(cancellationToken);

            if (!_raced)
            {
                _raced = true;
                ItemTypeDetails type = snapshot.Single(row => row.Id == _typeId);

                List<FieldDefinitionRequest> fields = type.Fields
                    .Select(field => new FieldDefinitionRequest(
                        field.Id,
                        field.Name,
                        field.FieldType,
                        field.IsRequired,
                        field.DisplayOrder,
                        field.HelpText))
                    .ToList();

                fields.Add(new FieldDefinitionRequest(null, _fieldName, FieldType.String, false, fields.Count, null));

                await _inner.SaveItemTypeAsync(
                    new SaveItemTypeRequest(_typeId, type.Name, type.Kind, fields),
                    cancellationToken);
            }

            return snapshot;
        }

        public Task<IReadOnlyList<ContainerTypeDetails>> GetContainerTypesAsync(
            CancellationToken cancellationToken = default) =>
            _inner.GetContainerTypesAsync(cancellationToken);

        public Task<Guid> SaveItemTypeAsync(
            SaveItemTypeRequest request,
            CancellationToken cancellationToken = default) =>
            _inner.SaveItemTypeAsync(request, cancellationToken);

        public Task<Guid> SaveContainerTypeAsync(
            SaveContainerTypeRequest request,
            CancellationToken cancellationToken = default) =>
            _inner.SaveContainerTypeAsync(request, cancellationToken);

        public Task DeleteItemTypeAsync(Guid itemTypeId, CancellationToken cancellationToken = default) =>
            _inner.DeleteItemTypeAsync(itemTypeId, cancellationToken);

        public Task DeleteContainerTypeAsync(Guid containerTypeId, CancellationToken cancellationToken = default) =>
            _inner.DeleteContainerTypeAsync(containerTypeId, cancellationToken);
    }
}
