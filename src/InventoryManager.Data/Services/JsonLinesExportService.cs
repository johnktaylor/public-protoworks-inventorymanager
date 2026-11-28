using System.Text;
using System.Text.Json;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Transfer;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Writes the active database as a JSON Lines snapshot. Export is read-only:
/// it never touches the inventory database and only moves a completed temporary
/// file into place.
/// </summary>
public sealed class JsonLinesExportService : IInventoryExportService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly InventoryDatabaseLocator _locator;
    private readonly TimeProvider _timeProvider;
    private readonly ImportExportOptions _options;

    public JsonLinesExportService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        InventoryDatabaseLocator locator,
        TimeProvider timeProvider,
        ImportExportOptions options)
    {
        _contextFactory = contextFactory;
        _locator = locator;
        _timeProvider = timeProvider;
        _options = options;
    }

    public async Task<ExportResult> ExportJsonLinesAsync(
        string destinationPath,
        IReadOnlyList<string>? knownDatabasePaths = null,
        bool includeAttachments = false,
        bool overwrite = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string activeDatabasePath = _locator.DatabasePath
            ?? throw new InvalidOperationException("No inventory database is open.");

        string fullPath = Path.GetFullPath(destinationPath);

        TransferDestinationGuard.EnsureSafeExportDestination(
            fullPath,
            activeDatabasePath,
            knownDatabasePaths);

        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        Snapshot snapshot = await LoadSnapshotAsync(cancellationToken);

        // An Attachment item is only valid with its content, so leaving the
        // content out means leaving the item out too. The resulting file is
        // still a complete, importable snapshot of everything else.
        HashSet<Guid> attachmentItemIds = includeAttachments
            ? []
            : GetAttachmentItemIds(snapshot);
        string temporaryPath = $"{fullPath}.tmp-{Guid.NewGuid():N}";

        try
        {
            JsonLineWriter writer;

            FileStreamOptions streamOptions = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                BufferSize = 64 * 1024,
                Options = FileOptions.Asynchronous,
            };

            if (!OperatingSystem.IsWindows())
            {
                // Create the file with its final mode atomically instead of widening
                // then narrowing the permissions after creation.
                streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (FileStream stream = new(temporaryPath, streamOptions))
            await using (StreamWriter textWriter = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                NewLine = "\n",
            })
            {
                writer = new JsonLineWriter(textWriter);

                await writer.WriteAsync(
                    new ManifestRecord(
                        JsonRecordTypes.Manifest,
                        JsonLinesFormat.FormatVersion,
                        _timeProvider.GetUtcNow(),
                        _options.AppVersion),
                    cancellationToken);

                foreach (ContainerType type in snapshot.ContainerTypes)
                {
                    await writer.WriteAsync(
                        new ContainerTypeRecord(
                            JsonRecordTypes.ContainerType,
                            type.Id,
                            type.Name,
                            type.IsBuiltIn,
                            type.IsSystem,
                            type.DisplayOrder,
                            type.IconKey),
                        cancellationToken);
                }

                foreach (ItemType type in snapshot.ItemTypes)
                {
                    await writer.WriteAsync(
                        new ItemTypeRecord(
                            JsonRecordTypes.ItemType,
                            type.Id,
                            type.Name,
                            type.Kind,
                            type.IsBuiltIn,
                            type.DisplayOrder,
                            type.IconKey),
                        cancellationToken);
                }

                foreach (ContainerFieldDefinition definition in snapshot.ContainerFieldDefinitions)
                {
                    await writer.WriteAsync(
                        new ContainerFieldDefinitionRecord(
                            JsonRecordTypes.ContainerFieldDefinition,
                            definition.Id,
                            definition.ContainerTypeId,
                            definition.Name,
                            definition.FieldType,
                            definition.IsRequired,
                            definition.DisplayOrder,
                            definition.HelpText),
                        cancellationToken);
                }

                foreach (ItemFieldDefinition definition in snapshot.ItemFieldDefinitions)
                {
                    await writer.WriteAsync(
                        new ItemFieldDefinitionRecord(
                            JsonRecordTypes.ItemFieldDefinition,
                            definition.Id,
                            definition.ItemTypeId,
                            definition.Name,
                            definition.FieldType,
                            definition.IsRequired,
                            definition.DisplayOrder,
                            definition.HelpText),
                        cancellationToken);
                }

                foreach (Container container in OrderContainers(snapshot.Containers))
                {
                    await writer.WriteAsync(
                        new ContainerRecord(
                            JsonRecordTypes.Container,
                            container.Id,
                            container.Name,
                            container.ContainerTypeId,
                            container.ParentContainerId,
                            container.CreatedAt,
                            container.UpdatedAt),
                        cancellationToken);
                }

                foreach (Item item in snapshot.Items)
                {
                    if (!attachmentItemIds.Contains(item.Id))
                    {
                        await writer.WriteAsync(
                            new ItemRecord(
                                JsonRecordTypes.Item,
                                item.Id,
                                item.Name,
                                item.ItemTypeId,
                                item.ContainerId,
                                item.Quantity,
                                item.ExpiryDate,
                                item.MaintenanceDate,
                                item.CreatedAt,
                                item.UpdatedAt,
                                item.MinimumQuantity),
                            cancellationToken);
                    }
                }

                foreach (ItemListEntry item in snapshot.ItemListEntries)
                {
                    if (!attachmentItemIds.Contains(item.ItemId))
                    {
                        await writer.WriteAsync(
                            new ItemListEntryRecord(
                                JsonRecordTypes.ItemListEntry,
                                item.Id,
                                item.ItemId,
                                item.Text,
                                item.IsChecked,
                                item.DisplayOrder),
                            cancellationToken);
                    }
                }

                foreach (ItemNote note in snapshot.ItemNotes)
                {
                    if (!attachmentItemIds.Contains(note.ItemId))
                    {
                        await writer.WriteAsync(
                            new ItemNoteRecord(
                                JsonRecordTypes.ItemNote,
                                note.ItemId,
                                note.Text),
                            cancellationToken);
                    }
                }

                foreach (ContainerFieldValue value in snapshot.ContainerFieldValues)
                {
                    await writer.WriteAsync(
                        new ContainerFieldValueRecord(
                            JsonRecordTypes.ContainerFieldValue,
                            value.Id,
                            value.ContainerId,
                            value.FieldDefinitionId,
                            value.NumberValue,
                            value.TextValue),
                        cancellationToken);
                }

                foreach (ItemFieldValue value in snapshot.ItemFieldValues)
                {
                    if (!attachmentItemIds.Contains(value.ItemId))
                    {
                        await writer.WriteAsync(
                            new ItemFieldValueRecord(
                                JsonRecordTypes.ItemFieldValue,
                                value.Id,
                                value.ItemId,
                                value.FieldDefinitionId,
                                value.NumberValue,
                                value.TextValue),
                            cancellationToken);
                    }
                }

                foreach (ExportAttachment attachment in snapshot.Attachments)
                {
                    if (!attachmentItemIds.Contains(attachment.ItemId))
                    {
                        await writer.WriteAsync(
                            new ItemAttachmentRecord(
                                JsonRecordTypes.ItemAttachment,
                                attachment.ItemId,
                                ItemContentRules.NormalizeAttachmentFileName(attachment.FileName),
                                attachment.ContentType,
                                attachment.Length,
                                attachment.Sha256),
                            cancellationToken);
                    }
                }

                await WriteAttachmentChunksAsync(
                    writer,
                    snapshot.Attachments.Where(
                        attachment => !attachmentItemIds.Contains(attachment.ItemId)),
                    cancellationToken);
            }

            // Re-check right before the move: a protected file could have
            // appeared at the destination while the snapshot was written.
            TransferDestinationGuard.EnsureSafeExportDestination(
                fullPath,
                activeDatabasePath,
                knownDatabasePaths);

            // A caller that asked not to overwrite must not replace a file that
            // appeared after its own check either. The move enforces that
            // atomically instead of trusting a second File.Exists test.
            File.Move(temporaryPath, fullPath, overwrite);
            return new ExportResult(writer.Count);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private async Task<Snapshot> LoadSnapshotAsync(CancellationToken cancellationToken)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // One read transaction gives the whole export a consistent snapshot even
        // if another connection writes while the file is being written.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        List<ContainerType> containerTypes = await context.ContainerTypes
            .AsNoTracking()
            .OrderBy(type => type.DisplayOrder)
            .ThenBy(type => type.Name)
            .ThenBy(type => type.Id)
            .ToListAsync(cancellationToken);

        List<ItemType> itemTypes = await context.ItemTypes
            .AsNoTracking()
            .OrderBy(type => type.DisplayOrder)
            .ThenBy(type => type.Name)
            .ThenBy(type => type.Id)
            .ToListAsync(cancellationToken);

        List<ContainerFieldDefinition> containerDefinitions = await context.ContainerFieldDefinitions
            .AsNoTracking()
            .OrderBy(definition => definition.ContainerTypeId)
            .ThenBy(definition => definition.DisplayOrder)
            .ThenBy(definition => definition.Name)
            .ThenBy(definition => definition.Id)
            .ToListAsync(cancellationToken);

        List<ItemFieldDefinition> itemDefinitions = await context.ItemFieldDefinitions
            .AsNoTracking()
            .OrderBy(definition => definition.ItemTypeId)
            .ThenBy(definition => definition.DisplayOrder)
            .ThenBy(definition => definition.Name)
            .ThenBy(definition => definition.Id)
            .ToListAsync(cancellationToken);

        // SQLite cannot ORDER BY a DateTimeOffset column, so the timestamp part
        // of the deterministic sibling order is applied in memory.
        List<Container> containers = (await context.Containers
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .OrderBy(container => container.ParentContainerId)
            .ThenBy(container => container.CreatedAt)
            .ThenBy(container => container.Name, StringComparer.Ordinal)
            .ThenBy(container => container.Id)
            .ToList();

        List<Item> items = (await context.Items
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .OrderBy(item => item.ContainerId)
            .ThenBy(item => item.CreatedAt)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Id)
            .ToList();

        List<ContainerFieldValue> containerValues = await context.ContainerFieldValues
            .AsNoTracking()
            .OrderBy(value => value.ContainerId)
            .ThenBy(value => value.FieldDefinitionId)
            .ThenBy(value => value.Id)
            .ToListAsync(cancellationToken);

        List<ItemFieldValue> itemValues = await context.ItemFieldValues
            .AsNoTracking()
            .OrderBy(value => value.ItemId)
            .ThenBy(value => value.FieldDefinitionId)
            .ThenBy(value => value.Id)
            .ToListAsync(cancellationToken);

        List<ItemNote> itemNotes = await context.ItemNotes
            .AsNoTracking()
            .OrderBy(note => note.ItemId)
            .ToListAsync(cancellationToken);

        List<ItemListEntry> listItems = await context.ItemListEntries
            .AsNoTracking()
            .OrderBy(item => item.ItemId)
            .ThenBy(item => item.DisplayOrder)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        // Metadata only. The bytes are streamed one attachment at a time while
        // the file is written, so an export never holds every attachment.
        List<ExportAttachment> attachments = await context.ItemAttachments
            .AsNoTracking()
            .OrderBy(attachment => attachment.ItemId)
            .Select(attachment => new ExportAttachment(
                attachment.ItemId,
                attachment.FileName,
                attachment.ContentType,
                attachment.Length,
                attachment.Sha256))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new Snapshot(
            containerTypes,
            itemTypes,
            containerDefinitions,
            itemDefinitions,
            containers,
            itemNotes,
            listItems,
            items,
            containerValues,
            itemValues,
            attachments);
    }

    /// <summary>
    /// Ids of every item whose content must be left out when attachments are
    /// excluded. Content is keyed by item id, and an Attachment item is invalid
    /// without its bytes, so leaving the content out also leaves these items out
    /// of the snapshot. A malformed row whose item type is not the Attachment
    /// kind is excluded too: exporting its payload would produce a file the
    /// importer rejects.
    /// </summary>
    private static HashSet<Guid> GetAttachmentItemIds(Snapshot snapshot)
    {
        HashSet<Guid> attachmentTypeIds = snapshot.ItemTypes
            .Where(type => type.Kind == ItemKind.Attachment)
            .Select(type => type.Id)
            .ToHashSet();

        HashSet<Guid> ids = snapshot.Items
            .Where(item => attachmentTypeIds.Contains(item.ItemTypeId))
            .Select(item => item.Id)
            .ToHashSet();

        foreach (ExportAttachment attachment in snapshot.Attachments)
        {
            ids.Add(attachment.ItemId);
        }

        return ids;
    }

    /// <summary>
    /// Writes one attachment's content as base64 chunks of 96 KiB. That keeps a
    /// line around 128 KiB, comfortably under <see cref="JsonLinesFormat.MaxLineLength"/>,
    /// and loads one attachment at a time.
    /// </summary>
    private async Task WriteAttachmentChunksAsync(
        JsonLineWriter writer,
        IEnumerable<ExportAttachment> attachments,
        CancellationToken cancellationToken)
    {
        const int ChunkSize = 96 * 1024;

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        foreach (ExportAttachment attachment in attachments)
        {
            byte[] content = await context.ItemAttachments
                .AsNoTracking()
                .Where(row => row.ItemId == attachment.ItemId)
                .Select(row => row.Content)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InventoryRuleException(
                    "An attachment changed while the export was running. Try again.");

            // The snapshot was taken in an earlier transaction. If another writer
            // replaced the bytes between then and now, the metadata and the file
            // would disagree; fail instead of writing a corrupt export.
            if (content.LongLength != attachment.Length ||
                !string.Equals(
                    ItemContentRules.ComputeSha256(content),
                    attachment.Sha256,
                    StringComparison.Ordinal))
            {
                throw new InventoryRuleException(
                    "An attachment changed while the export was running. Try again.");
            }

            int sequence = 0;

            for (int offset = 0; offset < content.Length; offset += ChunkSize)
            {
                int count = Math.Min(ChunkSize, content.Length - offset);

                await writer.WriteAsync(
                    new ItemAttachmentChunkRecord(
                        JsonRecordTypes.ItemAttachmentChunk,
                        attachment.ItemId,
                        sequence++,
                        Convert.ToBase64String(content, offset, count)),
                    cancellationToken);
            }
        }
    }

    private static List<Container> OrderContainers(List<Container> containers)
    {
        ILookup<Guid?, Container> childrenByParent = containers.ToLookup(container => container.ParentContainerId);

        List<Container> ordered = [];
        HashSet<Guid> orderedIds = [];
        Queue<Container> pending = new();

        foreach (Container root in containers.Where(container => container.ParentContainerId is null))
        {
            pending.Enqueue(root);
        }

        while (pending.Count > 0)
        {
            Container current = pending.Dequeue();

            if (!orderedIds.Add(current.Id))
            {
                continue;
            }

            ordered.Add(current);

            foreach (Container child in childrenByParent[current.Id])
            {
                pending.Enqueue(child);
            }
        }

        // Unreachable rows should not exist; include them in a stable order so a
        // snapshot is complete and the import validator can report the problem.
        foreach (Container leftover in containers
                     .Where(container => !orderedIds.Contains(container.Id))
                     .OrderBy(container => container.CreatedAt)
                     .ThenBy(container => container.Name)
                     .ThenBy(container => container.Id))
        {
            ordered.Add(leftover);
        }

        return ordered;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // The export failure is the useful error; a leftover temp file can
            // be cleaned up later.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: do not mask the original failure.
        }
    }

    private sealed record Snapshot(
        List<ContainerType> ContainerTypes,
        List<ItemType> ItemTypes,
        List<ContainerFieldDefinition> ContainerFieldDefinitions,
        List<ItemFieldDefinition> ItemFieldDefinitions,
        List<Container> Containers,
        List<ItemNote> ItemNotes,
        List<ItemListEntry> ItemListEntries,
        List<Item> Items,
        List<ContainerFieldValue> ContainerFieldValues,
        List<ItemFieldValue> ItemFieldValues,
        List<ExportAttachment> Attachments);

    private sealed record ExportAttachment(
        Guid ItemId,
        string FileName,
        string? ContentType,
        long Length,
        string Sha256);

    private sealed class JsonLineWriter
    {
        private readonly StreamWriter _writer;

        public JsonLineWriter(StreamWriter writer)
        {
            _writer = writer;
        }

        public int Count { get; private set; }

        public async Task WriteAsync<T>(T record, CancellationToken cancellationToken)
        {
            string line = JsonSerializer.Serialize(record, JsonLinesFormat.SerializerOptions);
            await _writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            Count++;
        }
    }
}
