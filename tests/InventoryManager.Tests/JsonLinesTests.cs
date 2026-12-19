using System.Text;
using System.Text.Json.Nodes;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Services;
using InventoryManager.Data.Transfer;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The JSON Lines contract in docs/jsonl-format.md: export shape and ordering,
/// round-trip import, merge into a populated target, and rejection of hostile
/// or inconsistent input without touching the target.
/// </summary>
public sealed class JsonLinesTests : DatabaseTest
{
    [Fact]
    public void ImportException_WithLineZero_DoesNotPrefixTheMessage()
    {
        ImportException exception = new("The source contains invalid data.", 0);

        Assert.Equal("The source contains invalid data.", exception.Message);
        Assert.Null(exception.SourceLine);
    }

    [Fact]
    public async Task Export_WritesManifestFirst_WithUtf8NoBomAndLfLineEndings()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        byte[] bytes = await File.ReadAllBytesAsync(source.Path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);

        JsonObject manifest = ReadRecords(source.Path)[0];
        Assert.Equal("manifest", (string?)manifest["recordType"]);
        Assert.Equal(5, (int)manifest["formatVersion"]!);
        Assert.Equal("2026-10-29T12:00:00.0000000Z", (string?)manifest["exportedAt"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)manifest["appVersion"]));
    }

    [Fact]
    public async Task Export_WritesRecordsInDependencyOrder_WithParentsBeforeChildren()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        int[] groupOrder =
        [
            RecordGroup("manifest"),
            RecordGroup("containerType"),
            RecordGroup("itemType"),
            RecordGroup("containerFieldDefinition"),
            RecordGroup("itemFieldDefinition"),
            RecordGroup("container"),
            RecordGroup("item"),
            RecordGroup("containerFieldValue"),
            RecordGroup("itemFieldValue"),
        ];

        int previous = 0;
        foreach (JsonObject record in records)
        {
            int group = Array.IndexOf(groupOrder, RecordGroup((string)record["recordType"]!));
            Assert.True(group >= previous, $"Record '{record["recordType"]}' is out of dependency order.");
            previous = group;
        }

        Dictionary<Guid, int> containerPositions = [];
        for (int index = 0; index < records.Count; index++)
        {
            JsonObject record = records[index];
            if ((string?)record["recordType"] == "container")
            {
                containerPositions[(Guid)record["id"]!] = index;
            }
        }

        for (int index = 0; index < records.Count; index++)
        {
            JsonObject record = records[index];
            if ((string?)record["recordType"] != "container" ||
                record["parentContainerId"] is not JsonNode parentNode)
            {
                continue;
            }

            Guid parentId = (Guid)parentNode!;
            Assert.True(
                containerPositions[parentId] < index,
                $"Container '{record["name"]}' was written before its parent.");
        }
    }

    [Fact]
    public async Task Export_IsReadOnly_AndReportsTheNumberOfRecordsWritten()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        string before = await DatabaseSnapshot.CaptureAsync(source.Database);

        string destination = Path.Combine(Db.Directory, "second-export.jsonl");
        ExportResult result = await source.Database.Exporter.ExportJsonLinesAsync(destination);

        int lineCount = (await File.ReadAllLinesAsync(destination)).Count(line => line.Length > 0);
        Assert.Equal(lineCount, result.RecordCount);

        await DatabaseSnapshot.AssertUnchangedAsync(source.Database, before);
    }

    [Fact]
    public async Task Export_IncludesEveryTableAndExcludesApplicationSettings()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        await using InventoryDbContext context = await source.Database.CreateContextAsync();
        Assert.Equal(await context.ContainerTypes.CountAsync(), CountRecords(records, "containerType"));
        Assert.Equal(await context.ItemTypes.CountAsync(), CountRecords(records, "itemType"));
        Assert.Equal(await context.ContainerFieldDefinitions.CountAsync(), CountRecords(records, "containerFieldDefinition"));
        Assert.Equal(await context.ItemFieldDefinitions.CountAsync(), CountRecords(records, "itemFieldDefinition"));
        Assert.Equal(await context.Containers.CountAsync(), CountRecords(records, "container"));
        Assert.Equal(await context.Items.CountAsync(), CountRecords(records, "item"));
        Assert.Equal(await context.ContainerFieldValues.CountAsync(), CountRecords(records, "containerFieldValue"));
        Assert.Equal(await context.ItemFieldValues.CountAsync(), CountRecords(records, "itemFieldValue"));

        string text = await File.ReadAllTextAsync(source.Path);
        Assert.DoesNotContain("lastDatabasePath", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("recentDatabases", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(source.Database.Directory, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Export_IsDeterministicForAnUnchangedDatabase()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        string first = Path.Combine(Db.Directory, "first.jsonl");
        string second = Path.Combine(Db.Directory, "second.jsonl");
        await source.Database.Exporter.ExportJsonLinesAsync(first);
        await source.Database.Exporter.ExportJsonLinesAsync(second);

        Assert.Equal(await File.ReadAllTextAsync(first), await File.ReadAllTextAsync(second));
    }

    [Fact]
    public async Task Export_ReplacesAnExistingDestinationAtomically_WithoutLeavingTempFiles()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        string destination = Path.Combine(Db.Directory, "atomic.jsonl");
        await File.WriteAllTextAsync(destination, "OLD CONTENT\n");

        await source.Database.Exporter.ExportJsonLinesAsync(destination);

        string text = await File.ReadAllTextAsync(destination);
        Assert.DoesNotContain("OLD CONTENT", text);
        Assert.StartsWith("{\"recordType\":\"manifest\"", text);
        Assert.Empty(Directory.GetFiles(Db.Directory, "*.tmp-*"));
    }

    [Fact]
    public async Task Export_OnUnix_CreatesAnOwnerOnlyFile()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await using ExportedSource source = await CreateExportedSourceAsync();
        string destination = Path.Combine(Db.Directory, "owner-only.jsonl");
        await source.Database.Exporter.ExportJsonLinesAsync(destination);

        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(destination));
    }

    [Fact]
    public async Task Export_ToTheActiveDatabase_IsRejectedAndLeavesItUnchanged()
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(Db.DatabasePath));

        Assert.Contains("active inventory database", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task Export_ToAnActiveDatabaseSidecar_IsRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(Db.DatabasePath + "-wal"));
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(Db.DatabasePath + "-shm"));
    }

    [Fact]
    public async Task Export_WithEqualSortKeys_IsStillDeterministic()
    {
        await Db.AddContainerAsync("Same", ReservedContainers.MainId);
        await Db.AddContainerAsync("Same", ReservedContainers.MainId);
        await Db.AddItemAsync("Same item", ReservedContainers.MainId);
        await Db.AddItemAsync("Same item", ReservedContainers.MainId);

        string first = Path.Combine(Db.Directory, "same-first.jsonl");
        string second = Path.Combine(Db.Directory, "same-second.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(first);
        await Db.Exporter.ExportJsonLinesAsync(second);

        Assert.Equal(await File.ReadAllTextAsync(first), await File.ReadAllTextAsync(second));
    }

    [Fact]
    public async Task DuplicateOfAMaximumLengthName_RoundTripsWithinTheLimit()
    {
        string itemName = new('a', NameRules.MaxNodeNameLength);
        Guid itemId = await Db.AddItemAsync(itemName, ReservedContainers.UnallocatedId);
        Guid itemCopyId = await Db.Inventory.DuplicateItemAsync(itemId);
        string itemCopyName = (await Db.GetNodeAsync(itemCopyId)).Name;

        Assert.Equal(itemName, itemCopyName);
        Assert.Equal(NameRules.MaxNodeNameLength, itemCopyName.Length);

        string containerName = new('b', NameRules.MaxNodeNameLength);
        Guid containerId = await Db.AddContainerAsync(containerName, ReservedContainers.UnallocatedId);
        Guid containerCopyId = await Db.Inventory.DuplicateContainerAsync(containerId);
        string containerCopyName = (await Db.GetNodeAsync(containerCopyId)).Name;

        Assert.EndsWith(" (copy)", containerCopyName);
        Assert.True(containerCopyName.Length <= NameRules.MaxNodeNameLength);

        string path = Path.Combine(Db.Directory, "long-name.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(path);
        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(path);

        IReadOnlyList<NodeSummary> children =
            await target.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        Assert.Equal(2, children.Count(child => child.Kind == NodeKind.Item && child.Name == itemName));
        Assert.Contains(children, child => child.Kind == NodeKind.Container && child.Name == containerCopyName);
    }

    [Fact]
    public async Task ImportJsonLines_WithATargetStringLengthOverflow_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject value = records.Single(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "L-1");
        value["textValue"] = new string('x', 1_500);
        string path = WriteRecords(records);

        ImportLimits limits = ImportLimits.Default with { MaxStringValueLength = 5_000 };
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.ImporterWithLimits(limits).ImportJsonLinesAsync(path));

        Assert.Contains("longer than the target field allows", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnInvalidTimestamp_DoesNotEchoTheValue()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        const string secret = "C:/secret/inventory.db";
        JsonObject container = records.First(record => (string?)record["recordType"] == "container");
        container["createdAt"] = secret;

        ImportException exception = await AssertRejectedRecordsAsync(records);

        Assert.Contains("does not match the import format", exception.Message);
        Assert.DoesNotContain(secret, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnUndefinedItemKind_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject userType = records.Single(record =>
            (string?)record["recordType"] == "itemType" &&
            (string?)record["name"] == "Homebrew");
        userType["kind"] = "99";

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("does not match the import format", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnUndefinedFieldType_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject definition = records.Single(record =>
            (string?)record["recordType"] == "containerFieldDefinition" &&
            (string?)record["name"] == "Temperature");
        definition["fieldType"] = "99";

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("does not match the import format", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_IntoAnEmptyDatabase_RehomesTheSourceTreeUnderUnallocated()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        ImportResult result = await Db.Importer.ImportJsonLinesAsync(source.Path);

        Assert.Equal(1, result.ContainerTypes);
        Assert.Equal(1, result.ItemTypes);
        Assert.Equal(4, result.FieldDefinitions);
        Assert.Equal(4, result.Containers);
        Assert.Equal(3, result.Items);
        Assert.Equal(7, result.FieldValues);

        Assert.Equal(3, await CountReservedAsync());

        NodeDetails importedHome = await FindContainerAsync(
            ReservedContainers.MainName,
            choice => choice.Id != ReservedContainers.MainId);
        Assert.Equal(ReservedContainers.UnallocatedId, importedHome.ParentContainerId);
        Assert.NotEqual(ReservedContainers.MainId, importedHome.Id);

        NodeDetails importedTop = await FindContainerAsync("Top");
        Assert.Equal(source.TopContainerId, importedTop.Id);
        Assert.Equal(importedHome.Id, importedTop.ParentContainerId);
        Assert.Equal("T-1", Assert.Single(importedTop.FieldValues).TextValue);

        NodeDetails importedChild = await FindContainerAsync("Child");
        Assert.Equal(source.ChildContainerId, importedChild.Id);
        Assert.Equal(importedTop.Id, importedChild.ParentContainerId);

        // The source's Unallocated children attach directly under the target's.
        IReadOnlyList<NodeSummary> unallocatedChildren =
            await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        Assert.Contains(unallocatedChildren, child => child.Id == importedHome.Id);
        Assert.Contains(
            unallocatedChildren,
            child => child.Name == "Loose rice" && child.Kind == NodeKind.Item);

        // Imported content never lands in the target's main container.
        Assert.Empty(await Db.Tree.GetChildrenAsync(ReservedContainers.MainId));

        // The imported main container keeps its original name and its subtree.
        Assert.Contains(
            await Db.Tree.GetChildrenAsync(importedHome.Id),
            child => child.Name == "Top" && child.Kind == NodeKind.Container);
        Assert.Contains(
            await Db.Tree.GetChildrenAsync(importedHome.Id),
            child => child.Name == "Main beans" && child.Kind == NodeKind.Item);

        NodeDetails beer = await FindItemAsync("Shelf beer");
        Assert.Equal(source.UserItemTypeId, beer.TypeId);
        Assert.Equal(3, beer.FieldValues.Count);
        Assert.Equal(6.5, beer.FieldValues.Single(value => value.Name == "ABV").NumberValue);

        IReadOnlyList<ItemTypeDetails> itemTypes = await Db.Types.GetItemTypesAsync();
        ItemTypeDetails importedType = Assert.Single(itemTypes, type => type.Name == "Homebrew");
        Assert.False(importedType.IsBuiltIn);
        Assert.Equal(source.UserItemTypeId, importedType.Id);
        Assert.Equal("tent", importedType.IconKey);

        ContainerTypeDetails importedContainerType = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Name == "Cave");
        Assert.Equal("shelf", importedContainerType.IconKey);

        Assert.Equal(7, await Db.CountContainersAsync());
        Assert.Equal(3, await Db.CountItemsAsync());
    }

    [Fact]
    public async Task ImportJsonLines_IntoAPopulatedDatabase_RemapsUserIdsAndLeavesExistingRecordsUntouched()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        Guid targetItem = await Db.AddItemAsync(
            "Target beans",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Target")]);
        Guid targetType = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Target gear",
            ItemKind.Equipment,
            [new FieldDefinitionRequest(null, "Serial", FieldType.String, false, 0, null)]));
        string targetItemBefore = (await Db.GetNodeAsync(targetItem)).Name;

        ImportResult result = await Db.Importer.ImportJsonLinesAsync(source.Path);

        Assert.Equal(1, result.ContainerTypes);
        Assert.Equal(1, result.ItemTypes);

        NodeDetails stillThere = await Db.GetNodeAsync(targetItem);
        Assert.Equal(targetItemBefore, stillThere.Name);
        Assert.Equal(ReservedContainers.MainId, stillThere.ParentContainerId);
        Assert.Equal("Target", Assert.Single(stillThere.FieldValues).TextValue);

        IReadOnlyList<ItemTypeDetails> itemTypes = await Db.Types.GetItemTypesAsync();
        Assert.Contains(itemTypes, type => type.Id == targetType && type.Name == "Target gear");
        ItemTypeDetails importedType = Assert.Single(itemTypes, type => type.Name == "Homebrew");
        Assert.NotEqual(source.UserItemTypeId, importedType.Id);

        NodeDetails importedTop = await FindContainerAsync("Top");
        Assert.NotEqual(source.TopContainerId, importedTop.Id);

        NodeDetails importedHome = await Db.GetNodeAsync(importedTop.ParentContainerId!.Value);
        Assert.Equal(ReservedContainers.UnallocatedId, importedHome.ParentContainerId);

        NodeDetails importedChild = await FindContainerAsync("Child");
        Assert.NotEqual(source.ChildContainerId, importedChild.Id);
        Assert.Equal(importedTop.Id, importedChild.ParentContainerId);

        NodeDetails beer = await FindItemAsync("Shelf beer");
        Assert.Equal(importedChild.Id, beer.ParentContainerId);
        Assert.Equal(importedType.Id, beer.TypeId);
        Assert.Equal(
            importedType.Fields.Single(field => field.Name == "ABV").Id,
            beer.FieldValues.Single(value => value.Name == "ABV").FieldDefinitionId);

        // Existing target content stays exactly where it was.
        Assert.Contains(
            await Db.Tree.GetChildrenAsync(ReservedContainers.MainId),
            child => child.Id == targetItem);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Equal(
            BuiltInTypes.ContainerTypes.Count + 2 + 1,
            await context.ContainerTypes.CountAsync());
        Assert.Equal(
            BuiltInTypes.ItemTypes.Count + 2,
            await context.ItemTypes.CountAsync());
    }

    [Fact]
    public async Task ImportJsonLines_ReusesATargetFieldWithTheSameNameAndType()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        Guid sourceFieldId = await AddCannedFoodFieldAsync(
            source.Database,
            "Shelf life",
            FieldType.Number);
        await source.Database.AddItemAsync(
            "Shelf beans",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Number(sourceFieldId, 18)]);
        await source.Database.Exporter.ExportJsonLinesAsync(source.Path);

        Guid targetFieldId = await AddCannedFoodFieldAsync(Db, "Shelf life", FieldType.Number);

        await Db.Importer.ImportJsonLinesAsync(source.Path);

        ItemTypeDetails canned = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == TestInventory.CannedFoodTypeId);
        FieldDefinitionDetails field = Assert.Single(canned.Fields, field => field.Name == "Shelf life");
        Assert.Equal(targetFieldId, field.Id);

        NodeDetails item = await FindItemAsync("Shelf beans");
        FieldValueView value = Assert.Single(item.FieldValues);
        Assert.Equal(targetFieldId, value.FieldDefinitionId);
        Assert.Equal(18, value.NumberValue);
    }

    [Fact]
    public async Task ImportJsonLines_WithATargetAddedRequiredFieldAbsentFromTheSource_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        await AddCannedFoodFieldAsync(Db, "Shelf life", FieldType.Number, isRequired: true);

        ImportException exception = await AssertRejectedAsync(source.Path);
        Assert.Contains("required field", exception.Message);
        Assert.Contains("Shelf life", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WhenASourceFieldMapsToATargetRequiredFieldWithoutAValue_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        await AddCannedFoodFieldAsync(source.Database, "Shelf life", FieldType.Number);
        await source.Database.Exporter.ExportJsonLinesAsync(source.Path);

        await AddCannedFoodFieldAsync(Db, "Shelf life", FieldType.Number, isRequired: true);

        ImportException exception = await AssertRejectedAsync(source.Path);
        Assert.Contains("required field", exception.Message);
        Assert.Contains("Shelf life", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithATargetRequiredContainerFieldMissingFromAnOwner_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        ContainerTypeDetails box = Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Id == TestInventory.BoxContainerTypeId);
        List<FieldDefinitionRequest> fields = box.Fields
            .Select(field => new FieldDefinitionRequest(
                field.Id,
                field.Name,
                field.FieldType,
                field.Name == "Label" || field.IsRequired,
                field.DisplayOrder,
                field.HelpText))
            .ToList();
        await Db.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(box.Id, box.Name, fields));

        ImportException exception = await AssertRejectedAsync(source.Path);
        Assert.Contains("required field", exception.Message);
        Assert.Contains("Label", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithATargetFieldNameAndDifferentType_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        await AddCannedFoodFieldAsync(source.Database, "Shelf life", FieldType.Text);
        await source.Database.Exporter.ExportJsonLinesAsync(source.Path);

        await AddCannedFoodFieldAsync(Db, "Shelf life", FieldType.Number);

        ImportException exception = await AssertRejectedAsync(source.Path);
        Assert.Contains("different field type", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnItemTypeNameThatAlreadyExists_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(null, "Homebrew", ItemKind.Food, []));

        ImportException exception = await AssertRejectedAsync(source.Path);
        Assert.Contains("already exists", exception.Message);
        Assert.Contains("Homebrew", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAUserTypeNamedLikeATargetBuiltInType_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        ItemTypeDetails canned = Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Id == TestInventory.CannedFoodTypeId);
        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            canned.Id,
            "Tinned Food",
            canned.Kind,
            canned.Fields
                .Select(field => new FieldDefinitionRequest(
                    field.Id,
                    field.Name,
                    field.FieldType,
                    field.IsRequired,
                    field.DisplayOrder,
                    field.HelpText))
                .ToList()));

        await source.Database.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Tinned Food",
            ItemKind.Food,
            []));
        await source.Database.Exporter.ExportJsonLinesAsync(source.Path);

        ImportException exception = await AssertRejectedAsync(source.Path);
        Assert.Contains("already exists", exception.Message);
        Assert.Contains("Tinned Food", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithMalformedJson_ReportsTheLineAndLeavesTheTargetUnchanged()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        string path = Path.Combine(Db.Directory, "malformed.jsonl");
        string[] lines = await File.ReadAllLinesAsync(source.Path);
        lines[5] = "{ not json";

        await AssertRejectedAsync(path, lines, expectedLine: 6);
    }

    [Fact]
    public async Task ImportJsonLines_WithNoManifest_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        string path = Path.Combine(Db.Directory, "no-manifest.jsonl");
        string[] lines = (await File.ReadAllLinesAsync(source.Path)).Skip(1).ToArray();

        ImportException exception = await AssertRejectedAsync(path, lines, expectedLine: 1);
        Assert.Equal(1, exception.SourceLine);
    }

    [Fact]
    public async Task ImportJsonLines_WithASecondManifest_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        records.Add(records[0].DeepClone().AsObject());

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("more than one manifest", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnUnknownFormatVersion_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        records[0]["formatVersion"] = 6;

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Equal(1, exception.SourceLine);
        Assert.Contains("Unsupported export format version 6", exception.Message);
        Assert.Contains("versions 1 to 5", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_V2RoundTripPreservesTypeIcons()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);

        await target.Importer.ImportJsonLinesAsync(source.Path);

        Assert.Equal(
            "tent",
            Assert.Single(
                await target.Types.GetItemTypesAsync(),
                type => type.Name == "Homebrew").IconKey);
        Assert.Equal(
            "shelf",
            Assert.Single(
                await target.Types.GetContainerTypesAsync(),
                type => type.Name == "Cave").IconKey);
        Assert.Contains(
            ReadRecords(source.Path),
            record => (string?)record["recordType"] == "itemType" &&
                      (string?)record["name"] == "Homebrew" &&
                      (string?)record["iconKey"] == "tent");
    }

    [Fact]
    public async Task ImportJsonLines_V4WithoutIconKeys_StillImports()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        foreach (JsonObject type in records.Where(record =>
                     (string?)record["recordType"] is "containerType" or "itemType"))
        {
            type.Remove("iconKey");
        }

        string path = WriteRecords(records);
        await Db.Importer.ImportJsonLinesAsync(path);

        Assert.Null(Assert.Single(
            await Db.Types.GetItemTypesAsync(),
            type => type.Name == "Homebrew").IconKey);
        Assert.Null(Assert.Single(
            await Db.Types.GetContainerTypesAsync(),
            type => type.Name == "Cave").IconKey);
    }

    [Fact]
    public async Task ExportAndImport_WithANonZeroMinimumQuantity_RoundTrips()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid sourceItemId = await source.AddItemAsync(
            "Beans",
            ReservedContainers.MainId,
            quantity: 2,
            minimumQuantity: 7);

        string path = Path.Combine(Db.Directory, "minimum-export.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path);

        await Db.Importer.ImportJsonLinesAsync(path);

        NodeDetails imported = await FindItemAsync("Beans");
        Assert.Equal(7, imported.MinimumQuantity);
        Assert.Equal(2, imported.Quantity);

        // Import re-homes the source's main container under the target's
        // Unallocated with a new id, so the item sits in that imported copy
        // rather than directly under Unallocated.
        NodeDetails importedHome = await Db.GetNodeAsync(imported.ParentContainerId!.Value);
        Assert.Equal(ReservedContainers.MainName, importedHome.Name);
        Assert.Equal(ReservedContainers.UnallocatedId, importedHome.ParentContainerId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Import_AVersion1To4File_DefaultsTheMinimumQuantityToZero(int version)
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await source.AddItemAsync("Beans", ReservedContainers.MainId, quantity: 2, minimumQuantity: 7);

        string path = Path.Combine(Db.Directory, $"minimum-v{version}.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path);

        List<JsonObject> records = ReadRecords(path);
        records[0]["formatVersion"] = version;
        foreach (JsonObject item in records.Where(record => (string?)record["recordType"] == "item"))
        {
            item.Remove("minimumQuantity");
        }

        await Db.Importer.ImportJsonLinesAsync(WriteRecords(records));

        NodeDetails imported = Assert.Single(await FindItemsAsync("Beans"));
        Assert.Equal(0, imported.MinimumQuantity);
    }

    [Fact]
    public async Task Import_WithAnUnknownItemMember_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject item = records.First(record => (string?)record["recordType"] == "item");
        item["minimumQuantities"] = 3;

        // The reader deliberately replaces the deserialization error with a fixed
        // message so an attacker-controlled member name is never echoed back.
        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("The record does not match the import format.", exception.Message);
    }

    [Fact]
    public async Task Import_AVersion4FileWithItemContent_StillImports()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid containerId = await source.AddContainerAsync("Gear", ReservedContainers.MainId);
        await source.Inventory.CreateItemAsync(new CreateItemRequest(
            "Note",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: "A v4 note"));

        string path = Path.Combine(Db.Directory, "v4-content.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path);

        List<JsonObject> records = ReadRecords(path);
        records[0]["formatVersion"] = 4;

        await Db.Importer.ImportJsonLinesAsync(WriteRecords(records));

        NodeDetails imported = Assert.Single(await FindItemsAsync("Note"));
        Assert.Equal("A v4 note", imported.NoteText);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnUnknownTypeIcon_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject userType = records.Single(record =>
            (string?)record["recordType"] == "itemType" &&
            (string?)record["name"] == "Homebrew");
        userType["iconKey"] = "not-an-icon";

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("unknown icon key", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_BuiltInIconFillsOnlyAnUnsetTargetIcon()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        records.Single(record =>
            (string?)record["recordType"] == "containerType" &&
            (string?)record["name"] == "Household")["iconKey"] = "tent";
        string path = WriteRecords(records);

        await using TestDatabase unsetTarget = await TestDatabase.CreateAsync(Clock);
        await unsetTarget.Importer.ImportJsonLinesAsync(path);
        Assert.Equal(
            "tent",
            Assert.Single(
                await unsetTarget.Types.GetContainerTypesAsync(),
                type => type.Name == "Household").IconKey);

        await using TestDatabase overriddenTarget = await TestDatabase.CreateAsync(Clock);
        await overriddenTarget.ExecuteSqlInterpolatedAsync(
            $"UPDATE ContainerTypes SET IconKey = 'shelf' WHERE Id = {TestInventory.ContainerTypeId("Household")};");
        await overriddenTarget.Importer.ImportJsonLinesAsync(path);
        Assert.Equal(
            "shelf",
            Assert.Single(
                await overriddenTarget.Types.GetContainerTypesAsync(),
                type => type.Name == "Household").IconKey);
    }

    [Fact]
    public async Task ImportJsonLines_WithADuplicateId_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject top = records.Single(record =>
            (string?)record["recordType"] == "container" && (string?)record["name"] == "Top");
        int duplicateIndex = records.Count;
        records.Add(top.DeepClone().AsObject());

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Equal(duplicateIndex + 1, exception.SourceLine);
        Assert.Contains("Duplicate container id", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAMissingParent_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject top = records.Single(record =>
            (string?)record["recordType"] == "container" && (string?)record["name"] == "Top");
        top["parentContainerId"] = Guid.NewGuid().ToString();

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("parent that is not in the source", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithACycle_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject top = records.Single(record =>
            (string?)record["recordType"] == "container" && (string?)record["name"] == "Top");
        JsonObject child = records.Single(record =>
            (string?)record["recordType"] == "container" && (string?)record["name"] == "Child");

        // Top becomes a child of its own descendant Child.
        top["parentContainerId"] = (string?)child["id"];

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("cycle", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithACrossTypeFieldValue_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        JsonObject cannedBrand = records.Single(record =>
            (string?)record["recordType"] == "itemFieldDefinition" &&
            (Guid)record["itemTypeId"]! == TestInventory.CannedFoodTypeId &&
            (string?)record["name"] == "Brand");
        JsonObject beerLot = records.Single(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "L-1");
        beerLot["fieldDefinitionId"] = (string?)cannedBrand["id"];

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("does not belong to the type of item", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnOversizedLine_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        string path = Path.Combine(Db.Directory, "oversized.jsonl");
        string manifest = (await File.ReadAllLinesAsync(source.Path))[0];
        string huge = new('a', (1024 * 1024) + 1);
        await File.WriteAllTextAsync(path, manifest + "\n" + huge + "\n");

        ImportException exception = await AssertRejectedAsync(path, expectedLine: 2);
        Assert.Contains("exceeds", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnUnknownRecordType_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int index = records.Count;
        records.Add(new JsonObject { ["recordType"] = "mystery" });

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Equal(index + 1, exception.SourceLine);
        Assert.Contains("Unknown record type", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithTwoValuesForOneField_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject original = records.Single(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "Main brand");

        JsonObject duplicate = original.DeepClone().AsObject();
        duplicate["id"] = Guid.NewGuid().ToString();
        records.Add(duplicate);

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("more than one value", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithADuplicateFieldNameInAType_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject original = records.Single(record =>
            (string?)record["recordType"] == "itemFieldDefinition" &&
            (Guid)record["itemTypeId"]! == source.UserItemTypeId &&
            (string?)record["name"] == "Lot");

        JsonObject duplicate = original.DeepClone().AsObject();
        duplicate["id"] = Guid.NewGuid().ToString();
        duplicate["name"] = "lot";
        records.Add(duplicate);

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("used more than once", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAWrongValueShape_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject value = records.Single(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "Main brand");

        value.Remove("textValue");
        value["numberValue"] = 5;

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("expects text", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnItemPointingAtAMissingContainer_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject item = records.Single(record =>
            (string?)record["recordType"] == "item" && (string?)record["name"] == "Loose rice");
        item["containerId"] = Guid.NewGuid().ToString();

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("container that is not in the source", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_BacksUpTheTargetBeforeTheFirstWrite()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        await Db.Importer.ImportJsonLinesAsync(source.Path);

        Assert.NotEmpty(Directory.GetFiles(Db.Directory, "inventory.db.bak-*"));
        Assert.Equal(7, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task ImportJsonLines_WithOverDeepJson_IsRejected()
    {
        string path = Path.Combine(Db.Directory, "deep.jsonl");
        string nested = new string('[', 40) + new string(']', 40);
        string manifest =
            "{\"recordType\":\"manifest\",\"formatVersion\":1,\"exportedAt\":\"2026-10-29T00:00:00.0000000Z\"," +
            "\"appVersion\":\"1.0.0\",\"extra\":" + nested + "}";
        await File.WriteAllTextAsync(path, manifest + "\n");

        ImportException exception = await AssertRejectedAsync(path, expectedLine: 1);
        Assert.Contains("not valid JSON", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnItemInRoot_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject looseRice = records.Single(record =>
            (string?)record["recordType"] == "item" && (string?)record["name"] == "Loose rice");
        looseRice["containerId"] = ReservedContainers.RootId.ToString();

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("cannot be stored directly in Root", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAMissingSourceFile_IsRejected()
    {
        ImportException exception = await Assert.ThrowsAsync<ImportException>(() =>
            Db.Importer.ImportJsonLinesAsync(Path.Combine(Db.Directory, "missing.jsonl")));

        Assert.Contains("was not found", exception.Message);
        Assert.DoesNotContain(Db.Directory, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task Export_OrdersSiblingsByCreatedAtThenName()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        await source.Database.AddContainerAsync("Zebra", ReservedContainers.MainId);
        await source.Database.AddContainerAsync("Alpha", ReservedContainers.MainId);

        string path = Path.Combine(Db.Directory, "ordered.jsonl");
        await source.Database.Exporter.ExportJsonLinesAsync(path);

        List<string> siblings = ReadRecords(path)
            .Where(record =>
                (string?)record["recordType"] == "container" &&
                (Guid?)record["parentContainerId"] == ReservedContainers.MainId)
            .Select(record => (string)record["name"]!)
            .ToList();

        Assert.True(siblings.IndexOf("Alpha") < siblings.IndexOf("Top"));
        Assert.True(siblings.IndexOf("Top") < siblings.IndexOf("Zebra"));
    }

    [Fact]
    public async Task ImportJsonLines_WithAMissingRequiredMember_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.First(record => (string?)record["recordType"] == "containerFieldDefinition")
            .Remove("fieldType");
        records.First(record => (string?)record["recordType"] == "itemType")
            .Remove("kind");
        records.First(record => (string?)record["recordType"] == "item")
            .Remove("quantity");

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("missing required member", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithOverlongNames_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
                (string?)record["recordType"] == "container" && (string?)record["name"] == "Top")["name"] =
            new string('n', 201);

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("longer than 200", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithOverlongTypeAndFieldNames_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.First(record => (string?)record["recordType"] == "itemType")["name"] = new string('t', 101);

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("longer than 100", exception.Message);

        records = ReadRecords(source.Path);
        records.First(record => (string?)record["recordType"] == "containerFieldDefinition")["name"] =
            new string('f', 101);

        exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("longer than 100", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithOverlongFieldValues_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "L-1")["textValue"] = new string('x', 1_001);

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("characters or fewer", exception.Message);

        records = ReadRecords(source.Path);
        records.Single(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "Malty")["textValue"] = new string('x', 32_769);

        exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("characters or fewer", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAMissingRequiredFieldValue_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
                (string?)record["recordType"] == "itemFieldDefinition" &&
                (Guid)record["itemTypeId"]! == source.UserItemTypeId &&
                (string?)record["name"] == "Lot")["isRequired"] = true;

        records.RemoveAll(record =>
            (string?)record["recordType"] == "itemFieldValue" &&
            (string?)record["textValue"] == "L-1");

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("missing required field 'Lot'", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAFieldDefinitionOnASystemType_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Add(new JsonObject
        {
            ["recordType"] = "containerFieldDefinition",
            ["id"] = Guid.NewGuid().ToString(),
            ["containerTypeId"] = ReservedContainerTypes.RootId.ToString(),
            ["name"] = "Illegal field",
            ["fieldType"] = "String",
            ["isRequired"] = false,
            ["displayOrder"] = 0,
        });

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("reserved system container type", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAFieldValueOnRoot_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Add(new JsonObject
        {
            ["recordType"] = "containerFieldValue",
            ["id"] = Guid.NewGuid().ToString(),
            ["containerId"] = ReservedContainers.RootId.ToString(),
            ["fieldDefinitionId"] = TestInventory.BoxLabelFieldId.ToString(),
            ["textValue"] = "x",
        });

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("Root and Unallocated cannot hold field values", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithACrossGroupIdCollision_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        JsonObject top = records.Single(record =>
            (string?)record["recordType"] == "container" && (string?)record["name"] == "Top");
        JsonObject rice = records.Single(record =>
            (string?)record["recordType"] == "item" && (string?)record["name"] == "Loose rice");
        rice["id"] = (string?)top["id"];

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("item id collides with a container id", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnItemUsingAReservedId_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
                (string?)record["recordType"] == "item" && (string?)record["name"] == "Loose rice")["id"] =
            ReservedContainers.RootId.ToString();

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("reserved container id", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnImplausibleQuantityOrNumber_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
            (string?)record["recordType"] == "item" && (string?)record["name"] == "Loose rice")["quantity"] = 1e300;
        records.Single(record =>
                (string?)record["recordType"] == "itemFieldValue" &&
                (string?)record["textValue"] == null &&
                (double?)record["numberValue"] == 6.5)["numberValue"] = 1e300;

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("quantity outside", exception.Message);

        records = ReadRecords(source.Path);
        records.Single(record =>
                (string?)record["recordType"] == "itemFieldValue" &&
                (double?)record["numberValue"] == 6.5)["numberValue"] = 1e300;

        exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("finite number between", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WithAnImplausibleTimestampOrDate_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
                (string?)record["recordType"] == "container" && (string?)record["name"] == "Top")["createdAt"] =
            "9999-01-01T00:00:00.0000000Z";

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("plausible range", exception.Message);

        records = ReadRecords(source.Path);
        records.Single(record =>
                (string?)record["recordType"] == "item" && (string?)record["name"] == "Loose rice")["expiryDate"] =
            "9999-01-01";

        exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("plausible range", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_WhenTheMainContainerDoesNotUseTheFixedId_IsRejected()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        records.Single(record =>
                (string?)record["recordType"] == "container" &&
                (Guid?)record["parentContainerId"] == ReservedContainers.RootId &&
                (Guid)record["id"]! != ReservedContainers.UnallocatedId)["id"] =
            Guid.NewGuid().ToString();

        ImportException exception = await AssertRejectedRecordsAsync(records);
        Assert.Contains("fixed id", exception.Message);
    }

    [Fact]
    public async Task ImportJsonLines_RejectsSourcesOverTheConfiguredBudgets()
    {
        await using ExportedSource source = await CreateExportedSourceAsync();

        ImportException fileLimit = await AssertRejectedAsync(
            source.Path,
            new ImportLimits { MaxSourceFileBytes = 100 });
        Assert.Contains("larger than the 100 bytes", fileLimit.Message);

        ImportException recordLimit = await AssertRejectedAsync(
            source.Path,
            new ImportLimits { MaxRecords = 5 });
        Assert.Contains("more than 5 records", recordLimit.Message);

        ImportException textLimit = await AssertRejectedAsync(
            source.Path,
            new ImportLimits { MaxCumulativeTextBytes = 100 });
        Assert.Contains("more than 100 bytes of text", textLimit.Message);
    }

    [Fact]
    public async Task ImportJsonLines_CountsBlankLinesAgainstTheRecordBudget()
    {
        string path = Path.Combine(Db.Directory, "blank-lines.jsonl");
        await File.WriteAllTextAsync(path, "\n\n\n\n\n");
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await AssertRejectedAsync(
            path,
            new ImportLimits { MaxRecords = 3 });

        Assert.Contains("more than 3 records", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
    }

    [Fact]
    public async Task Export_ToTheSettingsFile_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(InventoryManagerPaths.SettingsPath));

        Assert.Contains("settings file", exception.Message);
    }

    [Fact]
    public async Task Export_ToAnExistingDatabaseFile_IsRejected()
    {
        string other = Path.Combine(Db.Directory, "other.db");
        await File.WriteAllTextAsync(other, "not really a database");

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(other));

        Assert.Contains("database file", exception.Message);
        Assert.Equal("not really a database", await File.ReadAllTextAsync(other));
    }

    [Fact]
    public async Task Export_ToANewDatabaseNamedPath_IsAllowed()
    {
        // The name alone no longer blocks an export; only an existing database
        // file does. The picker already asks for a .jsonl name.
        string other = Path.Combine(Db.Directory, "new-export.db");

        await Db.Exporter.ExportJsonLinesAsync(other);

        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Export_ToASidecarOfAKnownRecentDatabase_IsRejected()
    {
        string recent = Path.Combine(Db.Directory, "recent.db");

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(recent + "-wal", [recent]));

        Assert.Contains("inventory database", exception.Message);
    }

    [Fact]
    public async Task Export_ToAKnownRecentDatabaseWithoutADatabaseExtension_IsRejected()
    {
        // Recent databases are protected by identity, not by their extension.
        // A file without .db is still refused when it is on the recent list.
        string recent = Path.Combine(Db.Directory, "recent-inventory-data");
        await File.WriteAllTextAsync(recent, "not really a database");

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(recent, [recent]));

        Assert.Contains("inventory database", exception.Message);
    }

    [Fact]
    public async Task Export_ToABackupOfTheActiveDatabase_IsRejected()
    {
        string backup = Db.DatabasePath + ".bak-20260101000000000";

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Exporter.ExportJsonLinesAsync(backup));

        Assert.Contains("backup", exception.Message);
        Assert.False(File.Exists(backup));
    }

    [Fact]
    public async Task Export_WithOverwriteFalse_PreservesADestinationCreatedAfterTheInitialCheck()
    {
        string destination = Path.Combine(Db.Directory, "late-export.jsonl");
        DestinationCreatingContextFactory factory = new(Db.Contexts, destination, "created later");

        JsonLinesExportService exporter = new(
            factory,
            Db.Locator,
            Clock,
            new ImportExportOptions("test", ImportLimits.Default));

        // The factory creates the destination while the snapshot is being read,
        // which is after the service's first destination check. The final move
        // must still refuse to replace it.
        await Assert.ThrowsAsync<IOException>(
            () => exporter.ExportJsonLinesAsync(destination, overwrite: false));

        Assert.Equal("created later", await File.ReadAllTextAsync(destination));
        Assert.Empty(Directory.GetFiles(Db.Directory, "late-export.jsonl.tmp-*"));
    }

    [Fact]
    public async Task ImportDatabase_RejectsSourcesOverTheConfiguredRowAndFileBudgets()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync();
        await source.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(source.DatabasePath);

        ImportException rowLimit = await AssertRejectedDatabaseAsync(
            source.DatabasePath,
            new ImportLimits { MaxExternalRows = 5 });
        Assert.Contains("more than 5 rows", rowLimit.Message);

        ImportException fileLimit = await AssertRejectedDatabaseAsync(
            source.DatabasePath,
            new ImportLimits { MaxSourceFileBytes = 100 });
        Assert.Contains("larger than the 100 bytes", fileLimit.Message);
    }

    private async Task<ImportException> AssertRejectedAsync(string path, ImportLimits limits)
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.ImporterWithLimits(limits).ImportJsonLinesAsync(path));

        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
        return exception;
    }

    private async Task<ImportException> AssertRejectedDatabaseAsync(string path, ImportLimits limits)
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.ImporterWithLimits(limits).ImportDatabaseAsync(path));

        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
        return exception;
    }

    [Fact]
    public async Task ExportAndImport_DoNotCarryTheConsumptionLog()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid itemId = await source.AddItemAsync("Beans", ReservedContainers.MainId, quantity: 10);
        await source.Inventory.ConsumeItemAsync(itemId, 2.5);

        string path = Path.Combine(Db.Directory, "consumption-export.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path);

        List<JsonObject> records = ReadRecords(path);
        Assert.Equal(5, (int)records[0]["formatVersion"]!);
        Assert.DoesNotContain(records, record =>
            ((string?)record["recordType"])?.Contains(
                "consumption",
                StringComparison.OrdinalIgnoreCase) == true);

        await Db.Importer.ImportJsonLinesAsync(path);

        await using InventoryDbContext target = await Db.CreateContextAsync();
        Assert.Equal(0, await target.ConsumptionLogEntries.CountAsync());

        // The export was a read-only snapshot: the source's own log row survives.
        await using InventoryDbContext sourceContext = await source.CreateContextAsync();
        Assert.Equal(1, await sourceContext.ConsumptionLogEntries.CountAsync());
    }

    [Fact]
    public async Task Import_WithPreExistingTargetConsumptionEntries_LeavesThemUnchangedAndIgnoresTheSourceLog()
    {
        // The target already has its own local history before the import.
        Guid targetItemId = await Db.AddItemAsync("Target beans", quantity: 10);
        await Db.Inventory.ConsumeItemAsync(targetItemId, 2.5);
        string targetLogBefore = await DatabaseSnapshot.CaptureConsumptionLogAsync(Db);

        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid sourceItemId = await source.AddItemAsync("Source beans", quantity: 10);
        await source.Inventory.ConsumeItemAsync(sourceItemId, 1.5);

        string path = Path.Combine(Db.Directory, "consumption-merge.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path);

        await Db.Importer.ImportJsonLinesAsync(path);

        // The target's own entries are local history and survive the merge; the
        // source's entry is not copied into the target.
        Assert.Equal(targetLogBefore, await DatabaseSnapshot.CaptureConsumptionLogAsync(Db));

        await using InventoryDbContext sourceContext = await source.CreateContextAsync();
        Assert.Equal(1, await sourceContext.ConsumptionLogEntries.CountAsync());
    }

    private static async Task<Guid> AddCannedFoodFieldAsync(
        TestDatabase database,
        string name,
        FieldType fieldType,
        bool isRequired = false)
    {
        ItemTypeDetails canned = Assert.Single(
            await database.Types.GetItemTypesAsync(),
            type => type.Id == TestInventory.CannedFoodTypeId);

        List<FieldDefinitionRequest> fields = canned.Fields
            .Select(field => new FieldDefinitionRequest(
                field.Id,
                field.Name,
                field.FieldType,
                field.IsRequired,
                field.DisplayOrder,
                field.HelpText))
            .ToList();
        fields.Add(new FieldDefinitionRequest(null, name, fieldType, isRequired, fields.Count, null));

        await database.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            canned.Id,
            canned.Name,
            canned.Kind,
            fields));

        ItemTypeDetails updated = Assert.Single(
            await database.Types.GetItemTypesAsync(),
            type => type.Id == TestInventory.CannedFoodTypeId);
        return Assert.Single(updated.Fields, field => field.Name == name).Id;
    }

    private async Task<ExportedSource> CreateExportedSourceAsync()
    {
        TestDatabase source = await TestDatabase.CreateAsync(Clock);

        Guid userItemTypeId = await source.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Homebrew",
            ItemKind.Food,
            [
                new FieldDefinitionRequest(null, "Lot", FieldType.String, false, 0, null),
                new FieldDefinitionRequest(null, "ABV", FieldType.Number, false, 1, null),
                new FieldDefinitionRequest(null, "Tasting", FieldType.Text, false, 2, null),
            ],
            IconKey: "tent"));

        ItemTypeDetails beerType = Assert.Single(
            await source.Types.GetItemTypesAsync(),
            type => type.Id == userItemTypeId);

        Guid userContainerTypeId = await source.Types.SaveContainerTypeAsync(new SaveContainerTypeRequest(
            null,
            "Cave",
            [new FieldDefinitionRequest(null, "Temperature", FieldType.Number, false, 0, null)],
            IconKey: "shelf"));

        ContainerTypeDetails caveType = Assert.Single(
            await source.Types.GetContainerTypesAsync(),
            type => type.Id == userContainerTypeId);

        Guid mainItem = await source.AddItemAsync(
            "Main beans",
            ReservedContainers.MainId,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Main brand")]);

        Guid top = await source.AddContainerAsync(
            "Top",
            ReservedContainers.MainId,
            TestInventory.BoxContainerTypeId,
            [TestInventory.Text(TestInventory.BoxLabelFieldId, "T-1")]);

        Guid child = await source.AddContainerAsync(
            "Child",
            top,
            userContainerTypeId,
            [TestInventory.Number(caveType.Fields[0].Id, 12)]);

        Guid grandchild = await source.AddContainerAsync("Grandchild", child);

        Guid beer = await source.AddItemAsync(
            "Shelf beer",
            child,
            userItemTypeId,
            fieldValues:
            [
                TestInventory.Text(beerType.Fields[0].Id, "L-1"),
                TestInventory.Number(beerType.Fields[1].Id, 6.5),
                TestInventory.Text(beerType.Fields[2].Id, "Malty"),
            ]);

        Guid rice = await source.AddItemAsync(
            "Loose rice",
            typeId: TestInventory.DryGoodsTypeId,
            fieldValues: [TestInventory.Text(TestInventory.ItemFieldId("Dry Goods", "Brand"), "Rice co")]);

        string path = Path.Combine(Db.Directory, "export.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path);

        return new ExportedSource(
            source,
            path,
            userItemTypeId,
            userContainerTypeId,
            top,
            child,
            grandchild,
            mainItem,
            beer,
            rice);
    }

    private async Task<NodeDetails> FindContainerAsync(string name, Func<ContainerChoice, bool>? predicate = null)
    {
        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();
        ContainerChoice match = Assert.Single(
            choices,
            choice => choice.Name == name && (predicate?.Invoke(choice) ?? true));
        return await Db.GetNodeAsync(match.Id);
    }

    private async Task<NodeDetails> FindItemAsync(string name)
    {
        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();

        foreach (ContainerChoice choice in choices)
        {
            foreach (NodeSummary child in await Db.Tree.GetChildrenAsync(choice.Id))
            {
                if (child.Kind == NodeKind.Item && child.Name == name)
                {
                    return await Db.GetNodeAsync(child.Id);
                }
            }
        }

        throw new InvalidOperationException($"The item '{name}' was not found.");
    }

    private async Task<IReadOnlyList<NodeDetails>> FindItemsAsync(string name)
    {
        List<NodeDetails> matches = [];
        IReadOnlyList<ContainerChoice> choices = await Db.Tree.GetContainerChoicesAsync();

        foreach (ContainerChoice choice in choices)
        {
            foreach (NodeSummary child in await Db.Tree.GetChildrenAsync(choice.Id))
            {
                if (child.Kind == NodeKind.Item && child.Name == name)
                {
                    matches.Add(await Db.GetNodeAsync(child.Id));
                }
            }
        }

        return matches;
    }

    private async Task<int> CountReservedAsync()
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();
        return await context.Containers.CountAsync(container =>
            container.Id == ReservedContainers.RootId ||
            container.Id == ReservedContainers.MainId ||
            container.Id == ReservedContainers.UnallocatedId);
    }

    private async Task<ImportException> AssertRejectedRecordsAsync(List<JsonObject> records)
    {
        string path = WriteRecords(records);
        return await AssertRejectedAsync(path);
    }

    private async Task<ImportException> AssertRejectedAsync(string path, int? expectedLine = null)
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportJsonLinesAsync(path));

        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);

        if (expectedLine is int line)
        {
            Assert.Equal(line, exception.SourceLine);
        }

        return exception;
    }

    private async Task<ImportException> AssertRejectedAsync(
        string path,
        IEnumerable<string> lines,
        int expectedLine)
    {
        await File.WriteAllLinesAsync(path, lines);
        return await AssertRejectedAsync(path, expectedLine);
    }

    private string WriteRecords(IEnumerable<JsonObject> records)
    {
        string path = Path.Combine(Db.Directory, $"mutated-{Guid.NewGuid():N}.jsonl");
        File.WriteAllText(
            path,
            string.Join("\n", records.Select(record => record.ToJsonString())) + "\n");
        return path;
    }

    private static List<JsonObject> ReadRecords(string path) =>
        File.ReadAllLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonNode.Parse(line)!.AsObject())
            .ToList();

    private static int CountRecords(List<JsonObject> records, string recordType) =>
        records.Count(record => (string?)record["recordType"] == recordType);

    private static int RecordGroup(string recordType) => recordType switch
    {
        "manifest" => 0,
        "containerType" => 1,
        "itemType" => 2,
        "containerFieldDefinition" => 3,
        "itemFieldDefinition" => 4,
        "container" => 5,
        "item" => 6,
        "containerFieldValue" => 7,
        "itemFieldValue" => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(recordType)),
    };

    private sealed record ExportedSource(
        TestDatabase Database,
        string Path,
        Guid UserItemTypeId,
        Guid UserContainerTypeId,
        Guid TopContainerId,
        Guid ChildContainerId,
        Guid GrandchildContainerId,
        Guid MainItemId,
        Guid BeerItemId,
        Guid RiceItemId) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }

    /// <summary>
    /// Creates the export destination the first time the export service opens a
    /// database, reproducing a file that appears after the first destination
    /// check but before the finished snapshot is moved into place.
    /// </summary>
    private sealed class DestinationCreatingContextFactory : IDbContextFactory<InventoryDbContext>
    {
        private readonly IDbContextFactory<InventoryDbContext> _inner;
        private readonly string _destinationPath;
        private readonly string _content;
        private int _created;

        public DestinationCreatingContextFactory(
            IDbContextFactory<InventoryDbContext> inner,
            string destinationPath,
            string content)
        {
            _inner = inner;
            _destinationPath = destinationPath;
            _content = content;
        }

        public InventoryDbContext CreateDbContext()
        {
            CreateFileOnce();
            return _inner.CreateDbContext();
        }

        public Task<InventoryDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            CreateFileOnce();
            return _inner.CreateDbContextAsync(cancellationToken);
        }

        private void CreateFileOnce()
        {
            if (Interlocked.Exchange(ref _created, 1) == 0)
            {
                File.WriteAllText(_destinationPath, _content);
            }
        }
    }
}
