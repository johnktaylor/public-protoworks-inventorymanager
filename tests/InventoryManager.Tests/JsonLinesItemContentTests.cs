using System.Text;
using System.Text.Json.Nodes;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Transfer;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// JSON Lines v4 item content: Note, List, and Attachment items are ordinary
/// item records whose payload travels in separate content records. Covers the
/// export shape and ordering, round trips into an empty and a populated
/// database, chunk boundaries, and rejection of tampered or over-budget data
/// without changing the target.
/// </summary>
public sealed class JsonLinesItemContentTests : DatabaseTest
{
    [Fact]
    public async Task Export_WritesItemContentRecordsInDependencyOrder()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);

        JsonObject noteItem = FindContentItemRecord(records, source.ContainerId, BuiltInTypes.NoteItemTypeId);
        JsonObject noteRecord = Assert.Single(
            records,
            record => (string?)record["recordType"] == "itemNote" &&
                      (Guid?)record["itemId"] == (Guid?)noteItem["id"]);
        Assert.Equal("Gear box notes\nSecond line", (string?)noteRecord["text"]);

        JsonObject listItem = FindContentItemRecord(records, source.ContainerId, BuiltInTypes.ListItemTypeId);
        List<JsonObject> listEntries = records
            .Where(record => (string?)record["recordType"] == "itemListEntry" &&
                             (Guid?)record["itemId"] == (Guid?)listItem["id"])
            .ToList();
        Assert.Equal(["Water", "Radio", "Batteries"], listEntries.Select(record => (string)record["text"]!).ToArray());
        Assert.Equal([0, 1, 2], listEntries.Select(record => (int)record["displayOrder"]!).ToArray());
        Assert.Equal([false, true, false], listEntries.Select(record => (bool)record["isChecked"]!).ToArray());

        JsonObject attachmentItem = FindContentItemRecord(
            records,
            source.ContainerId,
            BuiltInTypes.AttachmentItemTypeId);
        JsonObject attachment = Assert.Single(
            records,
            record => (string?)record["recordType"] == "itemAttachment" &&
                      (Guid?)record["itemId"] == (Guid?)attachmentItem["id"]);
        Assert.Equal("kit.txt", (string?)attachment["fileName"]);
        Assert.Equal(source.AttachmentBytes.LongLength, (long)attachment["length"]!);
        Assert.Equal(ItemContentRules.ComputeSha256(source.AttachmentBytes), (string?)attachment["sha256"]);
        Assert.Null(attachment["content"]);

        List<JsonObject> chunks = records
            .Where(record => (string?)record["recordType"] == "itemAttachmentChunk")
            .ToList();
        Assert.NotEmpty(chunks);
        Assert.Equal(
            Enumerable.Range(0, chunks.Count),
            chunks.Select(chunk => (int)chunk["sequence"]!));
        Assert.Equal(
            source.AttachmentBytes,
            Convert.FromBase64String(string.Concat(chunks.Select(chunk => (string)chunk["contentBase64"]!))));

        int lastContainer = records.FindLastIndex(record => (string?)record["recordType"] == "container");
        int firstItem = records.FindIndex(record => (string?)record["recordType"] == "item");
        int firstListEntry = records.FindIndex(record => (string?)record["recordType"] == "itemListEntry");
        int firstNote = records.FindIndex(record => (string?)record["recordType"] == "itemNote");
        int lastValues = records.FindLastIndex(record => (string?)record["recordType"] == "itemFieldValue");
        int firstAttachment = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        int firstChunk = records.FindIndex(record => (string?)record["recordType"] == "itemAttachmentChunk");

        Assert.True(lastContainer < firstItem, "Items must follow the containers.");
        Assert.True(firstItem < firstListEntry, "Checklist entries must follow the items that own them.");
        Assert.True(firstListEntry < firstNote, "Note rows follow the checklist rows.");
        Assert.True(lastValues < firstAttachment, "Attachment metadata must follow the field values.");
        Assert.True(firstAttachment < firstChunk, "Attachment chunks must follow their metadata.");
    }

    [Fact]
    public async Task RoundTrip_IntoAnEmptyDatabase_PreservesItemContent()
    {
        await using ContentSource source = await CreateSourceAsync();
        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);

        await target.Importer.ImportJsonLinesAsync(source.Path);

        NodeDetails imported = await FindContainerAsync(target, "Gear box");

        NodeDetails note = await FindContentItemAsync(target, imported.Id, BuiltInTypes.NoteItemTypeId);
        Assert.Equal("Gear box notes\nSecond line", note.NoteText);

        NodeDetails list = await FindContentItemAsync(target, imported.Id, BuiltInTypes.ListItemTypeId);
        Assert.Equal(["Water", "Radio", "Batteries"], list.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([false, true, false], list.ListEntries!.Select(item => item.IsChecked).ToArray());

        NodeDetails attachmentItem = await FindContentItemAsync(
            target,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        ItemAttachmentView attachment = attachmentItem.Attachment!;
        Assert.Equal("kit.txt", attachment.FileName);
        Assert.Equal("text/plain", attachment.ContentType);
        Assert.Equal(source.AttachmentBytes.LongLength, attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(source.AttachmentBytes), attachment.Sha256);

        // An empty target preserves user-created ids.
        Assert.Equal(source.AttachmentItemId, attachment.Id);
        Assert.Equal(source.AttachmentBytes, await ReadAttachmentAsync(target, attachment.Id));

        IReadOnlyList<NodeSummary> unallocated = await target.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        NodeSummary importedHome = Assert.Single(unallocated, child => child.Name == ReservedContainers.MainName);
        Assert.NotEqual(ReservedContainers.MainId, importedHome.Id);
        Assert.Empty(await target.Tree.GetChildrenAsync(ReservedContainers.MainId));
    }

    [Fact]
    public async Task RoundTrip_IntoAPopulatedDatabase_RemapsIdsAndKeepsContent()
    {
        await using ContentSource source = await CreateSourceAsync();
        Guid localId = await Db.AddContainerAsync("Local box", ReservedContainers.MainId);
        ItemAttachmentView localAttachment = await Db.Attachments.AddAsync(
            localId, "local.txt", null, new MemoryStream([9, 8, 7]));

        await Db.Importer.ImportJsonLinesAsync(source.Path);

        NodeDetails imported = await FindContainerAsync(Db, "Gear box");
        Assert.NotEqual(source.ContainerId, imported.Id);

        NodeDetails note = await FindContentItemAsync(Db, imported.Id, BuiltInTypes.NoteItemTypeId);
        Assert.Equal("Gear box notes\nSecond line", note.NoteText);
        Assert.NotEqual(source.NoteItemId, note.Id);

        NodeDetails list = await FindContentItemAsync(Db, imported.Id, BuiltInTypes.ListItemTypeId);
        Assert.Equal(["Water", "Radio", "Batteries"], list.ListEntries!.Select(item => item.Text).ToArray());

        NodeDetails attachmentItem = await FindContentItemAsync(
            Db,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        Assert.NotEqual(source.AttachmentItemId, attachmentItem.Id);
        Assert.Equal(source.AttachmentBytes, await ReadAttachmentAsync(Db, attachmentItem.Attachment!.Id));

        // Existing records and their content survive untouched.
        NodeDetails localItem = await FindContentItemAsync(Db, localId, BuiltInTypes.AttachmentItemTypeId);
        Assert.Equal(localAttachment.Id, localItem.Attachment!.Id);
        Assert.Equal([9, 8, 7], await ReadAttachmentAsync(Db, localAttachment.Id));
    }

    [Fact]
    public async Task RoundTrip_WithoutAttachments_ImportsTheRestAndLeavesAttachmentItemsOut()
    {
        await using ContentSource source = await CreateSourceAsync();
        string path = Path.Combine(Db.Directory, "no-attachments.jsonl");
        await source.Database.Exporter.ExportJsonLinesAsync(path, includeAttachments: false);

        List<JsonObject> records = ReadRecords(path);
        Assert.DoesNotContain(
            records,
            record => (string?)record["recordType"] is "itemAttachment" or "itemAttachmentChunk");
        Assert.DoesNotContain(records, record => (Guid?)record["id"] == source.AttachmentItemId);

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(path);

        NodeDetails imported = await FindContainerAsync(target, "Gear box");
        NodeDetails note = await FindContentItemAsync(target, imported.Id, BuiltInTypes.NoteItemTypeId);
        Assert.Equal("Gear box notes\nSecond line", note.NoteText);

        NodeDetails list = await FindContentItemAsync(target, imported.Id, BuiltInTypes.ListItemTypeId);
        Assert.Equal(3, list.ListEntries!.Count);

        IReadOnlyList<NodeSummary> children = await target.Tree.GetChildrenAsync(imported.Id);
        Assert.Contains(children, child => child.Name == "Torch");
        Assert.DoesNotContain(children, child => child.TypeId == BuiltInTypes.AttachmentItemTypeId);
    }

    [Fact]
    public async Task Export_WithoutAnIncludeAttachmentsArgument_LeavesAttachmentsOut()
    {
        await using ContentSource source = await CreateSourceAsync();
        string path = Path.Combine(Db.Directory, "default-attachments.jsonl");

        // The interface default is false. Calling without the argument must
        // exercise that default rather than an explicit false.
        await source.Database.Exporter.ExportJsonLinesAsync(path);

        List<JsonObject> records = ReadRecords(path);
        Assert.DoesNotContain(
            records,
            record => (string?)record["recordType"] is "itemAttachment" or "itemAttachmentChunk");
        Assert.DoesNotContain(records, record => (Guid?)record["id"] == source.AttachmentItemId);

        // The rest of the snapshot is still complete.
        Assert.Contains(records, record => (string?)record["recordType"] == "itemNote");
        Assert.Contains(records, record => (string?)record["recordType"] == "itemListEntry");
    }

    [Fact]
    public async Task Export_WithoutAttachments_LeavesOutAMalformedAttachmentRow()
    {
        await using ContentSource source = await CreateSourceAsync();
        Guid malformedItemId = await source.Database.AddItemAsync("Malformed", source.ContainerId);
        byte[] bytes = [1, 2, 3];

        await using (InventoryDbContext context = await source.Database.CreateContextAsync())
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ItemAttachments
                    (ItemId, FileName, ContentType, Length, Sha256, Content, CreatedAt) VALUES
                    ({malformedItemId}, 'malformed.bin', 'application/octet-stream', {bytes.Length},
                     {ItemContentRules.ComputeSha256(bytes)}, {bytes}, {Db.Clock.GetUtcNow()});
                """);
        }

        string path = Path.Combine(Db.Directory, "malformed-export.jsonl");
        await source.Database.Exporter.ExportJsonLinesAsync(path);

        List<JsonObject> records = ReadRecords(path);
        Assert.DoesNotContain(records, record => (Guid?)record["id"] == malformedItemId);
        Assert.DoesNotContain(
            records,
            record => ((string?)record["recordType"] is "itemAttachment" or "itemAttachmentChunk") &&
                      (Guid?)record["itemId"] == malformedItemId);
    }

    [Fact]
    public async Task RoundTrip_WithAMultiChunkAttachment_PreservesEveryByte()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        Guid containerId = await source.AddContainerAsync("Gear box", ReservedContainers.MainId);
        byte[] bytes = BuildBytes(200 * 1024);
        ItemAttachmentView added = await source.Attachments.AddAsync(
            containerId, "large.bin", null, new MemoryStream(bytes));
        string path = Path.Combine(Db.Directory, "multi-chunk.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path, includeAttachments: true);

        List<JsonObject> chunks = ReadRecords(path)
            .Where(record => (string?)record["recordType"] == "itemAttachmentChunk")
            .ToList();
        Assert.Equal(3, chunks.Count);

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(path);

        NodeDetails imported = await FindContainerAsync(target, "Gear box");
        NodeDetails attachmentItem = await FindContentItemAsync(
            target,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        ItemAttachmentView attachment = attachmentItem.Attachment!;
        Assert.Equal(bytes.LongLength, attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), attachment.Sha256);
        Assert.Equal(bytes, await ReadAttachmentAsync(target, attachment.Id));
        Assert.Equal(added.Id, attachment.Id);
    }

    [Fact]
    public async Task Import_AVersion3FileWithContainerContent_ConvertsToItemContent()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> v4Records = ReadRecords(source.Path);
        List<JsonObject> v3Records = BuildVersion3Records(v4Records, source.ContainerId);

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(WriteRecords(v3Records));

        NodeDetails imported = await FindContainerAsync(target, "Gear box");
        Assert.Equal(source.ContainerId, imported.Id);

        NodeDetails note = await FindContentItemAsync(target, imported.Id, BuiltInTypes.NoteItemTypeId);
        Assert.Equal("Gear box notes\nSecond line", note.NoteText);

        NodeDetails list = await FindContentItemAsync(target, imported.Id, BuiltInTypes.ListItemTypeId);
        Assert.Equal(["Water", "Radio", "Batteries"], list.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([false, true, false], list.ListEntries!.Select(item => item.IsChecked).ToArray());
        Assert.Equal([0, 1, 2], list.ListEntries!.Select(item => item.DisplayOrder).ToArray());

        NodeDetails attachmentItem = await FindContentItemAsync(
            target,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        ItemAttachmentView attachment = attachmentItem.Attachment!;
        Assert.Equal("kit.txt", attachment.FileName);
        Assert.Equal(source.AttachmentBytes.LongLength, attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(source.AttachmentBytes), attachment.Sha256);
        Assert.Equal(source.AttachmentBytes, await ReadAttachmentAsync(target, attachment.Id));
    }

    [Fact]
    public async Task Import_AVersion3FileWithAnItemAttachmentChunk_IsRejected()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> v3Records = BuildVersion3Records(ReadRecords(source.Path), source.ContainerId);

        // A version-4 item chunk has no meaning in a version-3 file, which keeps
        // its bytes on containerAttachmentChunk records.
        v3Records.Add(new JsonObject
        {
            ["recordType"] = "itemAttachmentChunk",
            ["attachmentId"] = source.AttachmentItemId,
            ["sequence"] = 0,
            ["contentBase64"] = Convert.ToBase64String([1, 2, 3]),
        });

        ImportException exception = await AssertRejectedAsync(WriteRecords(v3Records));

        Assert.Contains("require export format version 4", exception.Message);
    }

    [Fact]
    public async Task Import_AVersion3ChunkAboveTheTextBudget_IsChargedToTheAttachmentBudgetOnly()
    {
        // Version 3 base64 chunks are legacy containerAttachmentChunk records.
        // Their bytes belong to the attachment budget; charging them to the text
        // budget as well would reject a legal file whose text is small but whose
        // encoded attachment is not.
        const long TextBudget = 500_000;
        await using ContentSource source = await CreateSourceAsync(attachmentLength: 480 * 1024);
        List<JsonObject> v3Records = BuildVersion3Records(ReadRecords(source.Path), source.ContainerId);

        // The 480 KiB blob exports as five 131,072-byte base64 chunks (655,360 bytes
        // total), strictly above the 500,000-byte text budget, while the non-chunk
        // baseline metadata stays comfortably below it. The file is therefore
        // rejected only if the chunks are double-charged against the text budget.
        List<JsonObject> chunks = v3Records
            .Where(record => (string?)record["recordType"] == "containerAttachmentChunk")
            .ToList();
        Assert.Equal(5, chunks.Count);
        Assert.True(chunks.Sum(chunk => (long)((string)chunk["contentBase64"]!).Length) > TextBudget);

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.ImporterWithLimits(new ImportLimits { MaxCumulativeTextBytes = TextBudget })
            .ImportJsonLinesAsync(WriteRecords(v3Records));

        NodeDetails imported = await FindContainerAsync(target, "Gear box");
        NodeDetails attachmentItem = await FindContentItemAsync(
            target,
            imported.Id,
            BuiltInTypes.AttachmentItemTypeId);
        Assert.Equal(
            source.AttachmentBytes,
            await ReadAttachmentAsync(target, attachmentItem.Attachment!.Id));
    }

    [Fact]
    public async Task Import_WithAForgedBuiltInItemTypeKind_IsRejected()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int typeIndex = records.FindIndex(record =>
            (string?)record["recordType"] == "itemType" &&
            (Guid?)record["id"] == BuiltInTypes.NoteItemTypeId);
        Assert.True(typeIndex >= 0);
        records[typeIndex]["kind"] = "Attachment";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(typeIndex + 1, exception.SourceLine);
        Assert.Contains("catalogue requires", exception.Message);
    }

    [Fact]
    public async Task Import_WithATamperedChunkBase64_IsRejectedAtTheChunkLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int chunkIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachmentChunk");
        records[chunkIndex]["contentBase64"] = "!!!not-base64!!!";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(chunkIndex + 1, exception.SourceLine);
        Assert.Contains("not valid base64", exception.Message);
    }

    [Fact]
    public async Task Import_WithAWrongAttachmentHash_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["sha256"] = new string('0', 64);

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("does not match its SHA-256", exception.Message);
    }

    [Fact]
    public async Task Import_WithADeclaredLengthLargerThanTheChunks_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["length"] = source.AttachmentBytes.LongLength + 1;

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("bytes but declares", exception.Message);
    }

    [Fact]
    public async Task Import_WithADeclaredLengthSmallerThanTheChunks_IsRejectedAtTheChunkLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["length"] = source.AttachmentBytes.LongLength - 1;
        int lastChunkIndex = records.FindLastIndex(record => (string?)record["recordType"] == "itemAttachmentChunk");

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(lastChunkIndex + 1, exception.SourceLine);
        Assert.Contains("more bytes than the declared length", exception.Message);
    }

    [Fact]
    public async Task Import_WithNoChunkForAnAttachment_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records.RemoveAll(record => (string?)record["recordType"] == "itemAttachmentChunk");

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("has no content chunks", exception.Message);
    }

    [Fact]
    public async Task Import_WithADuplicateChunk_IsRejectedAtTheDuplicateLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int chunkIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachmentChunk");
        records.Insert(chunkIndex + 1, records[chunkIndex].DeepClone().AsObject());

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(chunkIndex + 2, exception.SourceLine);
        Assert.Contains("numbered contiguously", exception.Message);
    }

    [Fact]
    public async Task Import_WithOutOfOrderChunks_IsRejectedAtTheFirstMisnumberedLine()
    {
        await using ContentSource source = await CreateSourceAsync(200 * 1024);
        List<JsonObject> records = ReadRecords(source.Path);
        List<JsonObject> chunks = records
            .Where(record => (string?)record["recordType"] == "itemAttachmentChunk")
            .ToList();
        Assert.True(chunks.Count >= 2);

        // Swap the first two chunks while leaving their sequence numbers alone.
        int firstIndex = records.IndexOf(chunks[0]);
        int secondIndex = records.IndexOf(chunks[1]);
        (records[firstIndex], records[secondIndex]) = (records[secondIndex], records[firstIndex]);

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(firstIndex + 1, exception.SourceLine);
        Assert.Contains("expected sequence 0 but found 1", exception.Message);
    }

    [Fact]
    public async Task Import_WithAChunkForAnUnknownAttachment_IsRejectedAtThatChunkLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int chunkIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachmentChunk");
        records[chunkIndex]["attachmentId"] = Guid.NewGuid();

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(chunkIndex + 1, exception.SourceLine);
        Assert.Contains("not in the source", exception.Message);
    }

    [Fact]
    public async Task Import_WithADuplicateAttachmentRecord_IsRejectedAtTheDuplicateLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records.Insert(attachmentIndex + 1, records[attachmentIndex].DeepClone().AsObject());

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 2, exception.SourceLine);
        Assert.Contains("Duplicate item attachment id", exception.Message);
    }

    [Fact]
    public async Task Import_WithANonDisplayAttachmentFileName_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["fileName"] = "..\\evil.txt";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("not a plain display file name", exception.Message);
    }

    [Theory]
    [InlineData("report:2024*.txt")]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("notes.txt ")]
    public async Task Import_WithANonCanonicalAttachmentFileName_IsRejectedAtTheMetadataLine(string fileName)
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["fileName"] = fileName;

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("not a plain display file name", exception.Message);
    }

    [Fact]
    public async Task Import_WithAControlCharacterInAnAttachmentFileName_ReportsItSafely()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");

        // A raw name from an untrusted file must not reach the desktop or MCP
        // error text as terminal control sequences. The zero length makes the
        // reader echo the name before the validator ever runs.
        records[attachmentIndex]["fileName"] = "evil\u0007\u001B[31m.txt";
        records[attachmentIndex]["length"] = 0;

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("must be between 1 and", exception.Message);
        Assert.Contains("evil", exception.Message);
        Assert.DoesNotContain(exception.Message, char.IsControl);
    }

    [Fact]
    public async Task Import_WithAControlCharacterInAnAttachmentFileName_IsRejectedWithoutRawControlCharacters()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");

        // Otherwise valid, so the reader accepts it and the validator reports
        // the name. That message must not carry the raw control characters.
        records[attachmentIndex]["fileName"] = "evil\u0007name.txt";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("not a plain display file name", exception.Message);
        Assert.Contains("evil", exception.Message);
        Assert.DoesNotContain(exception.Message, char.IsControl);
    }

    [Fact]
    public async Task Import_WithAnOverlongAttachmentFileName_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["fileName"] =
            new string('a', ItemContentRules.MaxAttachmentFileNameLength + 40) + ".txt";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("longer than", exception.Message);
    }

    [Fact]
    public async Task Import_WithMoreThanFiftyAttachmentsOnOneContainer_IsRejectedAtTheFiftyFirstItem()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject itemTemplate = FindContentItemRecord(
            records,
            source.ContainerId,
            BuiltInTypes.AttachmentItemTypeId);
        JsonObject metadataTemplate = records.Single(record =>
            (string?)record["recordType"] == "itemAttachment");
        JsonObject chunkTemplate = records.Single(record =>
            (string?)record["recordType"] == "itemAttachmentChunk");

        for (int index = 1; index < ItemContentRules.MaxAttachmentsPerContainer + 1; index++)
        {
            Guid id = Guid.NewGuid();

            JsonObject item = itemTemplate.DeepClone().AsObject();
            item["id"] = id;
            item["name"] = $"copy {index}.txt";
            records.Add(item);

            JsonObject metadata = metadataTemplate.DeepClone().AsObject();
            metadata["itemId"] = id;
            records.Add(metadata);

            JsonObject chunk = chunkTemplate.DeepClone().AsObject();
            chunk["attachmentId"] = id;
            records.Add(chunk);
        }

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Contains(
            $"more than {ItemContentRules.MaxAttachmentsPerContainer} Attachment items",
            exception.Message);
    }

    [Fact]
    public async Task Import_OverTheConfiguredAttachmentBudget_IsRejectedAtTheChunkLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        int chunkIndex = ReadRecords(source.Path)
            .FindIndex(record => (string?)record["recordType"] == "itemAttachmentChunk");

        string before = await DatabaseSnapshot.CaptureAsync(Db);
        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.ImporterWithLimits(new ImportLimits { MaxAttachmentBytes = 1024 })
                .ImportJsonLinesAsync(source.Path));

        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
        Assert.Equal(chunkIndex + 1, exception.SourceLine);
        Assert.Contains("exceeds the import limit", exception.Message);
    }

    [Fact]
    public async Task ImportThatWouldExceedTheTargetDatabaseBudget_IsRejectedAndRolledBack()
    {
        await using ContentSource source = await CreateSourceAsync();

        // Put the target at 260 MiB of counted attachment length. Spreading the
        // rows keeps every container inside its own 100 MiB budget.
        await SeedTargetNearTheDatabaseBudgetAsync();

        string before = await DatabaseSnapshot.CaptureAsync(Db);
        int containersBefore = await Db.CountContainersAsync();

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportJsonLinesAsync(source.Path));

        Assert.Contains("would put the target database over", exception.Message);
        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
        Assert.Equal(containersBefore, await Db.CountContainersAsync());
    }

    [Fact]
    public async Task Import_WithAZeroLengthAttachment_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["length"] = 0;

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("must be between 1 and", exception.Message);
    }

    [Fact]
    public async Task Import_WithAnAttachmentLengthAboveThePerFileLimit_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["length"] = ItemContentRules.MaxAttachmentBytes + 1;

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("must be between 1 and", exception.Message);
    }

    [Fact]
    public async Task Import_WithAControlCharacterInContentType_IsRejectedAtTheMetadataLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["contentType"] = "text/plain\r\nX";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("content type", exception.Message);
    }

    [Fact]
    public async Task Import_WithUnnormalisedNoteText_IsRejectedAtTheNoteLine()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int noteIndex = records.FindIndex(record => (string?)record["recordType"] == "itemNote");
        records[noteIndex]["text"] = "  trailing  ";

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(noteIndex + 1, exception.SourceLine);
        Assert.Contains("not normalised", exception.Message);
    }

    [Fact]
    public async Task Import_WithADuplicateChecklistDisplayOrder_IsRejectedAtTheSecondEntry()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        List<int> indexes = records
            .Select((record, index) => (record, index))
            .Where(item => (string?)item.record["recordType"] == "itemListEntry")
            .Select(item => item.index)
            .ToList();
        Assert.True(indexes.Count >= 2);
        records[indexes[1]]["displayOrder"] = records[indexes[0]]["displayOrder"]!.GetValue<int>();

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(indexes[1] + 1, exception.SourceLine);
        Assert.Contains("more than one entry at display order", exception.Message);
    }

    [Fact]
    public async Task Import_WithChecklistEntriesOnANonListOwner_IsRejected()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject noteItem = FindContentItemRecord(
            records,
            source.ContainerId,
            BuiltInTypes.NoteItemTypeId);
        int entryIndex = records.FindIndex(record => (string?)record["recordType"] == "itemListEntry");
        records[entryIndex]["itemId"] = (Guid?)noteItem["id"];

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(entryIndex + 1, exception.SourceLine);
        Assert.Contains("non-List item", exception.Message);
    }

    [Fact]
    public async Task Import_UnallocatedContentItems_AttachToTheTargetUnallocated()
    {
        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await source.Inventory.CreateItemAsync(new CreateItemRequest(
            "Source note",
            BuiltInTypes.NoteItemTypeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            [],
            NoteText: "Source note text"));
        string path = Path.Combine(Db.Directory, "unallocated-content.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path, includeAttachments: true);

        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Target note",
            BuiltInTypes.NoteItemTypeId,
            ReservedContainers.UnallocatedId,
            1,
            null,
            null,
            [],
            NoteText: "Target note text"));

        await Db.Importer.ImportJsonLinesAsync(path);

        IReadOnlyList<NodeSummary> children = await Db.Tree.GetChildrenAsync(ReservedContainers.UnallocatedId);
        NodeSummary sourceNote = Assert.Single(children, child => child.Name == "Source note");
        NodeSummary targetNote = Assert.Single(children, child => child.Name == "Target note");
        Assert.Equal("Source note text", (await Db.GetNodeAsync(sourceNote.Id)).NoteText);
        Assert.Equal("Target note text", (await Db.GetNodeAsync(targetNote.Id)).NoteText);
        Assert.Equal(ReservedContainers.UnallocatedId, (await Db.GetNodeAsync(sourceNote.Id)).ParentContainerId);
    }

    [Fact]
    public void ImportLimits_TextBudgetCoversTheLargestLegalSource()
    {
        Assert.Equal(
            (long)ImportLimits.DefaultMaxSourceFileBytes,
            ImportLimits.DefaultMaxCumulativeTextBytes);
    }

    [Fact]
    public async Task RoundTrip_WithThreeMegabytesOfNoteText_Succeeds()
    {
        string notes = new('n', ItemContentRules.MaxNotesLength);
        const int ContainerCount = 2;
        const int NotesPerContainer = ItemContentRules.MaxNoteItemsPerContainer;

        for (int index = 0; index < ContainerCount; index++)
        {
            Guid containerId = await Db.Inventory.CreateContainerAsync(new CreateContainerRequest(
                $"Notes box {index}",
                TestInventory.BoxContainerTypeId,
                ReservedContainers.MainId,
                []));

            for (int noteIndex = 0; noteIndex < NotesPerContainer; noteIndex++)
            {
                await Db.Inventory.CreateItemAsync(new CreateItemRequest(
                    $"Note {index}-{noteIndex}",
                    BuiltInTypes.NoteItemTypeId,
                    containerId,
                    1,
                    null,
                    null,
                    [],
                    NoteText: notes));
            }
        }

        string path = Path.Combine(Db.Directory, "many-notes.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(path, includeAttachments: true);

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(path);

        await using InventoryDbContext context = await target.CreateContextAsync();
        List<string?> stored = await context.ItemNotes
            .AsNoTracking()
            .Select(note => note.Text)
            .ToListAsync();
        long totalNotes = stored.Sum(value => (long)(value?.Length ?? 0));

        Assert.True(
            totalNotes >= 3_000_000,
            $"Expected several megabytes of note text, found {totalNotes} characters.");
    }

    [Fact]
    public async Task Import_AVersion3FileWithWhitespaceOnlyNotes_CreatesNoNoteItem()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> v3Records = BuildVersion3Records(ReadRecords(source.Path), source.ContainerId);
        JsonObject container = Assert.Single(
            v3Records,
            record => (string?)record["recordType"] == "container" &&
                      (Guid?)record["id"] == source.ContainerId);
        container["notes"] = "  \n\t ";

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(WriteRecords(v3Records));

        NodeDetails imported = await FindContainerAsync(target, "Gear box");
        IReadOnlyList<NodeSummary> children = await target.Tree.GetChildrenAsync(imported.Id);
        Assert.DoesNotContain(children, child => child.TypeId == BuiltInTypes.NoteItemTypeId);
    }

    [Fact]
    public async Task Import_WithNoteContentOnANonNoteItem_IsRejected()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        Guid foodItemId = (Guid)records.Single(record =>
            (string?)record["recordType"] == "item" &&
            (string?)record["name"] == "Torch")["id"]!;
        int noteIndex = records.FindIndex(record => (string?)record["recordType"] == "itemNote");
        records[noteIndex]["itemId"] = foodItemId;

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(noteIndex + 1, exception.SourceLine);
        Assert.Contains("non-Note item", exception.Message);
    }

    [Fact]
    public async Task Import_WithAttachmentContentOnANonAttachmentItem_IsRejected()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        Guid foodItemId = (Guid)records.Single(record =>
            (string?)record["recordType"] == "item" &&
            (string?)record["name"] == "Torch")["id"]!;
        int attachmentIndex = records.FindIndex(record => (string?)record["recordType"] == "itemAttachment");
        records[attachmentIndex]["itemId"] = foodItemId;

        // Chunks are keyed by the owning item id as well, so move them with the
        // metadata; otherwise the reader rejects the chunk before validation.
        foreach (JsonObject chunk in records.Where(record =>
                     (string?)record["recordType"] == "itemAttachmentChunk" &&
                     (Guid?)record["attachmentId"] == source.AttachmentItemId))
        {
            chunk["attachmentId"] = foodItemId;
        }

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(attachmentIndex + 1, exception.SourceLine);
        Assert.Contains("non-Attachment item", exception.Message);
    }

    [Fact]
    public async Task Import_WithAnAttachmentItemWhoseContentIsMissing_IsRejected()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int itemIndex = records.FindIndex(record =>
            (string?)record["recordType"] == "item" &&
            (Guid?)record["id"] == source.AttachmentItemId);
        records.RemoveAll(record =>
            (string?)record["recordType"] is "itemAttachment" or "itemAttachmentChunk");

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(itemIndex + 1, exception.SourceLine);
        Assert.Contains("has no attachment content", exception.Message);
    }

    [Fact]
    public async Task Import_WithADuplicateNoteRowForOneItem_IsRejectedAtTheSecondRow()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        int noteIndex = records.FindIndex(record => (string?)record["recordType"] == "itemNote");
        records.Insert(noteIndex + 1, records[noteIndex].DeepClone().AsObject());

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Equal(noteIndex + 2, exception.SourceLine);
        Assert.Contains("more than one note row", exception.Message);
    }

    [Fact]
    public async Task Import_WithMoreThanFiftyNoteItemsOnOneContainer_IsRejectedAtTheFiftyFirstItem()
    {
        await using ContentSource source = await CreateSourceAsync();
        List<JsonObject> records = ReadRecords(source.Path);
        JsonObject itemTemplate = FindContentItemRecord(
            records,
            source.ContainerId,
            BuiltInTypes.NoteItemTypeId);
        JsonObject noteTemplate = records.Single(record => (string?)record["recordType"] == "itemNote");

        for (int index = 1; index < ItemContentRules.MaxNoteItemsPerContainer + 1; index++)
        {
            Guid id = Guid.NewGuid();

            JsonObject item = itemTemplate.DeepClone().AsObject();
            item["id"] = id;
            item["name"] = $"Note {index}";
            records.Add(item);

            JsonObject note = noteTemplate.DeepClone().AsObject();
            note["itemId"] = id;
            records.Add(note);
        }

        ImportException exception = await AssertRejectedAsync(WriteRecords(records));

        Assert.Contains(
            $"more than {ItemContentRules.MaxNoteItemsPerContainer} Note items",
            exception.Message);
    }

    private async Task<ImportException> AssertRejectedAsync(string path)
    {
        string before = await DatabaseSnapshot.CaptureAsync(Db);

        ImportException exception = await Assert.ThrowsAsync<ImportException>(
            () => Db.Importer.ImportJsonLinesAsync(path));

        await DatabaseSnapshot.AssertUnchangedAsync(Db, before);
        return exception;
    }

    private async Task SeedTargetNearTheDatabaseBudgetAsync()
    {
        Guid first = await Db.AddContainerAsync("Budget one", ReservedContainers.MainId);
        Guid second = await Db.AddContainerAsync("Budget two", ReservedContainers.MainId);
        Guid third = await Db.AddContainerAsync("Budget three", ReservedContainers.MainId);

        for (int index = 0; index < 9; index++)
        {
            await SeedStoredAttachmentAsync(first, ItemContentRules.MaxAttachmentBytes);
            await SeedStoredAttachmentAsync(second, ItemContentRules.MaxAttachmentBytes);
        }

        for (int index = 0; index < 8; index++)
        {
            await SeedStoredAttachmentAsync(third, ItemContentRules.MaxAttachmentBytes);
        }
    }

    private async Task<ContentSource> CreateSourceAsync(int attachmentLength = 2048)
    {
        TestDatabase source = await TestDatabase.CreateAsync(Clock);
        byte[] bytes = BuildBytes(attachmentLength);

        Guid containerId = await source.Inventory.CreateContainerAsync(new CreateContainerRequest(
            "Gear box",
            TestInventory.BoxContainerTypeId,
            ReservedContainers.MainId,
            []));

        Guid noteItemId = await source.Inventory.CreateItemAsync(new CreateItemRequest(
            "Notes",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: "Gear box notes\nSecond line"));

        Guid listItemId = await source.Inventory.CreateItemAsync(new CreateItemRequest(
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
                new ItemListEntryInput(null, "Batteries", false),
            ]));

        ItemAttachmentView attachment = await source.Attachments.AddAsync(
            containerId, "kit.txt", null, new MemoryStream(bytes));

        await source.AddItemAsync("Torch", containerId);

        string path = Path.Combine(Db.Directory, $"content-{Guid.NewGuid():N}.jsonl");
        await source.Exporter.ExportJsonLinesAsync(path, includeAttachments: true);

        return new ContentSource(
            source,
            containerId,
            noteItemId,
            listItemId,
            attachment.Id,
            path,
            bytes);
    }

    private static JsonObject FindContentItemRecord(
        List<JsonObject> records,
        Guid containerId,
        Guid typeId) =>
        Assert.Single(
            records,
            record => (string?)record["recordType"] == "item" &&
                      (Guid?)record["containerId"] == containerId &&
                      (Guid?)record["itemTypeId"] == typeId);

    private static async Task<NodeDetails> FindContainerAsync(TestDatabase database, string name)
    {
        IReadOnlyList<ContainerChoice> choices = await database.Tree.GetContainerChoicesAsync();
        ContainerChoice match = Assert.Single(choices, choice => choice.Name == name);
        return await database.GetNodeAsync(match.Id);
    }

    private static async Task<NodeDetails> FindContentItemAsync(
        TestDatabase database,
        Guid containerId,
        Guid typeId)
    {
        IReadOnlyList<NodeSummary> children = await database.Tree.GetChildrenAsync(containerId);
        Guid itemId = Assert.Single(children, child => child.TypeId == typeId).Id;
        return await database.GetNodeAsync(itemId);
    }

    private static async Task<byte[]> ReadAttachmentAsync(TestDatabase database, Guid attachmentId)
    {
        using ItemAttachmentContent content = await database.Attachments.OpenReadAsync(attachmentId);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private async Task SeedStoredAttachmentAsync(Guid containerId, long length)
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();

        Item seedItem = new()
        {
            Id = Guid.NewGuid(),
            Name = "seed.bin",
            ItemTypeId = BuiltInTypes.AttachmentItemTypeId,
            ContainerId = containerId,
            Quantity = 1,
            CreatedAt = Db.Clock.GetUtcNow(),
            UpdatedAt = Db.Clock.GetUtcNow(),
        };

        context.Items.Add(seedItem);

        context.ItemAttachments.Add(new ItemAttachment
        {
            ItemId = seedItem.Id,
            FileName = "seed.bin",
            ContentType = null,
            Length = length,
            Sha256 = ItemContentRules.ComputeSha256([1]),
            Content = [1],
            CreatedAt = Db.Clock.GetUtcNow(),
        });

        await context.SaveChangesAsync();
    }

    private string WriteRecords(IEnumerable<JsonObject> records)
    {
        string path = Path.Combine(Db.Directory, $"mutated-{Guid.NewGuid():N}.jsonl");
        File.WriteAllText(
            path,
            string.Join("\n", records.Select(record => record.ToJsonString())) + "\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static List<JsonObject> ReadRecords(string path) =>
        File.ReadAllLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonNode.Parse(line)!.AsObject())
            .ToList();

    private static byte[] BuildBytes(int length)
    {
        byte[] bytes = new byte[length];

        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)((index * 29 + 11) % 251);
        }

        return bytes;
    }

    /// <summary>
    /// Converts a version 4 export into the version 3 shape by moving the Note,
    /// List, and Attachment items owned by <paramref name="containerId"/> back
    /// onto the container as container-owned content. The source records are not
    /// modified. The converted records keep the original ids so the imported
    /// content can be matched against the source.
    /// </summary>
    private static List<JsonObject> BuildVersion3Records(List<JsonObject> v4Records, Guid containerId)
    {
        List<JsonObject> v3Records = v4Records.Select(record => (JsonObject)record.DeepClone()).ToList();
        v3Records[0]["formatVersion"] = 3;

        JsonObject container = Assert.Single(
            v3Records,
            record => (string?)record["recordType"] == "container" &&
                      (Guid?)record["id"] == containerId);

        List<JsonObject> contentItems = v3Records
            .Where(record => (string?)record["recordType"] == "item" &&
                             (Guid?)record["containerId"] == containerId &&
                             ((Guid?)record["itemTypeId"] == BuiltInTypes.NoteItemTypeId ||
                              (Guid?)record["itemTypeId"] == BuiltInTypes.ListItemTypeId ||
                              (Guid?)record["itemTypeId"] == BuiltInTypes.AttachmentItemTypeId))
            .ToList();

        HashSet<Guid> contentItemIds = contentItems
            .Select(item => (Guid)item["id"]!)
            .ToHashSet();

        List<JsonObject> containerListItems = [];
        List<JsonObject> containerAttachments = [];
        List<JsonObject> containerAttachmentChunks = [];

        foreach (JsonObject contentItem in contentItems)
        {
            Guid itemId = (Guid)contentItem["id"]!;
            Guid? itemTypeId = (Guid?)contentItem["itemTypeId"];

            if (itemTypeId == BuiltInTypes.NoteItemTypeId)
            {
                JsonObject? note = v3Records.SingleOrDefault(
                    record => (string?)record["recordType"] == "itemNote" &&
                              (Guid?)record["itemId"] == itemId);
                if (note is not null)
                {
                    container["notes"] = note["text"]?.DeepClone();
                    v3Records.Remove(note);
                }
            }
            else if (itemTypeId == BuiltInTypes.ListItemTypeId)
            {
                foreach (JsonObject entry in v3Records
                             .Where(record => (string?)record["recordType"] == "itemListEntry" &&
                                              (Guid?)record["itemId"] == itemId)
                             .ToList())
                {
                    containerListItems.Add(new JsonObject
                    {
                        ["recordType"] = "containerListItem",
                        ["id"] = entry["id"]?.DeepClone(),
                        ["containerId"] = containerId.ToString(),
                        ["text"] = entry["text"]?.DeepClone(),
                        ["isChecked"] = entry["isChecked"]?.DeepClone(),
                        ["displayOrder"] = entry["displayOrder"]?.DeepClone(),
                    });
                    v3Records.Remove(entry);
                }
            }
            else if (itemTypeId == BuiltInTypes.AttachmentItemTypeId)
            {
                JsonObject? attachment = v3Records.SingleOrDefault(
                    record => (string?)record["recordType"] == "itemAttachment" &&
                              (Guid?)record["itemId"] == itemId);
                if (attachment is not null)
                {
                    containerAttachments.Add(new JsonObject
                    {
                        ["recordType"] = "containerAttachment",
                        ["id"] = attachment["itemId"]?.DeepClone(),
                        ["containerId"] = containerId.ToString(),
                        ["fileName"] = attachment["fileName"]?.DeepClone(),
                        ["contentType"] = attachment["contentType"]?.DeepClone(),
                        ["length"] = attachment["length"]?.DeepClone(),
                        ["sha256"] = attachment["sha256"]?.DeepClone(),
                    });

                    foreach (JsonObject chunk in v3Records
                                 .Where(record => (string?)record["recordType"] == "itemAttachmentChunk" &&
                                                  (Guid?)record["attachmentId"] == itemId)
                                 .ToList())
                    {
                        containerAttachmentChunks.Add(new JsonObject
                        {
                            ["recordType"] = "containerAttachmentChunk",
                            ["attachmentId"] = chunk["attachmentId"]?.DeepClone(),
                            ["sequence"] = chunk["sequence"]?.DeepClone(),
                            ["contentBase64"] = chunk["contentBase64"]?.DeepClone(),
                        });
                        v3Records.Remove(chunk);
                    }

                    v3Records.Remove(attachment);
                }
            }
        }

        v3Records.RemoveAll(record => (string?)record["recordType"] == "item" &&
                                      contentItemIds.Contains((Guid)record["id"]!));

        // Rebuild the record order the version 3 reader expects: type metadata and
        // containers first, then container-owned content, then ordinary items and
        // field values. The reader tolerates other orders, but matching the
        // documented shape keeps the test honest.
        List<JsonObject> ordered = [];
        ordered.AddRange(v3Records.Where(record =>
            (string?)record["recordType"] is "manifest" or "containerType" or "itemType" or
                "containerFieldDefinition" or "itemFieldDefinition" or "container"));
        ordered.AddRange(containerListItems);
        ordered.AddRange(containerAttachments);
        ordered.AddRange(containerAttachmentChunks);
        ordered.AddRange(v3Records.Where(record =>
            (string?)record["recordType"] is "item" or "containerFieldValue" or "itemFieldValue"));

        return ordered;
    }

    private sealed record ContentSource(
        TestDatabase Database,
        Guid ContainerId,
        Guid NoteItemId,
        Guid ListItemId,
        Guid AttachmentItemId,
        string Path,
        byte[] AttachmentBytes) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }
}
