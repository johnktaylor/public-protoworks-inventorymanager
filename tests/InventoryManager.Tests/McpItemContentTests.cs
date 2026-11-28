using System.Text.Json.Nodes;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Mcp;
using InventoryManager.Tests.Support;
using ModelContextProtocol.Protocol;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The MCP surface for item content: Note text, List entries, and Attachment
/// metadata are ordinary item data. <c>get_node</c> returns them but never bytes
/// or a path, and <c>update_item</c> follows null-keeps / supplied-replaces /
/// empty-clears. Tools are called through a real client over in-memory pipes.
/// </summary>
public sealed class McpItemContentTests : DatabaseTest
{
    [Fact]
    public async Task GetNode_ForANoteItem_ReturnsTheText()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Checklist notes");
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync("get_node", Args(("nodeId", noteId)));

        Assert.False(result.IsError ?? false);
        NodeDetails details = McpTestHost.Read<NodeDetails>(result);
        Assert.Equal(ItemKind.Note, details.ItemKind);
        Assert.Equal("Checklist notes", details.NoteText);
        Assert.Null(details.ListEntries);
        Assert.Null(details.Attachment);
    }

    [Fact]
    public async Task GetNode_ForAListItem_ReturnsOrderedEntries()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.MainId);
        Guid listId = await CreateListAsync(containerId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync("get_node", Args(("nodeId", listId)));

        string json = McpTestHost.Text(result);
        JsonNode node = JsonNode.Parse(json)!;
        JsonArray entries = node["listEntries"]!.AsArray();
        Assert.Equal(["Water", "Radio"], entries.Select(item => (string)item!["text"]!).ToArray());
        Assert.Equal([false, true], entries.Select(item => (bool)item!["isChecked"]!).ToArray());
        Assert.Equal([0, 1], entries.Select(item => (int)item!["displayOrder"]!).ToArray());

        NodeDetails details = McpTestHost.Read<NodeDetails>(result);
        Assert.Equal(ItemKind.List, details.ItemKind);
        Assert.Equal(2, details.ListEntries!.Count);
    }

    [Fact]
    public async Task GetNode_ForAnAttachmentItem_ReturnsMetadataWithoutContent()
    {
        byte[] bytes = BuildBytes(900);
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "kit.txt", null, new MemoryStream(bytes));
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync("get_node", Args(("nodeId", added.Id)));

        string json = McpTestHost.Text(result);
        JsonNode node = JsonNode.Parse(json)!;
        JsonObject attachment = node["attachment"]!.AsObject();
        Assert.Equal("kit.txt", (string?)attachment["fileName"]);
        Assert.Equal(bytes.LongLength, (long)attachment["length"]!);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), (string?)attachment["sha256"]);
        Assert.False(attachment.ContainsKey("content"));
        Assert.DoesNotContain(Convert.ToBase64String(bytes), json, StringComparison.Ordinal);

        NodeDetails details = McpTestHost.Read<NodeDetails>(result);
        Assert.Equal(ItemKind.Attachment, details.ItemKind);
        Assert.Equal("kit.txt", details.Attachment!.FileName);
    }

    [Fact]
    public async Task GetNode_ForAFoodItem_DoesNotExposeContent()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync("get_node", Args(("nodeId", itemId)));

        NodeDetails details = McpTestHost.Read<NodeDetails>(result);
        Assert.Equal(ItemKind.Food, details.ItemKind);
        Assert.Null(details.NoteText);
        Assert.Null(details.ListEntries);
        Assert.Null(details.Attachment);
    }

    [Fact]
    public async Task CreateItem_WithNoteText_CreatesANoteItem()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult created = await host.CallAsync(
            "create_item",
            Args(("request", new
            {
                name = "Entry notes",
                itemTypeId = BuiltInTypes.NoteItemTypeId,
                containerId = ReservedContainers.MainId,
                quantity = 1,
                fieldValues = Array.Empty<object>(),
                noteText = "First notes",
            })));

        NodeLocation location = McpTestHost.Read<NodeLocation>(created);
        NodeDetails details = await Db.GetNodeAsync(location.Id);
        Assert.Equal(ItemKind.Note, details.ItemKind);
        Assert.Equal("First notes", details.NoteText);
    }

    [Fact]
    public async Task UpdateItem_KeepsSetsAndClearsNoteText()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Original");
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult kept = await host.CallAsync(
            "update_item",
            Args(("request", new { id = noteId, name = "Renamed note" })));

        Assert.Equal("Original", McpTestHost.Read<NodeDetails>(kept).NoteText);

        CallToolResult replaced = await host.CallAsync(
            "update_item",
            Args(("request", new { id = noteId, noteText = "Replacement" })));

        Assert.Equal("Replacement", McpTestHost.Read<NodeDetails>(replaced).NoteText);

        CallToolResult cleared = await host.CallAsync(
            "update_item",
            Args(("request", new { id = noteId, noteText = string.Empty })));

        Assert.Null(McpTestHost.Read<NodeDetails>(cleared).NoteText);
        Assert.Null((await Db.GetNodeAsync(noteId)).NoteText);
    }

    [Fact]
    public async Task CreateItem_WithListEntries_CreatesAListItem()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult created = await host.CallAsync(
            "create_item",
            Args(("request", new
            {
                name = "Packing list",
                itemTypeId = BuiltInTypes.ListItemTypeId,
                containerId = ReservedContainers.MainId,
                quantity = 1,
                fieldValues = Array.Empty<object>(),
                listEntries = new object[]
                {
                    new { text = "Water", isChecked = false },
                    new { text = "Radio", isChecked = true },
                },
            })));

        NodeLocation location = McpTestHost.Read<NodeLocation>(created);
        NodeDetails details = await Db.GetNodeAsync(location.Id);
        Assert.Equal(["Water", "Radio"], details.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([false, true], details.ListEntries!.Select(item => item.IsChecked).ToArray());
    }

    [Fact]
    public async Task UpdateItem_ReplacesKeepsAndClearsListEntries()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.MainId);
        Guid listId = await CreateListAsync(containerId);
        NodeDetails before = await Db.GetNodeAsync(listId);
        Guid waterId = Assert.Single(before.ListEntries!, item => item.Text == "Water").Id;
        Guid radioId = Assert.Single(before.ListEntries!, item => item.Text == "Radio").Id;
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult replaced = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = listId,
                listEntries = new object[]
                {
                    new { id = radioId, text = "Radio", isChecked = true },
                    new { id = waterId, text = "Water", isChecked = false },
                    new { text = "Batteries", isChecked = false },
                },
            })));

        NodeDetails afterReplace = McpTestHost.Read<NodeDetails>(replaced);
        Assert.Equal(["Radio", "Water", "Batteries"], afterReplace.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([true, false, false], afterReplace.ListEntries!.Select(item => item.IsChecked).ToArray());
        Assert.Equal(radioId, afterReplace.ListEntries![0].Id);
        Assert.Equal(waterId, afterReplace.ListEntries![1].Id);

        CallToolResult kept = await host.CallAsync(
            "update_item",
            Args(("request", new { id = listId, name = "List box renamed" })));

        Assert.Equal(
            ["Radio", "Water", "Batteries"],
            McpTestHost.Read<NodeDetails>(kept).ListEntries!.Select(item => item.Text).ToArray());

        CallToolResult cleared = await host.CallAsync(
            "update_item",
            Args(("request", new { id = listId, listEntries = Array.Empty<object>() })));

        Assert.Empty(McpTestHost.Read<NodeDetails>(cleared).ListEntries!);
        Assert.Empty((await Db.GetNodeAsync(listId)).ListEntries!);
    }

    [Fact]
    public async Task CreateItem_WithTheAttachmentKind_IsRejected()
    {
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "create_item",
            Args(("request", new
            {
                name = "Loose file",
                itemTypeId = BuiltInTypes.AttachmentItemTypeId,
                containerId = ReservedContainers.MainId,
                quantity = 1,
                fieldValues = Array.Empty<object>(),
            })));

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        Assert.Contains("attachment service", McpTestHost.ReadError(result).Message);
    }

    [Fact]
    public async Task UpdateItem_WithAStaleExpectedUpdatedAt_RejectsTheContentEdit()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Original");
        NodeDetails asRead = await Db.GetNodeAsync(noteId);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            noteId,
            asRead.Name,
            asRead.TypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: "Changed by the app"));

        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult stale = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = noteId,
                noteText = "Stale overwrite",
                expectedUpdatedAt = asRead.UpdatedAt,
            })));

        Assert.True(stale.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(stale).Code);
        Assert.Equal("Changed by the app", (await Db.GetNodeAsync(noteId)).NoteText);

        NodeDetails after = await Db.GetNodeAsync(noteId);
        CallToolResult fresh = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = noteId,
                noteText = "Fresh overwrite",
                expectedUpdatedAt = after.UpdatedAt,
            })));

        Assert.False(fresh.IsError ?? false);
        Assert.Equal("Fresh overwrite", (await Db.GetNodeAsync(noteId)).NoteText);
    }

    [Fact]
    public async Task ReadOnlyServer_ServesContentButRefusesContentUpdates()
    {
        Guid containerId = await Db.AddContainerAsync("Read only box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Readable notes");
        await using McpTestHost host = await McpTestHost.CreateAsync(Db, readOnly: true);

        CallToolResult read = await host.CallAsync("get_node", Args(("nodeId", noteId)));
        Assert.Equal("Readable notes", McpTestHost.Read<NodeDetails>(read).NoteText);

        CallToolResult write = await host.CallAsync(
            "update_item",
            Args(("request", new { id = noteId, noteText = "Blocked" })));

        Assert.True(write.IsError);
        Assert.Equal(ToolErrorCodes.ReadOnly, McpTestHost.ReadError(write).Code);
        Assert.Equal("Readable notes", (await Db.GetNodeAsync(noteId)).NoteText);
    }

    [Fact]
    public async Task UpdateItem_WithNoteTextOverTheLengthLimit_IsRejectedAndKeepsTheStoredText()
    {
        Guid containerId = await Db.AddContainerAsync("Long notes box", ReservedContainers.MainId);
        Guid noteId = await CreateNoteAsync(containerId, "Original");
        await using McpTestHost host = await McpTestHost.CreateAsync(Db);

        CallToolResult result = await host.CallAsync(
            "update_item",
            Args(("request", new
            {
                id = noteId,
                noteText = new string('x', ItemContentRules.MaxNotesLength + 1),
            })));

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCodes.InvalidRequest, McpTestHost.ReadError(result).Code);
        Assert.Contains(ItemContentRules.MaxNotesLength.ToString(), McpTestHost.ReadError(result).Message);
        Assert.Equal("Original", (await Db.GetNodeAsync(noteId)).NoteText);
    }

    private async Task<Guid> CreateNoteAsync(Guid containerId, string noteText) =>
        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Notes",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: noteText));

    private async Task<Guid> CreateListAsync(Guid containerId) =>
        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(null, "Water", false),
                new ItemListEntryInput(null, "Radio", true),
            ]));

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private static byte[] BuildBytes(int length)
    {
        byte[] bytes = new byte[length];

        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)((index * 13 + 3) % 251);
        }

        return bytes;
    }
}
