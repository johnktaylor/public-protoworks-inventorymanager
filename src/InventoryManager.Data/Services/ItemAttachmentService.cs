using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Core.Validation;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Stores attachments inside the inventory database. An attachment is an ordinary
/// Attachment item in the tree; its bytes and metadata live in the matching
/// <see cref="ItemAttachment"/> row keyed by the item's id. Every call opens its
/// own context and every write runs in one transaction so the budget checks and
/// the inserted rows cannot drift apart. The whole file is validated against the
/// size limit while it is copied; only one attachment's bytes are held at a time.
/// </summary>
public sealed class ItemAttachmentService : IItemAttachmentService
{
    private const int CopyBufferSize = 81920;

    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public ItemAttachmentService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<ItemAttachmentView>> ListAsync(
        Guid containerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        bool exists = await context.Containers
            .AsNoTracking()
            .AnyAsync(container => container.Id == containerId, cancellationToken);

        if (!exists)
        {
            throw new InventoryRuleException("The container was not found.");
        }

        List<ItemAttachmentView> attachments = await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            join type in context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
            where item.ContainerId == containerId && type.Kind == ItemKind.Attachment
            select new ItemAttachmentView(
                attachment.ItemId,
                item.ContainerId,
                attachment.FileName,
                attachment.ContentType,
                attachment.Length,
                attachment.Sha256,
                attachment.CreatedAt))
            .ToListAsync(cancellationToken);

        // SQLite cannot order by a DateTimeOffset column, so the stable order is
        // applied in memory after the projection.
        return attachments
            .OrderBy(attachment => attachment.CreatedAt)
            .ThenBy(attachment => attachment.Id)
            .ToList();
    }

    public async Task<ItemAttachmentView> AddAsync(
        Guid containerId,
        string fileName,
        string? contentType,
        Stream content,
        string? itemName = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        string normalizedFileName = ItemContentRules.NormalizeAttachmentFileName(fileName);
        string? normalizedContentType =
            ItemContentRules.NormalizeContentType(contentType) ??
            ItemContentRules.DetectContentType(normalizedFileName);

        // Check the container and its budgets before touching the upload stream,
        // so a large or hostile stream is not read when the write can never
        // succeed. The checks are repeated after reading, because another writer
        // can consume the remaining headroom in the meantime.
        await EnsureHeadroomForAnotherAttachmentAsync(containerId, cancellationToken);

        byte[] bytes = await ReadAttachmentBytesAsync(content, cancellationToken);
        ItemContentRules.ValidateAttachmentLength(bytes.Length);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Container container = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        if (container.Id == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold attachments.");
        }

        AttachmentHeadroom headroom = await ReadHeadroomAsync(context, containerId, cancellationToken);

        if (headroom.Count >= ItemContentRules.MaxAttachmentsPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most {ItemContentRules.MaxAttachmentsPerContainer} attachments.");
        }

        if (headroom.ContainerBytes + bytes.Length > ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }

        if (headroom.DatabaseBytes + bytes.Length > ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new InventoryRuleException(
                $"The database can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "of attachments.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid itemId = Guid.NewGuid();

        string nodeName = string.IsNullOrWhiteSpace(itemName)
            ? NameRules.TruncateNodeName(normalizedFileName).TrimEnd()
            : NameRules.NormalizeNodeName(itemName);

        context.Items.Add(new Item
        {
            Id = itemId,
            Name = nodeName,
            ItemTypeId = BuiltInTypes.AttachmentItemTypeId,
            ContainerId = containerId,
            Quantity = 1,
            CreatedAt = now,
            UpdatedAt = now,
        });

        ItemAttachment attachment = new()
        {
            ItemId = itemId,
            FileName = normalizedFileName,
            ContentType = normalizedContentType,
            Length = bytes.Length,
            Sha256 = ItemContentRules.ComputeSha256(bytes),
            Content = bytes,
            CreatedAt = now,
        };

        context.ItemAttachments.Add(attachment);

        IReadOnlyList<FieldValueInput> normalizedValues =
            await NormalizeFieldValuesAsync(
                context,
                BuiltInTypes.AttachmentItemTypeId,
                fieldValues,
                cancellationToken);
        AddFieldValues(context, itemId, normalizedValues);

        // The container changed, so the watcher and optimistic concurrency see it.
        container.UpdatedAt = now;

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToView(attachment, containerId);
    }

    public async Task<ItemAttachmentView> ReplaceAsync(
        Guid itemId,
        string itemName,
        string fileName,
        string? contentType,
        Stream content,
        DateTimeOffset? expectedUpdatedAt = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        Guid? newContainerId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        string normalizedName = NameRules.NormalizeNodeName(itemName);
        string normalizedFileName = ItemContentRules.NormalizeAttachmentFileName(fileName);
        string? normalizedContentType =
            ItemContentRules.NormalizeContentType(contentType) ??
            ItemContentRules.DetectContentType(normalizedFileName);

        // Preliminary headroom check before the upload stream is read. A full
        // target must reject the replacement without buffering the whole file,
        // matching AddAsync. The authoritative check is repeated inside the
        // transaction, because another writer can consume headroom in between.
        Guid preCurrentContainerId;
        long preCurrentAttachmentLength;
        await using (InventoryDbContext preContext = await _contextFactory.CreateDbContextAsync(cancellationToken))
        {
            var info = await (
                from row in preContext.Items.AsNoTracking()
                join type in preContext.ItemTypes.AsNoTracking() on row.ItemTypeId equals type.Id
                join attachmentRow in preContext.ItemAttachments.AsNoTracking() on row.Id equals attachmentRow.ItemId into attachmentRows
                from attachmentRow in attachmentRows.DefaultIfEmpty()
                where row.Id == itemId
                select new
                {
                    row.ContainerId,
                    type.Kind,
                    AttachmentItemId = (Guid?)attachmentRow.ItemId,
                    Length = attachmentRow == null ? 0 : attachmentRow.Length,
                })
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InventoryRuleException("The attachment was not found.");

            if (info.Kind != ItemKind.Attachment)
            {
                throw new InventoryRuleException("The item is not an attachment.");
            }

            // A malformed database can keep the Attachment-kind item without its
            // payload row. Reject it before the upload stream is read instead of
            // treating a missing row as a zero-length replacement and failing
            // later inside the transaction.
            if (info.AttachmentItemId is null)
            {
                throw new InventoryRuleException("The attachment was not found.");
            }

            preCurrentContainerId = info.ContainerId;
            preCurrentAttachmentLength = info.Length;
        }

        Guid preTargetContainerId = newContainerId ?? preCurrentContainerId;
        bool preMoving = preTargetContainerId != preCurrentContainerId;

        await EnsureHeadroomForReplacementAsync(
            preTargetContainerId,
            preCurrentAttachmentLength,
            preMoving,
            cancellationToken);

        byte[] bytes = await ReadAttachmentBytesAsync(content, cancellationToken);
        ItemContentRules.ValidateAttachmentLength(bytes.Length);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Item item = await context.Items
            .FirstOrDefaultAsync(row => row.Id == itemId, cancellationToken)
            ?? throw new InventoryRuleException("The attachment was not found.");

        EnsureNotStale(item.UpdatedAt, expectedUpdatedAt);

        ItemKind kind = await context.ItemTypes
            .AsNoTracking()
            .Where(type => type.Id == item.ItemTypeId)
            .Select(type => type.Kind)
            .FirstAsync(cancellationToken);

        if (kind != ItemKind.Attachment)
        {
            throw new InventoryRuleException("The item is not an attachment.");
        }

        Guid currentContainerId = item.ContainerId;
        Guid targetContainerId = newContainerId ?? currentContainerId;
        bool moving = targetContainerId != currentContainerId;

        Container container = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == currentContainerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        Container target = container;

        if (moving)
        {
            if (targetContainerId == ReservedContainers.RootId)
            {
                throw new InventoryRuleException(
                    "Only the main container and Unallocated may sit under Root.");
            }

            target = await context.Containers
                .FirstOrDefaultAsync(row => row.Id == targetContainerId, cancellationToken)
                ?? throw new InventoryRuleException("The container was not found.");
        }

        ItemAttachment attachment = await context.ItemAttachments
            .FirstOrDefaultAsync(row => row.ItemId == itemId, cancellationToken)
            ?? throw new InventoryRuleException("The attachment was not found.");

        // A replacement keeps the item count unchanged. Its own current bytes
        // must not count against the budgets, or replacing a file with one of
        // the same size could fail when the container is otherwise full. When
        // the item moves, its bytes stay in the database but leave the old
        // container, so only the target's per-container budget excludes them.
        AttachmentHeadroom headroom = await ReadHeadroomAsync(context, target.Id, cancellationToken);
        long ownContainerBytes = moving ? 0 : attachment.Length;

        // Moving an attachment into a different container adds one to that
        // container's count, so enforce the same cap as AddAsync. A replacement
        // within the same container leaves the count unchanged and is exempt.
        if (moving && headroom.Count >= ItemContentRules.MaxAttachmentsPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most {ItemContentRules.MaxAttachmentsPerContainer} attachments.");
        }

        if (headroom.ContainerBytes - ownContainerBytes + bytes.Length >
            ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }

        if (headroom.DatabaseBytes - attachment.Length + bytes.Length >
            ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new InventoryRuleException(
                $"The database can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "of attachments.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        item.Name = normalizedName;
        item.UpdatedAt = now;
        item.ContainerId = target.Id;

        attachment.FileName = normalizedFileName;
        attachment.ContentType = normalizedContentType;
        attachment.Length = bytes.Length;
        attachment.Sha256 = ItemContentRules.ComputeSha256(bytes);
        attachment.Content = bytes;

        if (fieldValues is not null)
        {
            IReadOnlyList<FieldValueInput> normalizedValues =
                await NormalizeFieldValuesAsync(context, item.ItemTypeId, fieldValues, cancellationToken);
            await ReplaceFieldValuesAsync(context, item.Id, normalizedValues, cancellationToken);
        }

        // The container changed, so the watcher and optimistic concurrency see it.
        container.UpdatedAt = now;

        if (moving)
        {
            target.UpdatedAt = now;

            // Replacing the bytes also carries the item's parent, so a move in the
            // same save is logged like any other move. The writer stores the names
            // display-safe and hashes what it stores.
            PendingMovement movement = new(
                item.Id,
                NodeKind.Item,
                normalizedName,
                currentContainerId,
                container.Name,
                target.Id,
                target.Name);

            await MovementLogWriter.AppendAsync(context, [movement], now, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToView(attachment, target.Id);
    }

    public async Task<ItemAttachmentView?> GetAsync(
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            join type in context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
            where attachment.ItemId == attachmentId && type.Kind == ItemKind.Attachment
            select new ItemAttachmentView(
                attachment.ItemId,
                item.ContainerId,
                attachment.FileName,
                attachment.ContentType,
                attachment.Length,
                attachment.Sha256,
                attachment.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<ItemAttachmentContent> OpenReadAsync(
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var row = await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            join type in context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
            where attachment.ItemId == attachmentId && type.Kind == ItemKind.Attachment
            select new
            {
                attachment.ItemId,
                item.ContainerId,
                attachment.FileName,
                attachment.ContentType,
                attachment.Length,
                attachment.Sha256,
                attachment.CreatedAt,
                attachment.Content,
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InventoryRuleException("The attachment was not found.");

        ItemAttachmentView view = new(
            row.ItemId,
            row.ContainerId,
            row.FileName,
            row.ContentType,
            row.Length,
            row.Sha256,
            row.CreatedAt);

        // The context and its connection are disposed when this method returns,
        // so the caller gets a memory stream over the loaded copy.
        return new ItemAttachmentContent(view, new MemoryStream(row.Content, writable: false));
    }

    public async Task DeleteAsync(
        Guid attachmentId,
        DateTimeOffset? expectedUpdatedAt = null,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var attachment = await (
            from row in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on row.ItemId equals item.Id
            where row.ItemId == attachmentId
            select new { row.ItemId, item.ContainerId, item.UpdatedAt })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InventoryRuleException("The attachment was not found.");

        EnsureNotStale(attachment.UpdatedAt, expectedUpdatedAt);

        // Field values restrict deletion, so remove them before the item; the
        // attachment content row cascades with the item.
        await context.ItemFieldValues
            .Where(value => value.ItemId == attachment.ItemId)
            .ExecuteDeleteAsync(cancellationToken);

        await context.Items
            .Where(item => item.Id == attachment.ItemId)
            .ExecuteDeleteAsync(cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await context.Containers
            .Where(container => container.Id == attachment.ContainerId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(container => container.UpdatedAt, now),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Rejects a write that cannot fit before the upload is read. A stream is
    /// read only after the container exists and is not Root, and after the count
    /// and byte budgets show at least some headroom.
    /// </summary>
    private async Task EnsureHeadroomForAnotherAttachmentAsync(
        Guid containerId,
        CancellationToken cancellationToken)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        Container container = await context.Containers
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        if (container.Id == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold attachments.");
        }

        AttachmentHeadroom headroom = await ReadHeadroomAsync(context, containerId, cancellationToken);

        if (headroom.Count >= ItemContentRules.MaxAttachmentsPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most {ItemContentRules.MaxAttachmentsPerContainer} attachments.");
        }

        if (headroom.ContainerBytes >= ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }

        if (headroom.DatabaseBytes >= ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new InventoryRuleException(
                $"The database can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "of attachments.");
        }
    }

    /// <summary>
    /// Rejects a replacement that cannot fit before the upload is read. A stream
    /// is read only after the target container exists and is not Root, and after
    /// the count and byte budgets show at least some headroom. A replacement
    /// within the same container leaves the count unchanged and is exempt from
    /// the count cap; only a move adds one to the target's count. When the
    /// replacement stays in its current container, its own bytes leave that
    /// container's budget; when it moves, they stay in the database, so the
    /// database budget always excludes them.
    /// </summary>
    private async Task EnsureHeadroomForReplacementAsync(
        Guid containerId,
        long attachmentLength,
        bool moving,
        CancellationToken cancellationToken)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        Container container = await context.Containers
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        if (container.Id == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold attachments.");
        }

        AttachmentHeadroom headroom = await ReadHeadroomAsync(context, containerId, cancellationToken);

        if (moving && headroom.Count >= ItemContentRules.MaxAttachmentsPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most {ItemContentRules.MaxAttachmentsPerContainer} attachments.");
        }

        long containerBytesToFree = moving ? 0 : attachmentLength;

        if (headroom.ContainerBytes - containerBytesToFree >= ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                $"A container can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }

        if (headroom.DatabaseBytes - attachmentLength >= ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new InventoryRuleException(
                $"The database can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "of attachments.");
        }
    }

    private static async Task<AttachmentHeadroom> ReadHeadroomAsync(
        InventoryDbContext context,
        Guid containerId,
        CancellationToken cancellationToken)
    {
        var attachments = from attachment in context.ItemAttachments.AsNoTracking()
                          join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
                          join type in context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
                          where item.ContainerId == containerId && type.Kind == ItemKind.Attachment
                          select attachment;

        int count = await attachments.CountAsync(cancellationToken);

        long containerBytes = await attachments
            .SumAsync(attachment => (long?)attachment.Length, cancellationToken) ?? 0;

        long databaseBytes = await context.ItemAttachments
            .SumAsync(attachment => (long?)attachment.Length, cancellationToken) ?? 0;

        return new AttachmentHeadroom(count, containerBytes, databaseBytes);
    }

    /// <summary>
    /// Copies the stream with a hard stop at the per-file limit. <see cref="Stream.Length"/>
    /// is never trusted: a stream may not support it, and it may lie.
    /// </summary>
    private static async Task<byte[]> ReadAttachmentBytesAsync(
        Stream content,
        CancellationToken cancellationToken)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[CopyBufferSize];

        while (true)
        {
            int read = await content.ReadAsync(chunk.AsMemory(), cancellationToken);

            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > ItemContentRules.MaxAttachmentBytes)
            {
                throw new InventoryRuleException(
                    $"An attachment must be " +
                    $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytes)} or smaller.");
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return buffer.ToArray();
    }

    private static async Task<IReadOnlyList<FieldValueInput>> NormalizeFieldValuesAsync(
        InventoryDbContext context,
        Guid itemTypeId,
        IReadOnlyList<FieldValueInput>? fieldValues,
        CancellationToken cancellationToken)
    {
        List<FieldValueValidator.FieldDefinitionSpec> definitions = await context.ItemFieldDefinitions
            .AsNoTracking()
            .Where(definition => definition.ItemTypeId == itemTypeId)
            .Select(definition => new FieldValueValidator.FieldDefinitionSpec(
                definition.Id,
                definition.Name,
                definition.FieldType,
                definition.IsRequired))
            .ToListAsync(cancellationToken);

        return FieldValueValidator.Normalize(fieldValues, definitions);
    }

    private static void AddFieldValues(
        InventoryDbContext context,
        Guid itemId,
        IReadOnlyList<FieldValueInput> values)
    {
        foreach (FieldValueInput value in values)
        {
            context.ItemFieldValues.Add(new ItemFieldValue
            {
                Id = Guid.NewGuid(),
                ItemId = itemId,
                FieldDefinitionId = value.FieldDefinitionId,
                NumberValue = value.NumberValue,
                TextValue = value.TextValue,
            });
        }
    }

    private static async Task ReplaceFieldValuesAsync(
        InventoryDbContext context,
        Guid itemId,
        IReadOnlyList<FieldValueInput> values,
        CancellationToken cancellationToken)
    {
        await context.ItemFieldValues
            .Where(value => value.ItemId == itemId)
            .ExecuteDeleteAsync(cancellationToken);

        AddFieldValues(context, itemId, values);
    }

    private static void EnsureNotStale(
        DateTimeOffset storedUpdatedAt,
        DateTimeOffset? expectedUpdatedAt)
    {
        if (expectedUpdatedAt is DateTimeOffset expected && expected != storedUpdatedAt)
        {
            throw new InventoryRuleException("The node changed since it was read. Reload and try again.")
            {
                IsConflict = true,
            };
        }
    }

    private static ItemAttachmentView ToView(ItemAttachment attachment, Guid containerId) =>
        new(
            attachment.ItemId,
            containerId,
            attachment.FileName,
            attachment.ContentType,
            attachment.Length,
            attachment.Sha256,
            attachment.CreatedAt);

    private readonly record struct AttachmentHeadroom(int Count, long ContainerBytes, long DatabaseBytes);
}
