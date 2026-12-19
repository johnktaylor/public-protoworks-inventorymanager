using System.Text;
using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Streams a JSON Lines snapshot into an <see cref="ImportDocument"/>. Nothing
/// is written to the database here; the shared validator and writer decide
/// whether the data is acceptable.
/// </summary>
internal static class JsonLinesReader
{
    public static async Task<ImportDocument> ReadAsync(
        string sourcePath,
        ImportLimits limits,
        CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullPath))
        {
            throw new ImportException("The import file was not found.");
        }

        long fileLength = new FileInfo(fullPath).Length;

        if (fileLength > limits.MaxSourceFileBytes)
        {
            throw new ImportException(
                $"The import file is larger than the {limits.FileSizeLimitText} import limit.");
        }

        ImportDocument document = new();
        ImportBudget budget = new(limits);
        Dictionary<Guid, ImportedItemAttachment> attachmentsById = [];
        Dictionary<Guid, AttachmentChunkAccumulator> chunkAccumulators = [];
        List<LegacyContainerNote> legacyNotes = [];
        List<LegacyListItem> legacyListItems = [];
        List<LegacyContainerAttachment> legacyAttachments = [];
        bool manifestSeen = false;
        int lineNumber = 0;

        await using FileStream stream = new(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        BoundedLineReader lineReader = new(reader);

        try
        {
            while (true)
            {
                string? line = await lineReader.ReadLineAsync(lineNumber + 1, cancellationToken);
                if (line is null)
                {
                    break;
                }

                lineNumber++;

                // Count every line read, including blank ones: otherwise a file
                // of nothing but newlines would force hundreds of millions of
                // reads without ever hitting the record budget.
                budget.CountRecord(lineNumber);

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                string recordType = ReadRecordType(line, lineNumber, budget);

                if (!manifestSeen && recordType != JsonRecordTypes.Manifest)
                {
                    throw new ImportException("The first record must be the manifest.", lineNumber);
                }

                switch (recordType)
                {
                    case JsonRecordTypes.Manifest:
                        if (manifestSeen)
                        {
                            throw new ImportException("The file contains more than one manifest.", lineNumber);
                        }

                        ManifestRecord manifest = Deserialize<ManifestRecord>(line, lineNumber);
                        if (!JsonLinesFormat.IsSupportedVersion(manifest.FormatVersion))
                        {
                            throw new ImportException(
                                $"Unsupported export format version {manifest.FormatVersion}. " +
                                $"This app reads versions {JsonLinesFormat.MinimumFormatVersion} to " +
                                $"{JsonLinesFormat.FormatVersion}.",
                                lineNumber);
                        }

                        document.Manifest = new ManifestInfo(
                            manifest.FormatVersion,
                            manifest.ExportedAt,
                            manifest.AppVersion);
                        manifestSeen = true;
                        break;

                    case JsonRecordTypes.ContainerType:
                        ContainerTypeRecord containerType = Deserialize<ContainerTypeRecord>(line, lineNumber);
                        document.ContainerTypes.Add(new ImportedContainerType(
                            containerType.Id,
                            containerType.Name,
                            containerType.IsBuiltIn,
                            containerType.IsSystem,
                            containerType.DisplayOrder,
                            lineNumber,
                            containerType.IconKey));
                        break;

                    case JsonRecordTypes.ItemType:
                        ItemTypeRecord itemType = Deserialize<ItemTypeRecord>(line, lineNumber);
                        document.ItemTypes.Add(new ImportedItemType(
                            itemType.Id,
                            itemType.Name,
                            itemType.Kind,
                            itemType.IsBuiltIn,
                            itemType.DisplayOrder,
                            lineNumber,
                            itemType.IconKey));
                        break;

                    case JsonRecordTypes.ContainerFieldDefinition:
                        ContainerFieldDefinitionRecord containerDefinition =
                            Deserialize<ContainerFieldDefinitionRecord>(line, lineNumber);
                        document.ContainerFieldDefinitions.Add(new ImportedContainerFieldDefinition(
                            containerDefinition.Id,
                            containerDefinition.ContainerTypeId,
                            containerDefinition.Name,
                            containerDefinition.FieldType,
                            containerDefinition.IsRequired,
                            containerDefinition.DisplayOrder,
                            containerDefinition.HelpText,
                            lineNumber));
                        break;

                    case JsonRecordTypes.ItemFieldDefinition:
                        ItemFieldDefinitionRecord itemDefinition =
                            Deserialize<ItemFieldDefinitionRecord>(line, lineNumber);
                        document.ItemFieldDefinitions.Add(new ImportedItemFieldDefinition(
                            itemDefinition.Id,
                            itemDefinition.ItemTypeId,
                            itemDefinition.Name,
                            itemDefinition.FieldType,
                            itemDefinition.IsRequired,
                            itemDefinition.DisplayOrder,
                            itemDefinition.HelpText,
                            lineNumber));
                        break;

                    case JsonRecordTypes.Container:
                        ContainerRecord container = Deserialize<ContainerRecord>(line, lineNumber);

                        if (container.Notes is not null)
                        {
                            int version = document.Manifest!.FormatVersion;

                            if (version >= 4)
                            {
                                throw new ImportException(
                                    "A container cannot carry notes in format version 4; " +
                                    "container notes are Note items now.",
                                    lineNumber);
                            }

                            if (version < 3)
                            {
                                throw new ImportException(
                                    "Container notes were introduced in export format version 3; " +
                                    $"this file declares version {version}.",
                                    lineNumber);
                            }

                            if (container.Id == ReservedContainers.RootId)
                            {
                                throw new ImportException("Root cannot carry notes.", lineNumber);
                            }

                            legacyNotes.Add(new LegacyContainerNote(
                                container.Id,
                                container.Notes,
                                container.UpdatedAt,
                                lineNumber));
                        }

                        document.Containers.Add(new ImportedContainer(
                            container.Id,
                            container.Name,
                            container.ContainerTypeId,
                            container.ParentContainerId,
                            container.CreatedAt,
                            container.UpdatedAt,
                            lineNumber));
                        break;

                    case JsonRecordTypes.ContainerListItem:
                        RequireLegacyContentVersion(document, lineNumber);
                        legacyListItems.Add(new LegacyListItem(
                            Deserialize<ContainerListItemRecord>(line, lineNumber),
                            lineNumber));
                        break;

                    case JsonRecordTypes.ContainerAttachment:
                        RequireLegacyContentVersion(document, lineNumber);
                        ContainerAttachmentRecord legacyAttachment =
                            Deserialize<ContainerAttachmentRecord>(line, lineNumber);

                        // Reuse the attachment id as the Attachment item id, so the
                        // converted item and its metadata keep the same identity.
                        ImportedItemAttachment convertedAttachment = new(
                            legacyAttachment.Id,
                            legacyAttachment.FileName,
                            legacyAttachment.ContentType,
                            legacyAttachment.Length,
                            legacyAttachment.Sha256,
                            lineNumber);

                        ValidateAttachmentLength(legacyAttachment.Length, legacyAttachment.FileName, lineNumber);

                        attachmentsById.TryAdd(convertedAttachment.ItemId, convertedAttachment);
                        legacyAttachments.Add(new LegacyContainerAttachment(
                            legacyAttachment.Id,
                            legacyAttachment.ContainerId,
                            convertedAttachment,
                            lineNumber));
                        break;

                    case JsonRecordTypes.ContainerAttachmentChunk:
                        RequireLegacyContentVersion(document, lineNumber);
                        ContainerAttachmentChunkRecord legacyChunk =
                            Deserialize<ContainerAttachmentChunkRecord>(line, lineNumber);
                        ReadAttachmentChunk(
                            legacyChunk.AttachmentId,
                            legacyChunk.Sequence,
                            legacyChunk.ContentBase64,
                            lineNumber,
                            attachmentsById,
                            chunkAccumulators,
                            budget);
                        break;

                    case JsonRecordTypes.ItemNote:
                        RequireItemContentVersion(document, lineNumber);
                        ItemNoteRecord note = Deserialize<ItemNoteRecord>(line, lineNumber);
                        document.ItemNotes.Add(new ImportedItemNote(
                            note.ItemId,
                            note.Text,
                            lineNumber));
                        break;

                    case JsonRecordTypes.ItemListEntry:
                        RequireItemContentVersion(document, lineNumber);
                        ItemListEntryRecord listItem = Deserialize<ItemListEntryRecord>(line, lineNumber);
                        document.ItemListEntries.Add(new ImportedItemListEntry(
                            listItem.Id,
                            listItem.ItemId,
                            listItem.Text,
                            listItem.IsChecked,
                            listItem.DisplayOrder,
                            lineNumber));
                        break;

                    case JsonRecordTypes.Item:
                        ItemRecord item = Deserialize<ItemRecord>(line, lineNumber);
                        document.Items.Add(new ImportedItem(
                            item.Id,
                            item.Name,
                            item.ItemTypeId,
                            item.ContainerId,
                            item.Quantity,
                            item.ExpiryDate,
                            item.MaintenanceDate,
                            item.CreatedAt,
                            item.UpdatedAt,
                            lineNumber,
                            item.MinimumQuantity));
                        break;

                    case JsonRecordTypes.ContainerFieldValue:
                        ContainerFieldValueRecord containerValue =
                            Deserialize<ContainerFieldValueRecord>(line, lineNumber);
                        document.ContainerFieldValues.Add(new ImportedContainerFieldValue(
                            containerValue.Id,
                            containerValue.ContainerId,
                            containerValue.FieldDefinitionId,
                            containerValue.NumberValue,
                            containerValue.TextValue,
                            lineNumber));
                        break;

                    case JsonRecordTypes.ItemFieldValue:
                        ItemFieldValueRecord itemValue = Deserialize<ItemFieldValueRecord>(line, lineNumber);
                        document.ItemFieldValues.Add(new ImportedItemFieldValue(
                            itemValue.Id,
                            itemValue.ItemId,
                            itemValue.FieldDefinitionId,
                            itemValue.NumberValue,
                            itemValue.TextValue,
                            lineNumber));
                        break;

                    case JsonRecordTypes.ItemAttachment:
                        RequireItemContentVersion(document, lineNumber);
                        ItemAttachmentRecord attachment = Deserialize<ItemAttachmentRecord>(line, lineNumber);
                        ImportedItemAttachment importedAttachment = new(
                            attachment.ItemId,
                            attachment.FileName,
                            attachment.ContentType,
                            attachment.Length,
                            attachment.Sha256,
                            lineNumber);

                        // Reject an impossible length before any chunk allocates
                        // memory for it; the validator repeats the check.
                        ValidateAttachmentLength(attachment.Length, attachment.FileName, lineNumber);

                        // Duplicate ids are rejected by the validator; keeping the
                        // first one means a chunk can still be attributed.
                        attachmentsById.TryAdd(importedAttachment.ItemId, importedAttachment);
                        document.ItemAttachments.Add(importedAttachment);
                        break;

                    case JsonRecordTypes.ItemAttachmentChunk:
                        RequireItemContentVersion(document, lineNumber);
                        ItemAttachmentChunkRecord itemChunk =
                            Deserialize<ItemAttachmentChunkRecord>(line, lineNumber);
                        ReadAttachmentChunk(
                            itemChunk.AttachmentId,
                            itemChunk.Sequence,
                            itemChunk.ContentBase64,
                            lineNumber,
                            attachmentsById,
                            chunkAccumulators,
                            budget);
                        break;

                    default:
                        throw new ImportException("Unknown record type.", lineNumber);
                }
            }

            // A version 3 file carries container-owned content. Convert it into
            // the item model before validation, exactly as the database migration
            // does, so both import paths agree.
            if (document.Manifest!.FormatVersion == 3)
            {
                ConvertLegacyContainerContent(
                    document,
                    legacyNotes,
                    legacyListItems,
                    legacyAttachments);
            }

            // Materialise each attachment's bytes and release its accumulator
            // immediately, so peak memory is the attachment budget rather than
            // twice that budget. The validator checks the bytes against the
            // declared length and hash.
            foreach (AttachmentChunkAccumulator accumulator in chunkAccumulators.Values)
            {
                accumulator.Attachment.Content = accumulator.ToBytes();
                await accumulator.Stream.DisposeAsync();
            }

            chunkAccumulators.Clear();
        }
        finally
        {
            // Only a parse failure leaves accumulators here.
            foreach (AttachmentChunkAccumulator accumulator in chunkAccumulators.Values)
            {
                await accumulator.Stream.DisposeAsync();
            }
        }

        if (!manifestSeen)
        {
            throw new ImportException("The import file has no manifest record.");
        }

        return document;
    }

    /// <summary>
    /// Decodes one chunk with a strict base64 parser and bounds it by the
    /// declared attachment length, so a hostile line cannot allocate more than
    /// the metadata promised.
    /// </summary>
    private static void ReadAttachmentChunk(
        Guid attachmentId,
        int sequence,
        string contentBase64,
        int lineNumber,
        Dictionary<Guid, ImportedItemAttachment> attachmentsById,
        Dictionary<Guid, AttachmentChunkAccumulator> chunkAccumulators,
        ImportBudget budget)
    {
        if (!attachmentsById.TryGetValue(attachmentId, out ImportedItemAttachment? attachment))
        {
            throw new ImportException(
                "The attachment chunk points at an attachment that is not in the source.",
                lineNumber);
        }

        if (!chunkAccumulators.TryGetValue(attachmentId, out AttachmentChunkAccumulator? accumulator))
        {
            accumulator = new AttachmentChunkAccumulator(attachment);
            chunkAccumulators[attachmentId] = accumulator;
        }

        if (sequence != accumulator.NextSequence)
        {
            throw new ImportException(
                $"Attachment chunks must be numbered contiguously from zero; expected sequence " +
                $"{accumulator.NextSequence} but found {sequence}.",
                lineNumber);
        }

        byte[] decoded;

        try
        {
            decoded = Convert.FromBase64String(contentBase64);
        }
        catch (FormatException)
        {
            throw new ImportException("The attachment chunk is not valid base64.", lineNumber);
        }

        long nextTotal = accumulator.Stream.Length + decoded.Length;

        if (nextTotal > attachment.Length)
        {
            throw new ImportException(
                "The attachment chunks contain more bytes than the declared length.",
                lineNumber);
        }

        if (decoded.LongLength > ItemContentRules.MaxAttachmentBytes)
        {
            throw new ImportException(
                $"An attachment must be {ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytes)} " +
                "or smaller.",
                lineNumber);
        }

        budget.CountAttachmentBytes(decoded.Length, lineNumber);
        accumulator.Stream.Write(decoded);
        accumulator.NextSequence++;
    }

    /// <summary>
    /// Container-owned content records exist only in format version 3. A version
    /// 4 file must use Note, List, and Attachment items instead, and versions 1
    /// and 2 never had container content at all.
    /// </summary>
    private static void RequireLegacyContentVersion(ImportDocument document, int lineNumber)
    {
        int version = document.Manifest!.FormatVersion;

        if (version == 3)
        {
            return;
        }

        throw new ImportException(
            "Container-owned content records are only valid in export format version 3; " +
            $"this file declares version {version}. Note, List, and Attachment items replace " +
            "them in version 4.",
            lineNumber);
    }

    /// <summary>
    /// Item-owned content records exist from format version 4 onwards. A version
    /// 3 file carries its content on containers and is converted after reading.
    /// </summary>
    private static void RequireItemContentVersion(ImportDocument document, int lineNumber)
    {
        int version = document.Manifest!.FormatVersion;

        if (version >= JsonLinesFormat.FirstItemContentVersion)
        {
            return;
        }

        throw new ImportException(
            "Item content records (itemNote, itemListEntry, itemAttachment) require " +
            $"export format version {JsonLinesFormat.FirstItemContentVersion} or later; " +
            $"this file declares version {version}.",
            lineNumber);
    }

    /// <summary>
    /// Rejects an impossible attachment length before any chunk allocates memory
    /// for it. The validator repeats the check against the stored metadata.
    /// </summary>
    private static void ValidateAttachmentLength(long length, string? fileName, int lineNumber)
    {
        if (length <= 0 || length > ItemContentRules.MaxAttachmentBytes)
        {
            throw new ImportException(
                $"Attachment '{ItemContentRules.FormatForMessage(fileName)}' " +
                $"must be between 1 and " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytes)}.",
                lineNumber);
        }
    }

    /// <summary>
    /// Turns version 3 container-owned content into Note, List, and Attachment
    /// items, using the same rules as the database migration: a container's notes
    /// become one Note item, its checklist entries become one List item in the
    /// original order with the checked state kept, and each attachment becomes an
    /// Attachment item whose bytes are already attached to the converted metadata.
    /// Root never carries content. The generated ids are deterministic so a failed
    /// import retried against the same source produces the same ids and cannot
    /// collide with itself.
    /// </summary>
    private static void ConvertLegacyContainerContent(
        ImportDocument document,
        List<LegacyContainerNote> notes,
        List<LegacyListItem> listItems,
        List<LegacyContainerAttachment> attachments)
    {
        if (notes.Count == 0 && listItems.Count == 0 && attachments.Count == 0)
        {
            return;
        }

        // Duplicate container ids are rejected by the validator afterwards; keep
        // the first occurrence so conversion still produces actionable errors.
        Dictionary<Guid, ImportedContainer> containers = [];
        foreach (ImportedContainer container in document.Containers)
        {
            containers.TryAdd(container.Id, container);
        }

        // A container's UpdatedAt carries over so the converted leaves look as old
        // as the content they replace. Fall back to the manifest time only when the
        // container row is absent, which validation rejects later.
        DateTimeOffset exportedAt = document.Manifest!.ExportedAt;

        foreach (LegacyContainerNote note in notes)
        {
            if (note.Text is null || string.IsNullOrWhiteSpace(note.Text))
            {
                // The migration skips an empty note: there is nothing to preserve.
                continue;
            }

            DateTimeOffset timestamp = TimestampFor(note.ContainerId, containers, note.ContainerUpdatedAt, exportedAt);
            Guid itemId = StableIds.Create("jsonl-v3-note-item", $"{note.ContainerId:N}");

            document.Items.Add(new ImportedItem(
                itemId,
                "Notes",
                BuiltInTypes.NoteItemTypeId,
                note.ContainerId,
                1,
                null,
                null,
                timestamp,
                timestamp,
                note.Line));

            document.ItemNotes.Add(new ImportedItemNote(itemId, note.Text, note.Line));
        }

        foreach (IGrouping<Guid, LegacyListItem> group in listItems
                     .GroupBy(listItem => listItem.Record.ContainerId)
                     .OrderBy(group => group.Min(listItem => listItem.Line)))
        {
            LegacyListItem first = group.OrderBy(listItem => listItem.Record.DisplayOrder).First();
            DateTimeOffset timestamp = TimestampFor(
                group.Key,
                containers,
                default,
                exportedAt);
            Guid itemId = StableIds.Create("jsonl-v3-list-item", $"{group.Key:N}");

            document.Items.Add(new ImportedItem(
                itemId,
                "List",
                BuiltInTypes.ListItemTypeId,
                group.Key,
                1,
                null,
                null,
                timestamp,
                timestamp,
                first.Line));

            int order = 0;

            foreach (LegacyListItem entry in group.OrderBy(entry => entry.Record.DisplayOrder))
            {
                document.ItemListEntries.Add(new ImportedItemListEntry(
                    entry.Record.Id,
                    itemId,
                    entry.Record.Text,
                    entry.Record.IsChecked,
                    order,
                    entry.Line));

                order++;
            }
        }

        foreach (LegacyContainerAttachment legacyAttachment in attachments)
        {
            // Version 3 never carried an attachment timestamp, so the manifest's
            // export time is the documented fallback for the converted item.
            DateTimeOffset timestamp = exportedAt;

            document.Items.Add(new ImportedItem(
                legacyAttachment.Attachment.ItemId,
                TruncateAttachmentName(legacyAttachment.Attachment.FileName),
                BuiltInTypes.AttachmentItemTypeId,
                legacyAttachment.ContainerId,
                1,
                null,
                null,
                timestamp,
                timestamp,
                legacyAttachment.Line));

            document.ItemAttachments.Add(legacyAttachment.Attachment);
        }
    }

    private static DateTimeOffset TimestampFor(
        Guid containerId,
        Dictionary<Guid, ImportedContainer> containers,
        DateTimeOffset candidate,
        DateTimeOffset fallback) =>
        containers.TryGetValue(containerId, out ImportedContainer? container)
            ? container.UpdatedAt
            : candidate == default
                ? fallback
                : candidate;

    /// <summary>
    /// The attachment's display name truncated to the node-name limit, exactly as
    /// the database migration does with <c>substr(FileName, 1, 200)</c>. The full
    /// display name stays on the attachment metadata.
    /// </summary>
    private static string TruncateAttachmentName(string fileName) =>
        NameRules.TruncateNodeName(fileName);

    /// <summary>A container's notes as they appeared in a version 3 file.</summary>
    private sealed record LegacyContainerNote(
        Guid ContainerId,
        string? Text,
        DateTimeOffset ContainerUpdatedAt,
        int Line);

    /// <summary>
    /// One container-owned checklist entry as it appeared in a version 3 file,
    /// paired with its 1-based line so ordering errors name the right line.
    /// </summary>
    private sealed record LegacyListItem(
        ContainerListItemRecord Record,
        int Line);

    /// <summary>
    /// A version 3 container attachment whose metadata and bytes are already in
    /// the import document under the converted Attachment item's id.
    /// </summary>
    private sealed record LegacyContainerAttachment(
        Guid Id,
        Guid ContainerId,
        ImportedItemAttachment Attachment,
        int Line);

    /// <summary>Accumulates one attachment's decoded chunks without knowing the whole file.</summary>
    private sealed class AttachmentChunkAccumulator
    {
        public AttachmentChunkAccumulator(ImportedItemAttachment attachment)
        {
            Attachment = attachment;

            // Grow with the bytes actually received: the declared length and the
            // cumulative import budget bound the total, and a hostile metadata
            // record cannot reserve a large buffer before its chunks arrive.
            Stream = new MemoryStream();
        }

        public ImportedItemAttachment Attachment { get; }

        public MemoryStream Stream { get; }

        public int NextSequence { get; set; }

        /// <summary>
        /// Returns the buffer without copying when the declared length and the
        /// stream's backing array are exactly the same; otherwise falls back to
        /// a copy so the array never exposes unused capacity.
        /// </summary>
        public byte[] ToBytes()
        {
            if (Stream.TryGetBuffer(out ArraySegment<byte> buffer) &&
                buffer.Offset == 0 &&
                buffer.Count == Attachment.Length &&
                buffer.Array is { } array &&
                array.LongLength == Attachment.Length)
            {
                return array;
            }

            return Stream.ToArray();
        }
    }

    private static string ReadRecordType(string line, int lineNumber, ImportBudget budget)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(
                line,
                new JsonDocumentOptions { MaxDepth = JsonLinesFormat.MaxJsonDepth });

            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ImportException("Each line must be a JSON object.", lineNumber);
            }

            if (!json.RootElement.TryGetProperty("recordType", out JsonElement element) ||
                element.ValueKind != JsonValueKind.String)
            {
                throw new ImportException("Each record needs a string 'recordType'.", lineNumber);
            }

            string recordType = element.GetString()
                ?? throw new ImportException("Each record needs a string 'recordType'.", lineNumber);

            if (!JsonLinesFormat.RequiredMembers.TryGetValue(recordType, out string[]? requiredMembers))
            {
                throw new ImportException("Unknown record type.", lineNumber);
            }

            foreach (string member in requiredMembers)
            {
                if (!json.RootElement.TryGetProperty(member, out JsonElement value) ||
                    value.ValueKind == JsonValueKind.Null)
                {
                    throw new ImportException(
                        $"The {recordType} record is missing required member '{member}'.",
                        lineNumber);
                }
            }

            // Chunk payloads are bounded by the attachment budget, not the text
            // budget: counting them twice would reject a legal import. Version 3
            // files use the legacy containerAttachmentChunk name, so both chunk
            // record types are excluded.
            if (recordType is not (JsonRecordTypes.ItemAttachmentChunk or
                JsonRecordTypes.ContainerAttachmentChunk))
            {
                budget.CountJsonText(json.RootElement, lineNumber);
            }

            return recordType;
        }
        catch (JsonException)
        {
            throw new ImportException("The line is not valid JSON.", lineNumber);
        }
    }

    private static T Deserialize<T>(string line, int lineNumber)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(line, JsonLinesFormat.SerializerOptions)
                ?? throw new ImportException("The record is empty.", lineNumber);
        }
        catch (JsonException)
        {
            throw new ImportException("The record does not match the import format.", lineNumber);
        }
    }

    /// <summary>
    /// Reads lines without letting a hostile file allocate unbounded memory.
    /// The unread tail of a chunk is kept so a chunk containing several lines is
    /// not lost, and the accumulator is checked against the limit on every chunk.
    /// </summary>
    private sealed class BoundedLineReader
    {
        private readonly StreamReader _reader;
        private readonly char[] _buffer = new char[8192];
        private int _bufferLength;
        private int _bufferOffset;

        public BoundedLineReader(StreamReader reader)
        {
            _reader = reader;
        }

        public async Task<string?> ReadLineAsync(int lineNumber, CancellationToken cancellationToken)
        {
            StringBuilder line = new();

            while (true)
            {
                if (_bufferOffset >= _bufferLength)
                {
                    _bufferLength = await _reader.ReadAsync(_buffer.AsMemory(), cancellationToken);
                    _bufferOffset = 0;

                    if (_bufferLength == 0)
                    {
                        return line.Length == 0 ? null : FinishLine(line);
                    }
                }

                int newlineIndex = Array.IndexOf(_buffer, '\n', _bufferOffset, _bufferLength - _bufferOffset);

                if (newlineIndex >= 0)
                {
                    line.Append(_buffer, _bufferOffset, newlineIndex - _bufferOffset);
                    _bufferOffset = newlineIndex + 1;
                    EnsureWithinLimit(line.Length, lineNumber);
                    return FinishLine(line);
                }

                line.Append(_buffer, _bufferOffset, _bufferLength - _bufferOffset);
                _bufferOffset = _bufferLength;
                EnsureWithinLimit(line.Length, lineNumber);
            }
        }

        private static void EnsureWithinLimit(int length, int lineNumber)
        {
            if (length > JsonLinesFormat.MaxLineLength)
            {
                throw new ImportException(
                    $"The line exceeds {JsonLinesFormat.MaxLineLength} characters.",
                    lineNumber);
            }
        }

        private static string FinishLine(StringBuilder line)
        {
            if (line.Length > 0 && line[^1] == '\r')
            {
                line.Length--;
            }

            return line.ToString();
        }
    }
}
