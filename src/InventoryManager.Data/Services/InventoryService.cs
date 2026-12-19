using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Core.Validation;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// All inventory writes. Each operation validates the tree invariants and runs
/// in one transaction, so a rejected move or a failed duplicate leaves the
/// database unchanged.
/// </summary>
public sealed class InventoryService : IInventoryService
{
    /// <summary>
    /// How close to zero a remainder must be before consuming the last of an item.
    /// Quantities are <see cref="double"/>, so subtracting a fractional amount can
    /// leave a remainder such as 1e-17; treating that as zero removes the item
    /// instead of leaving an invisible crumb behind.
    /// </summary>
    private const double ConsumedQuantityEpsilon = 1e-9;

    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public InventoryService(IDbContextFactory<InventoryDbContext> contextFactory, TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
    }

    public async Task<Guid> CreateContainerAsync(
        CreateContainerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.VirtualGroupingMode))
        {
            throw new InventoryRuleException("The virtual grouping mode is invalid.");
        }

        if (!Enum.IsDefined(request.ItemSortField))
        {
            throw new InventoryRuleException("The container item sort field is invalid.");
        }

        if (!Enum.IsDefined(request.ItemSortDirection))
        {
            throw new InventoryRuleException("The container item sort direction is invalid.");
        }

        string name = NameRules.NormalizeNodeName(request.Name);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Guid parentId = await ResolveParentContainerAsync(context, request.ParentContainerId, cancellationToken);
        await EnsureSelectableContainerTypeAsync(context, request.ContainerTypeId, cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid containerId = Guid.NewGuid();
        context.Containers.Add(new Container
        {
            Id = containerId,
            Name = name,
            ContainerTypeId = request.ContainerTypeId,
            ParentContainerId = parentId,
            VirtualGroupingMode = request.VirtualGroupingMode,
            ItemSortField = request.ItemSortField,
            ItemSortDirection = request.ItemSortDirection,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await ReplaceContainerFieldValuesAsync(
            context,
            containerId,
            request.ContainerTypeId,
            request.FieldValues,
            confirmTypeChange: false,
            cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return containerId;
    }

    public async Task<Guid> CreateItemAsync(
        CreateItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string name = NameRules.NormalizeNodeName(request.Name);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Guid containerId = await ResolveParentContainerAsync(context, request.ContainerId, cancellationToken);
        ItemKind kind = await EnsureItemTypeAsync(context, request.ItemTypeId, cancellationToken);

        if (kind == ItemKind.Attachment)
        {
            throw new InventoryRuleException(
                "Attachment items are created through the attachment service so their bytes are written atomically.");
        }

        if (kind != ItemKind.Note && request.NoteText is not null)
        {
            throw new InventoryRuleException("Only a Note item can carry note text.");
        }

        if (kind != ItemKind.List && request.ListEntries is not null)
        {
            throw new InventoryRuleException("Only a List item can carry checklist entries.");
        }

        List<NormalizedListEntryInput>? listEntries = request.ListEntries is null
            ? null
            : NormalizeListEntryInputs(request.ListEntries);

        if (kind == ItemKind.Note)
        {
            await EnsureContentItemHeadroomAsync(context, containerId, ItemKind.Note, cancellationToken);
        }
        else if (kind == ItemKind.List)
        {
            await EnsureContentItemHeadroomAsync(context, containerId, ItemKind.List, cancellationToken);
        }

        ValidateQuantity(request.Quantity);
        ValidateMinimumQuantity(request.MinimumQuantity, kind);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid itemId = Guid.NewGuid();
        bool isContent = ItemKindRules.IsContent(kind);

        context.Items.Add(new Item
        {
            Id = itemId,
            Name = name,
            ItemTypeId = request.ItemTypeId,
            ContainerId = containerId,
            Quantity = isContent ? 1 : request.Quantity,
            MinimumQuantity = isContent ? 0 : request.MinimumQuantity,
            ExpiryDate = isContent ? null : request.ExpiryDate,
            MaintenanceDate = isContent ? null : request.MaintenanceDate,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await ReplaceItemFieldValuesAsync(
            context,
            itemId,
            request.ItemTypeId,
            request.FieldValues,
            confirmTypeChange: false,
            cancellationToken);

        if (kind == ItemKind.Note)
        {
            context.ItemNotes.Add(new ItemNote
            {
                ItemId = itemId,
                Text = ItemContentRules.NormalizeNotes(request.NoteText),
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        else if (kind == ItemKind.List && listEntries is not null)
        {
            AddListEntries(context, itemId, listEntries, now);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return itemId;
    }

    public async Task UpdateContainerAsync(
        UpdateContainerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.VirtualGroupingMode is VirtualGroupingMode requestedMode &&
            !Enum.IsDefined(requestedMode))
        {
            throw new InventoryRuleException("The virtual grouping mode is invalid.");
        }

        if (request.ItemSortField is ContainerItemSortField requestedSortField &&
            !Enum.IsDefined(requestedSortField))
        {
            throw new InventoryRuleException("The container item sort field is invalid.");
        }

        if (request.ItemSortDirection is ContainerSortDirection requestedSortDirection &&
            !Enum.IsDefined(requestedSortDirection))
        {
            throw new InventoryRuleException("The container item sort direction is invalid.");
        }

        string name = NameRules.NormalizeNodeName(request.Name);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Container container = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == request.Id, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");
        EnsureNotStale(container.UpdatedAt, request.ExpectedUpdatedAt);

        if (container.Id == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot be changed.");
        }

        PendingMovement? movement = null;

        // Unallocated is a system container but not immutable: its name, type,
        // parent, and field values stay fixed. Its child content items are
        // ordinary items and are edited through the item requests.
        if (container.Id == ReservedContainers.UnallocatedId)
        {
            bool coreUnchanged =
                name == container.Name &&
                request.ContainerTypeId == container.ContainerTypeId &&
                (request.ParentContainerId is null ||
                 request.ParentContainerId == container.ParentContainerId) &&
                request.FieldValues.Count == 0 &&
                (request.VirtualGroupingMode is null ||
                 request.VirtualGroupingMode == container.VirtualGroupingMode) &&
                (request.ItemSortField is null ||
                 request.ItemSortField == container.ItemSortField) &&
                (request.ItemSortDirection is null ||
                 request.ItemSortDirection == container.ItemSortDirection);

            if (!coreUnchanged)
            {
                throw new InventoryRuleException("Unallocated cannot be changed.");
            }
        }
        else
        {
            await EnsureSelectableContainerTypeAsync(context, request.ContainerTypeId, cancellationToken);

            Guid? currentParentId = container.ParentContainerId;

            if (currentParentId is null)
            {
                throw new InventoryRuleException("The container has no parent.");
            }

            Guid newParentId = request.ParentContainerId ?? currentParentId.Value;
            if (newParentId != container.ParentContainerId)
            {
                if (container.Id == ReservedContainers.MainId)
                {
                    throw new InventoryRuleException("The main container cannot be moved out of Root.");
                }

                await EnsureMoveAllowedAsync(context, container.Id, newParentId, cancellationToken);

                movement = await MovementLogWriter.CreateMovementAsync(
                    context,
                    container.Id,
                    NodeKind.Container,
                    name,
                    currentParentId.Value,
                    newParentId,
                    cancellationToken);
            }

            container.Name = name;
            container.ContainerTypeId = request.ContainerTypeId;
            container.ParentContainerId = newParentId;
            if (request.VirtualGroupingMode is VirtualGroupingMode mode)
            {
                container.VirtualGroupingMode = mode;
            }

            if (request.ItemSortField is ContainerItemSortField sortField)
            {
                container.ItemSortField = sortField;
            }

            if (request.ItemSortDirection is ContainerSortDirection sortDirection)
            {
                container.ItemSortDirection = sortDirection;
            }

            await ReplaceContainerFieldValuesAsync(
                context,
                container.Id,
                request.ContainerTypeId,
                request.FieldValues,
                request.ConfirmTypeChange,
                cancellationToken);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        container.UpdatedAt = now;

        if (movement is not null)
        {
            await MovementLogWriter.AppendAsync(context, [movement], now, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UpdateItemAsync(
        UpdateItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string name = NameRules.NormalizeNodeName(request.Name);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Item item = await context.Items
            .FirstOrDefaultAsync(row => row.Id == request.Id, cancellationToken)
            ?? throw new InventoryRuleException("The item was not found.");
        EnsureNotStale(item.UpdatedAt, request.ExpectedUpdatedAt);

        ItemKind currentKind = await ReadItemKindAsync(context, item.ItemTypeId, cancellationToken);
        ItemKind newKind = await EnsureItemTypeAsync(context, request.ItemTypeId, cancellationToken);
        Guid containerId = await ResolveParentContainerAsync(context, request.ContainerId, cancellationToken);

        if (currentKind != newKind &&
            (ItemKindRules.IsContent(currentKind) || ItemKindRules.IsContent(newKind)))
        {
            throw new InventoryRuleException(
                "An item cannot be changed to or from a content kind. Delete and recreate it instead.");
        }

        if (containerId != item.ContainerId && ItemKindRules.IsContent(newKind))
        {
            await EnsureContentMoveHeadroomAsync(context, item.Id, containerId, newKind, cancellationToken);
        }

        PendingMovement? movement = containerId != item.ContainerId
            ? await MovementLogWriter.CreateMovementAsync(
                context,
                item.Id,
                NodeKind.Item,
                name,
                item.ContainerId,
                containerId,
                cancellationToken)
            : null;

        if (newKind != ItemKind.Note && request.NoteText is not null)
        {
            throw new InventoryRuleException("Only a Note item can carry note text.");
        }

        if (newKind != ItemKind.List && request.ListEntries is not null)
        {
            throw new InventoryRuleException("Only a List item can carry checklist entries.");
        }

        if (newKind == ItemKind.Attachment &&
            (request.NoteText is not null || request.ListEntries is not null))
        {
            throw new InventoryRuleException(
                "Attachment bytes are not changed through the generic item request.");
        }

        List<NormalizedListEntryInput>? listEntries = request.ListEntries is null
            ? null
            : NormalizeListEntryInputs(request.ListEntries);

        bool isContent = ItemKindRules.IsContent(newKind);
        ValidateQuantity(request.Quantity);

        // A null minimum keeps the stored value; a supplied value replaces it. A
        // content item has no quantity, so it never carries a minimum.
        double minimumQuantity = request.MinimumQuantity ?? item.MinimumQuantity;
        ValidateMinimumQuantity(minimumQuantity, newKind);

        item.Name = name;
        item.ItemTypeId = request.ItemTypeId;
        item.ContainerId = containerId;
        item.Quantity = isContent ? 1 : request.Quantity;
        item.MinimumQuantity = isContent ? 0 : minimumQuantity;
        item.ExpiryDate = isContent ? null : request.ExpiryDate;
        item.MaintenanceDate = isContent ? null : request.MaintenanceDate;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        item.UpdatedAt = now;

        await ReplaceItemFieldValuesAsync(
            context,
            item.Id,
            request.ItemTypeId,
            request.FieldValues,
            request.ConfirmTypeChange,
            cancellationToken);

        if (newKind == ItemKind.Note && request.NoteText is not null)
        {
            await ReplaceNoteTextAsync(context, item.Id, request.NoteText, now, cancellationToken);
        }
        else if (newKind == ItemKind.List && listEntries is not null)
        {
            await ReplaceListEntriesAsync(context, item.Id, listEntries, now, cancellationToken);
        }

        if (movement is not null)
        {
            await MovementLogWriter.AppendAsync(context, [movement], now, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task MoveContainerAsync(
        Guid containerId,
        Guid newParentContainerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Container container = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        if (container.ParentContainerId == newParentContainerId)
        {
            return;
        }

        ReservedContainers.EnsureEditable(containerId);
        if (containerId == ReservedContainers.MainId)
        {
            throw new InventoryRuleException("The main container cannot be moved out of Root.");
        }

        await EnsureMoveAllowedAsync(context, containerId, newParentContainerId, cancellationToken);

        Guid? previousParentId = container.ParentContainerId;

        container.ParentContainerId = newParentContainerId;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        container.UpdatedAt = now;

        if (previousParentId is Guid fromParentId)
        {
            PendingMovement movement = await MovementLogWriter.CreateMovementAsync(
                context,
                container.Id,
                NodeKind.Container,
                container.Name,
                fromParentId,
                newParentContainerId,
                cancellationToken);

            await MovementLogWriter.AppendAsync(context, [movement], now, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task MoveItemAsync(
        Guid itemId,
        Guid newContainerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Item item = await context.Items
            .FirstOrDefaultAsync(row => row.Id == itemId, cancellationToken)
            ?? throw new InventoryRuleException("The item was not found.");

        if (item.ContainerId == newContainerId)
        {
            return;
        }

        Guid containerId = await ResolveParentContainerAsync(context, newContainerId, cancellationToken);

        ItemKind kind = await ReadItemKindAsync(context, item.ItemTypeId, cancellationToken);
        if (ItemKindRules.IsContent(kind))
        {
            await EnsureContentMoveHeadroomAsync(context, item.Id, containerId, kind, cancellationToken);
        }

        Guid previousContainerId = item.ContainerId;

        item.ContainerId = containerId;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        item.UpdatedAt = now;

        PendingMovement movement = await MovementLogWriter.CreateMovementAsync(
            context,
            item.Id,
            NodeKind.Item,
            item.Name,
            previousContainerId,
            containerId,
            cancellationToken);

        await MovementLogWriter.AppendAsync(context, [movement], now, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<MoveVirtualGroupResult> MoveVirtualGroupAsync(
        Guid sourceContainerId,
        string groupKey,
        Guid newContainerId,
        CancellationToken cancellationToken = default)
    {
        if (!VirtualItemGrouper.IsValidGroupKey(groupKey))
        {
            throw new InventoryRuleException("The virtual group key is invalid.");
        }

        if (sourceContainerId == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold items.");
        }

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var sourceContainer = await context.Containers
            .AsNoTracking()
            .Where(row => row.Id == sourceContainerId)
            .Select(row => new { row.Id, row.VirtualGroupingMode })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        if (newContainerId == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold items or user containers.");
        }

        var targetContainer = await context.Containers
            .AsNoTracking()
            .Where(row => row.Id == newContainerId)
            .Select(row => new { row.Id, row.VirtualGroupingMode })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InventoryRuleException("The parent container was not found.");

        Guid targetContainerId = targetContainer.Id;

        bool globalEnabled = await context.DatabaseSettings
            .AsNoTracking()
            .Where(settings => settings.Id == DatabaseSettings.SingletonId)
            .Select(settings => settings.VirtualGroupingEnabled)
            .SingleOrDefaultAsync(cancellationToken);

        if (!VirtualItemGrouper.IsEffectiveEnabled(globalEnabled, sourceContainer.VirtualGroupingMode))
        {
            throw new InventoryRuleException("Virtual grouping is not enabled for this container.");
        }

        var itemRows = await context.Items
            .AsNoTracking()
            .Where(item =>
                item.ContainerId == sourceContainerId &&
                (item.ItemType!.Kind == ItemKind.Food || item.ItemType.Kind == ItemKind.Equipment))
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.ItemTypeId,
                TypeName = item.ItemType!.Name,
                TypeIconKey = item.ItemType.IconKey,
                item.ItemType.Kind,
                item.Quantity,
                item.MinimumQuantity,
                item.ExpiryDate,
                item.MaintenanceDate,
                item.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        List<Guid> ordinaryIds = itemRows.Select(row => row.Id).ToList();
        Dictionary<Guid, List<FieldValueView>> fieldsByItemId = [];

        if (ordinaryIds.Count > 0)
        {
            var fieldRows = await context.ItemFieldValues
                .AsNoTracking()
                .Where(value => ordinaryIds.Contains(value.ItemId))
                .OrderBy(value => value.FieldDefinition!.DisplayOrder)
                .ThenBy(value => value.FieldDefinition!.Name)
                .Select(value => new
                {
                    value.ItemId,
                    value.FieldDefinitionId,
                    Name = value.FieldDefinition!.Name,
                    value.FieldDefinition.FieldType,
                    value.FieldDefinition.IsRequired,
                    value.NumberValue,
                    value.TextValue,
                })
                .ToListAsync(cancellationToken);

            foreach (var row in fieldRows)
            {
                if (!fieldsByItemId.TryGetValue(row.ItemId, out List<FieldValueView>? list))
                {
                    list = [];
                    fieldsByItemId[row.ItemId] = list;
                }

                list.Add(new FieldValueView(
                    row.FieldDefinitionId,
                    row.Name,
                    row.FieldType,
                    row.IsRequired,
                    row.NumberValue,
                    row.TextValue));
            }
        }

        List<VirtualGroupingItemInput> inputs = new(itemRows.Count);
        foreach (var row in itemRows)
        {
            NodeSummary summary = new(
                row.Id,
                NodeKind.Item,
                row.Name,
                row.ItemTypeId,
                row.TypeName,
                ChildCount: 0,
                IsSystem: false,
                row.Quantity,
                row.ExpiryDate,
                row.MaintenanceDate,
                ParentContainerId: sourceContainerId,
                TypeIconKey: row.TypeIconKey,
                ItemKind: row.Kind,
                MinimumQuantity: row.MinimumQuantity);
            IReadOnlyList<FieldValueView> fields =
                fieldsByItemId.TryGetValue(row.Id, out List<FieldValueView>? found)
                    ? found
                    : [];
            inputs.Add(new VirtualGroupingItemInput(summary, row.CreatedAt, fields));
        }

        VirtualGroupingResult grouping = VirtualItemGrouper.Group(sourceContainerId, inputs);
        VirtualItemGroup group = grouping.VirtualGroups
            .FirstOrDefault(candidate => string.Equals(candidate.GroupKey, groupKey, StringComparison.Ordinal))
            ?? throw new InventoryRuleException("The virtual group was not found.");

        bool targetGroupingEnabled = VirtualItemGrouper.IsEffectiveEnabled(
            globalEnabled,
            targetContainer.VirtualGroupingMode);
        string? destinationGroupKey = targetGroupingEnabled
            ? VirtualItemGrouper.ComputeGroupKey(
                targetContainerId,
                group.Name,
                group.ItemTypeId,
                group.ExpiryDate,
                group.MaintenanceDate,
                group.MinimumQuantity,
                group.FieldValues)
            : null;

        if (sourceContainerId == targetContainerId)
        {
            return new MoveVirtualGroupResult(0, group.Members[0].Id, destinationGroupKey);
        }

        List<Guid> memberIds = group.Members.Select(member => member.Id).ToList();
        Dictionary<Guid, Item> itemsById = await context.Items
            .Where(item => memberIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        Dictionary<Guid, string> containerNames = await MovementLogWriter.ReadContainerNamesAsync(
            context,
            [sourceContainerId, targetContainerId],
            cancellationToken);

        string fromContainerName = containerNames[sourceContainerId];
        string toContainerName = containerNames[targetContainerId];
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<PendingMovement> movements = new(group.Members.Count);

        foreach (NodeSummary member in group.Members)
        {
            if (!itemsById.TryGetValue(member.Id, out Item? trackedItem))
            {
                throw new InventoryRuleException("An item in the virtual group was not found.");
            }

            trackedItem.ContainerId = targetContainerId;
            trackedItem.UpdatedAt = now;

            movements.Add(new PendingMovement(
                trackedItem.Id,
                NodeKind.Item,
                trackedItem.Name,
                sourceContainerId,
                fromContainerName,
                targetContainerId,
                toContainerName));
        }

        await MovementLogWriter.AppendAsync(context, movements, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new MoveVirtualGroupResult(movements.Count, group.Members[0].Id, destinationGroupKey);
    }

    public async Task<DeleteContainerResult> DeleteContainerAsync(
        Guid containerId,
        ContainerDeleteMode mode,
        CancellationToken cancellationToken = default)
    {
        if (ReservedContainers.IsReserved(containerId))
        {
            throw new InventoryRuleException("Root, the main container, and Unallocated cannot be removed.");
        }

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Container container = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        DeleteContainerResult result = mode switch
        {
            ContainerDeleteMode.DeleteContents => await DeleteSubtreeAsync(context, container, cancellationToken),
            ContainerDeleteMode.ReparentChildren => await ReparentChildrenAndDeleteAsync(context, container, cancellationToken),
            _ => throw new InventoryRuleException("Choose how the container's contents should be handled."),
        };

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Item item = await context.Items
            .FirstOrDefaultAsync(row => row.Id == itemId, cancellationToken)
            ?? throw new InventoryRuleException("The item was not found.");

        ItemKind kind = await ReadItemKindAsync(context, item.ItemTypeId, cancellationToken);

        List<ItemFieldValue> values = await context.ItemFieldValues
            .Where(value => value.ItemId == item.Id)
            .ToListAsync(cancellationToken);

        context.ItemFieldValues.RemoveRange(values);
        context.Items.Remove(item);

        // Deleting an Attachment item destroys stored bytes, so it changes the
        // container just as ItemAttachmentService.DeleteAsync does. Other item
        // kinds do not record a content change on the container.
        if (kind == ItemKind.Attachment)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            await context.Containers
                .Where(container => container.Id == item.ContainerId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(container => container.UpdatedAt, now),
                    cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<ConsumeItemResult> ConsumeItemAsync(
        Guid itemId,
        double quantityConsumed,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Item item = await context.Items
            .Include(row => row.ItemType)
            .Include(row => row.Container)
            .FirstOrDefaultAsync(row => row.Id == itemId, cancellationToken)
            ?? throw new InventoryRuleException("The item was not found.");

        // Corrupt data (a row whose type or container has disappeared) must fail
        // as a rule error rather than surface a NullReferenceException.
        if (item.ItemType is not ItemType type)
        {
            throw new InventoryRuleException("The item's type no longer exists.");
        }

        if (ItemKindRules.IsContent(type.Kind))
        {
            throw new InventoryRuleException("A Note, List, or Attachment item cannot be consumed.");
        }

        if (!double.IsFinite(quantityConsumed) || quantityConsumed <= 0)
        {
            throw new InventoryRuleException("Enter a quantity greater than zero.");
        }

        if (quantityConsumed > item.Quantity)
        {
            throw new InventoryRuleException("You cannot consume more than the item holds.");
        }

        if (item.Container is not Container container)
        {
            throw new InventoryRuleException("The item's container no longer exists.");
        }

        // Compute the remainder before writing anything. At large magnitudes the
        // subtraction can round back to the stored quantity (for example one
        // millionth of a trillion), which would leave the item unchanged while
        // appending a log entry. Reject that as a no-op instead of recording a
        // consume that never happened.
        double remaining = item.Quantity - quantityConsumed;

        if (!double.IsFinite(remaining))
        {
            throw new InventoryRuleException("The remaining quantity is not a finite number.");
        }

        if (remaining >= item.Quantity)
        {
            throw new InventoryRuleException(
                "The quantity is too small to change the item's stored quantity.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        // The entry snapshots every name, so the history stays readable after a
        // rename or a delete. Sanitising matches the movement log, so a name from a
        // crafted database cannot carry control characters into the report; every
        // write path already keeps the stored lengths inside the column limits.
        context.ConsumptionLogEntries.Add(new ConsumptionLogEntry
        {
            ItemId = item.Id,
            ItemName = NameRules.TruncateNodeName(NameRules.ToDisplaySafeText(item.Name)),
            TypeName = NameRules.TruncateTypeName(NameRules.ToDisplaySafeText(type.Name)),
            ContainerId = item.ContainerId,
            ContainerName = NameRules.TruncateNodeName(NameRules.ToDisplaySafeText(container.Name)),
            Quantity = quantityConsumed,
            ConsumedAt = now,
        });

        bool itemDeleted = remaining <= ConsumedQuantityEpsilon;

        if (itemDeleted)
        {
            // Item field values are a restricted reference, so they are removed
            // explicitly, exactly as DeleteItemAsync does.
            List<ItemFieldValue> values = await context.ItemFieldValues
                .Where(value => value.ItemId == item.Id)
                .ToListAsync(cancellationToken);

            context.ItemFieldValues.RemoveRange(values);
            context.Items.Remove(item);
        }
        else
        {
            item.Quantity = remaining;
            item.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return itemDeleted
            ? new ConsumeItemResult(ItemDeleted: true, RemainingQuantity: 0)
            : new ConsumeItemResult(ItemDeleted: false, RemainingQuantity: remaining);
    }

    public async Task<Guid> DuplicateContainerAsync(
        Guid containerId,
        string? newName = null,
        CancellationToken cancellationToken = default)
    {
        if (ReservedContainers.IsReserved(containerId))
        {
            throw new InventoryRuleException("Root, the main container, and Unallocated cannot be duplicated.");
        }

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Container source = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        List<Guid> sourceSubtreeIds = await CollectSubtreeContainerIdsAsync(
            context,
            source.Id,
            cancellationToken);

        // Check the database-wide attachment budget before any row is copied.
        // The source subtree already fits its own budget; the copy is what can
        // push the target over. Attachments belong to Attachment items, so the
        // subtree total comes from joining them to the items they belong to.
        long copiedAttachmentBytes = await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            where sourceSubtreeIds.Contains(item.ContainerId)
            select (long?)attachment.Length)
            .SumAsync(cancellationToken) ?? 0;
        long storedAttachmentBytes = await context.ItemAttachments
            .AsNoTracking()
            .SumAsync(attachment => (long?)attachment.Length, cancellationToken) ?? 0;

        if (storedAttachmentBytes + copiedAttachmentBytes > ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new InventoryRuleException(
                "Duplicating this container would put the database over the " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "attachment limit.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string copiedName = string.IsNullOrWhiteSpace(newName)
            ? NameRules.CreateCopyName(source.Name)
            : NameRules.NormalizeNodeName(newName);

        Dictionary<Guid, Guid> containerIdMap = [];
        Dictionary<Guid, Guid> itemIdMap = [];
        List<Container> copiedContainers = [];
        List<Item> copiedItems = [];

        // Breadth-first, saving each level before its children so the
        // self-referencing foreign key is always satisfied.
        List<Container> frontier = [source];
        while (frontier.Count > 0)
        {
            List<Container> nextFrontier = [];

            foreach (Container original in frontier)
            {
                bool isCopyRoot = original.Id == source.Id;
                Guid newId = Guid.NewGuid();
                containerIdMap[original.Id] = newId;

                Guid? copyParentId;

                if (isCopyRoot)
                {
                    copyParentId = source.ParentContainerId;
                }
                else if (original.ParentContainerId is Guid originalParentId)
                {
                    copyParentId = containerIdMap[originalParentId];
                }
                else
                {
                    throw new InventoryRuleException(
                        "A container in the copied subtree has no parent.");
                }

                Container copy = new()
                {
                    Id = newId,
                    Name = isCopyRoot ? copiedName : original.Name,
                    ContainerTypeId = original.ContainerTypeId,
                    ParentContainerId = copyParentId,
                    VirtualGroupingMode = original.VirtualGroupingMode,
                    ItemSortField = original.ItemSortField,
                    ItemSortDirection = original.ItemSortDirection,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                context.Containers.Add(copy);
                copiedContainers.Add(copy);

                List<Container> children = await context.Containers
                    .AsNoTracking()
                    .Where(child => child.ParentContainerId == original.Id)
                    .ToListAsync(cancellationToken);

                foreach (Container child in children)
                {
                    if (containerIdMap.ContainsKey(child.Id))
                    {
                        throw new InventoryRuleException("The container tree contains a cycle.");
                    }

                    nextFrontier.Add(child);
                }
            }

            await context.SaveChangesAsync(cancellationToken);

            foreach (Container original in frontier)
            {
                List<Item> items = await context.Items
                    .AsNoTracking()
                    .Where(item => item.ContainerId == original.Id)
                    .ToListAsync(cancellationToken);

                foreach (Item item in items)
                {
                    Guid newItemId = Guid.NewGuid();
                    itemIdMap[item.Id] = newItemId;

                    Item copy = new()
                    {
                        Id = newItemId,
                        Name = item.Name,
                        ItemTypeId = item.ItemTypeId,
                        ContainerId = containerIdMap[original.Id],
                        Quantity = item.Quantity,
                        MinimumQuantity = item.MinimumQuantity,
                        ExpiryDate = item.ExpiryDate,
                        MaintenanceDate = item.MaintenanceDate,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };

                    context.Items.Add(copy);
                    copiedItems.Add(copy);
                }
            }

            await context.SaveChangesAsync(cancellationToken);
            frontier = nextFrontier;
        }

        List<Guid> sourceContainerIds = sourceSubtreeIds;
        List<ContainerFieldValue> sourceContainerValues = await context.ContainerFieldValues
            .AsNoTracking()
            .Where(value => sourceContainerIds.Contains(value.ContainerId))
            .ToListAsync(cancellationToken);

        foreach (ContainerFieldValue value in sourceContainerValues)
        {
            context.ContainerFieldValues.Add(new ContainerFieldValue
            {
                Id = Guid.NewGuid(),
                ContainerId = containerIdMap[value.ContainerId],
                FieldDefinitionId = value.FieldDefinitionId,
                NumberValue = value.NumberValue,
                TextValue = value.TextValue,
            });
        }

        List<Guid> sourceItemIds = itemIdMap.Keys.ToList();
        List<ItemFieldValue> sourceItemValues = await context.ItemFieldValues
            .AsNoTracking()
            .Where(value => sourceItemIds.Contains(value.ItemId))
            .ToListAsync(cancellationToken);

        foreach (ItemFieldValue value in sourceItemValues)
        {
            context.ItemFieldValues.Add(new ItemFieldValue
            {
                Id = Guid.NewGuid(),
                ItemId = itemIdMap[value.ItemId],
                FieldDefinitionId = value.FieldDefinitionId,
                NumberValue = value.NumberValue,
                TextValue = value.TextValue,
            });
        }

        List<ItemListEntry> sourceListEntries = await context.ItemListEntries
            .AsNoTracking()
            .Where(entry => sourceItemIds.Contains(entry.ItemId))
            .ToListAsync(cancellationToken);

        foreach (ItemListEntry entry in sourceListEntries)
        {
            context.ItemListEntries.Add(new ItemListEntry
            {
                Id = Guid.NewGuid(),
                ItemId = itemIdMap[entry.ItemId],
                Text = entry.Text,
                IsChecked = entry.IsChecked,
                DisplayOrder = entry.DisplayOrder,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        List<ItemNote> sourceNotes = await context.ItemNotes
            .AsNoTracking()
            .Where(note => sourceItemIds.Contains(note.ItemId))
            .ToListAsync(cancellationToken);

        foreach (ItemNote note in sourceNotes)
        {
            context.ItemNotes.Add(new ItemNote
            {
                ItemId = itemIdMap[note.ItemId],
                Text = note.Text,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await context.SaveChangesAsync(cancellationToken);

        // Attachments hold the only bulk data in the copy. Load one at a time,
        // store its duplicate, and release it before the next one.
        List<Guid> sourceAttachmentItemIds = await context.ItemAttachments
            .AsNoTracking()
            .Where(attachment => sourceItemIds.Contains(attachment.ItemId))
            .Select(attachment => attachment.ItemId)
            .ToListAsync(cancellationToken);

        foreach (Guid sourceAttachmentItemId in sourceAttachmentItemIds)
        {
            ItemAttachment? sourceAttachment = await context.ItemAttachments
                .AsNoTracking()
                .FirstOrDefaultAsync(attachment => attachment.ItemId == sourceAttachmentItemId, cancellationToken);

            if (sourceAttachment is null)
            {
                continue;
            }

            ItemAttachment copy = new()
            {
                ItemId = itemIdMap[sourceAttachmentItemId],
                FileName = sourceAttachment.FileName,
                ContentType = sourceAttachment.ContentType,
                Length = sourceAttachment.Length,
                Sha256 = sourceAttachment.Sha256,
                // A duplicate owns its own bytes; sharing the array would let a
                // later in-place edit of one row corrupt the other.
                Content = [.. sourceAttachment.Content],
                CreatedAt = now,
            };

            context.ItemAttachments.Add(copy);
            await context.SaveChangesAsync(cancellationToken);

            // Detaching the stored row lets the copied bytes be collected before
            // the next attachment is read.
            context.Entry(copy).State = EntityState.Detached;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The copied root is the first container created.
        return copiedContainers[0].Id;
    }

    /// <summary>
    /// Collects a container and its descendants breadth-first. Used by duplicate
    /// to check the whole subtree's attachment budget before anything is copied.
    /// </summary>
    private static async Task<List<Guid>> CollectSubtreeContainerIdsAsync(
        InventoryDbContext context,
        Guid rootId,
        CancellationToken cancellationToken)
    {
        List<Guid> ids = [rootId];
        HashSet<Guid> seen = [rootId];

        for (int index = 0; index < ids.Count; index++)
        {
            Guid current = ids[index];
            List<Guid> children = await context.Containers
                .AsNoTracking()
                .Where(container => container.ParentContainerId == current)
                .Select(container => container.Id)
                .ToListAsync(cancellationToken);

            foreach (Guid child in children)
            {
                if (seen.Add(child))
                {
                    ids.Add(child);
                }
            }
        }

        return ids;
    }

    public async Task<Guid> DuplicateItemAsync(
        Guid itemId,
        string? newName = null,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Item source = await context.Items
            .FirstOrDefaultAsync(row => row.Id == itemId, cancellationToken)
            ?? throw new InventoryRuleException("The item was not found.");

        ItemKind kind = await ReadItemKindAsync(context, source.ItemTypeId, cancellationToken);

        ItemNote? sourceNote = null;
        List<ItemListEntry> sourceListEntries = [];
        ItemAttachment? sourceAttachment = null;

        if (kind == ItemKind.Note)
        {
            await EnsureContentItemHeadroomAsync(context, source.ContainerId, ItemKind.Note, cancellationToken);
            sourceNote = await context.ItemNotes
                .AsNoTracking()
                .FirstOrDefaultAsync(note => note.ItemId == itemId, cancellationToken);
        }
        else if (kind == ItemKind.List)
        {
            await EnsureContentItemHeadroomAsync(context, source.ContainerId, ItemKind.List, cancellationToken);
            sourceListEntries = await context.ItemListEntries
                .AsNoTracking()
                .Where(entry => entry.ItemId == itemId)
                .ToListAsync(cancellationToken);
        }
        else if (kind == ItemKind.Attachment)
        {
            long sourceAttachmentLength = await context.ItemAttachments
                .AsNoTracking()
                .Where(attachment => attachment.ItemId == itemId)
                .Select(attachment => (long?)attachment.Length)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InventoryRuleException("The attachment's content was not found.");

            await EnsureAttachmentDuplicationHeadroomAsync(
                context,
                source.ContainerId,
                sourceAttachmentLength,
                cancellationToken);

            sourceAttachment = await context.ItemAttachments
                .AsNoTracking()
                .FirstOrDefaultAsync(attachment => attachment.ItemId == itemId, cancellationToken)
                ?? throw new InventoryRuleException("The attachment's content was not found.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid newItemId = Guid.NewGuid();

        context.Items.Add(new Item
        {
            Id = newItemId,
            Name = string.IsNullOrWhiteSpace(newName)
                ? source.Name
                : NameRules.NormalizeNodeName(newName),
            ItemTypeId = source.ItemTypeId,
            ContainerId = source.ContainerId,
            Quantity = source.Quantity,
            MinimumQuantity = source.MinimumQuantity,
            ExpiryDate = source.ExpiryDate,
            MaintenanceDate = source.MaintenanceDate,
            CreatedAt = now,
            UpdatedAt = now,
        });

        List<ItemFieldValue> sourceValues = await context.ItemFieldValues
            .AsNoTracking()
            .Where(value => value.ItemId == itemId)
            .ToListAsync(cancellationToken);

        foreach (ItemFieldValue value in sourceValues)
        {
            context.ItemFieldValues.Add(new ItemFieldValue
            {
                Id = Guid.NewGuid(),
                ItemId = newItemId,
                FieldDefinitionId = value.FieldDefinitionId,
                NumberValue = value.NumberValue,
                TextValue = value.TextValue,
            });
        }

        if (sourceNote is not null)
        {
            context.ItemNotes.Add(new ItemNote
            {
                ItemId = newItemId,
                Text = sourceNote.Text,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        foreach (ItemListEntry entry in sourceListEntries)
        {
            context.ItemListEntries.Add(new ItemListEntry
            {
                Id = Guid.NewGuid(),
                ItemId = newItemId,
                Text = entry.Text,
                IsChecked = entry.IsChecked,
                DisplayOrder = entry.DisplayOrder,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        if (sourceAttachment is not null)
        {
            context.ItemAttachments.Add(new ItemAttachment
            {
                ItemId = newItemId,
                FileName = sourceAttachment.FileName,
                ContentType = sourceAttachment.ContentType,
                Length = sourceAttachment.Length,
                Sha256 = sourceAttachment.Sha256,
                // A duplicate owns its own bytes; sharing the array would let a
                // later in-place edit of one row corrupt the other.
                Content = [.. sourceAttachment.Content],
                CreatedAt = now,
            });
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return newItemId;
    }

    /// <summary>
    /// Rejects moving a content item into a container that has no room for it.
    /// The item is not in the target container yet, so the count and bytes it
    /// contributes are added to what is already there.
    /// </summary>
    private static async Task EnsureContentMoveHeadroomAsync(
        InventoryDbContext context,
        Guid itemId,
        Guid targetContainerId,
        ItemKind kind,
        CancellationToken cancellationToken)
    {
        await EnsureContentItemHeadroomAsync(context, targetContainerId, kind, cancellationToken);

        if (kind != ItemKind.Attachment)
        {
            return;
        }

        long length = await context.ItemAttachments
            .AsNoTracking()
            .Where(attachment => attachment.ItemId == itemId)
            .Select(attachment => (long?)attachment.Length)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InventoryRuleException("The attachment's content was not found.");

        long containerBytes = await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            where item.ContainerId == targetContainerId
            select (long?)attachment.Length)
            .SumAsync(cancellationToken) ?? 0;

        if (containerBytes + length > ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                "A container can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }
    }

    /// <summary>
    /// Rejects duplicating an Attachment item when the copy would break the
    /// per-container count or byte cap, or the database-wide byte cap.
    /// </summary>
    private static async Task EnsureAttachmentDuplicationHeadroomAsync(
        InventoryDbContext context,
        Guid containerId,
        long length,
        CancellationToken cancellationToken)
    {
        await EnsureContentItemHeadroomAsync(context, containerId, ItemKind.Attachment, cancellationToken);

        long containerBytes = await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            where item.ContainerId == containerId
            select (long?)attachment.Length)
            .SumAsync(cancellationToken) ?? 0;

        if (containerBytes + length > ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                "A container can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }

        long databaseBytes = await context.ItemAttachments
            .AsNoTracking()
            .SumAsync(attachment => (long?)attachment.Length, cancellationToken) ?? 0;

        if (databaseBytes + length > ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new InventoryRuleException(
                "The database can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "of attachments.");
        }
    }

    private static async Task<DeleteContainerResult> DeleteSubtreeAsync(
        InventoryDbContext context,
        Container container,
        CancellationToken cancellationToken)
    {
        List<Guid> containerIds = await ContainerSubtreeQueries.CollectSubtreeIdsAsync(context, container.Id, cancellationToken);
        List<Container> containers = await context.Containers
            .Where(row => containerIds.Contains(row.Id))
            .ToListAsync(cancellationToken);

        List<Item> items = await context.Items
            .Where(item => containerIds.Contains(item.ContainerId))
            .ToListAsync(cancellationToken);
        List<Guid> itemIds = items.Select(item => item.Id).ToList();

        List<ItemFieldValue> itemValues = await context.ItemFieldValues
            .Where(value => itemIds.Contains(value.ItemId))
            .ToListAsync(cancellationToken);
        List<ContainerFieldValue> containerValues = await context.ContainerFieldValues
            .Where(value => containerIds.Contains(value.ContainerId))
            .ToListAsync(cancellationToken);

        context.ItemFieldValues.RemoveRange(itemValues);
        context.ContainerFieldValues.RemoveRange(containerValues);

        // Content rows (ItemNote, ItemListEntry, ItemAttachment) cascade with the
        // items that own them, so removing the items removes the content too.
        context.Items.RemoveRange(items);
        await context.SaveChangesAsync(cancellationToken);

        // Delete deepest containers first so the restricted self-reference is
        // never violated, even if the database cannot cascade.
        Dictionary<Guid, Container> byId = containers.ToDictionary(row => row.Id);
        for (int index = containerIds.Count - 1; index >= 0; index--)
        {
            if (byId.TryGetValue(containerIds[index], out Container? row))
            {
                context.Containers.Remove(row);
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        return new DeleteContainerResult(
            DeletedContainers: containerIds.Count,
            DeletedItems: items.Count,
            ReparentedContainers: 0,
            ReparentedItems: 0);
    }

    private async Task<DeleteContainerResult> ReparentChildrenAndDeleteAsync(
        InventoryDbContext context,
        Container container,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<Container> childContainers = await context.Containers
            .Where(child => child.ParentContainerId == container.Id)
            .ToListAsync(cancellationToken);
        List<Item> childItems = await context.Items
            .Where(item => item.ContainerId == container.Id)
            .ToListAsync(cancellationToken);

        await EnsureReparentedContentFitsAsync(context, childItems, cancellationToken);

        List<PendingMovement> movements = await BuildReparentMovementsAsync(
            context,
            container,
            childContainers,
            childItems,
            cancellationToken);

        foreach (Container child in childContainers)
        {
            child.ParentContainerId = ReservedContainers.UnallocatedId;
            child.UpdatedAt = now;
        }

        foreach (Item item in childItems)
        {
            item.ContainerId = ReservedContainers.UnallocatedId;
            item.UpdatedAt = now;
        }

        await MovementLogWriter.AppendAsync(context, movements, now, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        List<ContainerFieldValue> containerValues = await context.ContainerFieldValues
            .Where(value => value.ContainerId == container.Id)
            .ToListAsync(cancellationToken);

        context.ContainerFieldValues.RemoveRange(containerValues);

        // Child items keep their content when they are reparented. The container
        // owns no content of its own; content belongs to the items.
        context.Containers.Remove(container);

        await context.SaveChangesAsync(cancellationToken);

        return new DeleteContainerResult(
            DeletedContainers: 1,
            DeletedItems: 0,
            ReparentedContainers: childContainers.Count,
            ReparentedItems: childItems.Count);
    }

    /// <summary>
    /// Keeps the reparent-children deletion path inside the content caps of
    /// Unallocated. The moved items are ordinary leaves, so the counts and the
    /// attachment bytes they add must fit before anything is written.
    /// </summary>
    private static async Task EnsureReparentedContentFitsAsync(
        InventoryDbContext context,
        List<Item> children,
        CancellationToken cancellationToken)
    {
        if (children.Count == 0)
        {
            return;
        }

        List<Guid> typeIds = children.Select(item => item.ItemTypeId).Distinct().ToList();
        Dictionary<Guid, ItemKind> kinds = await context.ItemTypes
            .AsNoTracking()
            .Where(type => typeIds.Contains(type.Id))
            .Select(type => new { type.Id, type.Kind })
            .ToDictionaryAsync(row => row.Id, row => row.Kind, cancellationToken);

        Dictionary<ItemKind, int> incoming = [];
        foreach (Item child in children)
        {
            // Corrupt data (an item whose type row has disappeared) must fail as a
            // rule error rather than surface a KeyNotFoundException to the caller.
            if (!kinds.TryGetValue(child.ItemTypeId, out ItemKind kind))
            {
                throw new InventoryRuleException(
                    "A child item's type no longer exists; refresh the tree and try again.");
            }

            if (!ItemKindRules.IsContent(kind))
            {
                continue;
            }

            incoming.TryGetValue(kind, out int count);
            incoming[kind] = count + 1;
        }

        if (incoming.Count == 0)
        {
            return;
        }

        var existing = await (
            from item in context.Items.AsNoTracking()
            join type in context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
            where item.ContainerId == ReservedContainers.UnallocatedId &&
                  (type.Kind == ItemKind.Note ||
                   type.Kind == ItemKind.List ||
                   type.Kind == ItemKind.Attachment)
            group item by type.Kind into grouped
            select new { Kind = grouped.Key, Count = grouped.Count() })
            .ToListAsync(cancellationToken);

        Dictionary<ItemKind, int> existingCounts =
            existing.ToDictionary(row => row.Kind, row => row.Count);

        foreach (KeyValuePair<ItemKind, int> addition in incoming)
        {
            int cap = addition.Key switch
            {
                ItemKind.Note => ItemContentRules.MaxNoteItemsPerContainer,
                ItemKind.List => ItemContentRules.MaxListItemsPerContainer,
                _ => ItemContentRules.MaxAttachmentsPerContainer,
            };

            existingCounts.TryGetValue(addition.Key, out int stored);
            if (stored + addition.Value > cap)
            {
                throw new InventoryRuleException(
                    $"Unallocated can hold at most {cap} {addition.Key} items directly.");
            }
        }

        if (!incoming.ContainsKey(ItemKind.Attachment))
        {
            return;
        }

        List<Guid> attachmentItemIds = children
            .Where(item => kinds[item.ItemTypeId] == ItemKind.Attachment)
            .Select(item => item.Id)
            .ToList();

        long incomingBytes = await context.ItemAttachments
            .AsNoTracking()
            .Where(attachment => attachmentItemIds.Contains(attachment.ItemId))
            .SumAsync(attachment => (long?)attachment.Length, cancellationToken) ?? 0;

        long existingBytes = await (
            from attachment in context.ItemAttachments.AsNoTracking()
            join item in context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            where item.ContainerId == ReservedContainers.UnallocatedId
            select (long?)attachment.Length)
            .SumAsync(cancellationToken) ?? 0;

        if (existingBytes + incomingBytes > ItemContentRules.MaxAttachmentBytesPerContainer)
        {
            throw new InventoryRuleException(
                "Unallocated can hold at most " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                "of attachments.");
        }
    }

    private static async Task<Guid> ResolveParentContainerAsync(
        InventoryDbContext context,
        Guid? requestedParentId,
        CancellationToken cancellationToken)
    {
        Guid parentId = requestedParentId ?? ReservedContainers.UnallocatedId;

        if (parentId == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold items or user containers.");
        }

        bool exists = await context.Containers
            .AsNoTracking()
            .AnyAsync(container => container.Id == parentId, cancellationToken);

        if (!exists)
        {
            throw new InventoryRuleException("The parent container was not found.");
        }

        return parentId;
    }

    private static async Task EnsureSelectableContainerTypeAsync(
        InventoryDbContext context,
        Guid containerTypeId,
        CancellationToken cancellationToken)
    {
        bool exists = await context.ContainerTypes
            .AsNoTracking()
            .AnyAsync(type => type.Id == containerTypeId && !type.IsSystem, cancellationToken);

        if (!exists)
        {
            throw new InventoryRuleException("Choose a valid container type.");
        }
    }

    private static async Task<ItemKind> EnsureItemTypeAsync(
        InventoryDbContext context,
        Guid itemTypeId,
        CancellationToken cancellationToken)
    {
        ItemKind? kind = await context.ItemTypes
            .AsNoTracking()
            .Where(type => type.Id == itemTypeId)
            .Select(type => (ItemKind?)type.Kind)
            .FirstOrDefaultAsync(cancellationToken);

        return kind ?? throw new InventoryRuleException("Choose a valid item type.");
    }

    private static async Task<ItemKind> ReadItemKindAsync(
        InventoryDbContext context,
        Guid itemTypeId,
        CancellationToken cancellationToken)
    {
        ItemKind? kind = await context.ItemTypes
            .AsNoTracking()
            .Where(type => type.Id == itemTypeId)
            .Select(type => (ItemKind?)type.Kind)
            .FirstOrDefaultAsync(cancellationToken);

        return kind ?? throw new InventoryRuleException("The item's type no longer exists.");
    }

    /// <summary>
    /// Rejects adding another Note, List, or Attachment item when the container
    /// already holds the per-kind cap. Content items are ordinary leaves, so the
    /// cap is enforced here rather than by a schema constraint.
    /// </summary>
    private static async Task EnsureContentItemHeadroomAsync(
        InventoryDbContext context,
        Guid containerId,
        ItemKind kind,
        CancellationToken cancellationToken)
    {
        int max = kind switch
        {
            ItemKind.Note => ItemContentRules.MaxNoteItemsPerContainer,
            ItemKind.List => ItemContentRules.MaxListItemsPerContainer,
            ItemKind.Attachment => ItemContentRules.MaxAttachmentsPerContainer,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a content kind."),
        };

        int count = await (
            from item in context.Items.AsNoTracking()
            join type in context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
            where item.ContainerId == containerId && type.Kind == kind
            select item)
            .CountAsync(cancellationToken);

        if (count >= max)
        {
            throw new InventoryRuleException(
                $"A container can hold at most {max} {kind} items.");
        }
    }

    private static async Task EnsureMoveAllowedAsync(
        InventoryDbContext context,
        Guid containerId,
        Guid newParentId,
        CancellationToken cancellationToken)
    {
        if (newParentId == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Only the main container and Unallocated may sit under Root.");
        }

        if (newParentId == containerId)
        {
            throw new InventoryRuleException("A container cannot be moved into itself.");
        }

        bool parentExists = await context.Containers
            .AsNoTracking()
            .AnyAsync(container => container.Id == newParentId, cancellationToken);

        if (!parentExists)
        {
            throw new InventoryRuleException("The target container was not found.");
        }

        // Walk from the target parent up to Root. Meeting the moved container
        // on the way means the target is inside its own subtree.
        Guid? currentId = newParentId;
        HashSet<Guid> visited = [];
        while (currentId is not null)
        {
            if (currentId == containerId)
            {
                throw new InventoryRuleException("A container cannot be moved into itself or one of its descendants.");
            }

            if (!visited.Add(currentId.Value))
            {
                throw new InventoryRuleException("The tree contains a cycle.");
            }

            var node = await context.Containers
                .AsNoTracking()
                .Where(container => container.Id == currentId)
                .Select(container => new { container.ParentContainerId })
                .FirstOrDefaultAsync(cancellationToken);

            if (node is null)
            {
                throw new InventoryRuleException("The tree is not connected to Root.");
            }

            currentId = node.ParentContainerId;
        }
    }

    private static async Task ReplaceContainerFieldValuesAsync(
        InventoryDbContext context,
        Guid containerId,
        Guid containerTypeId,
        IReadOnlyList<FieldValueInput> inputs,
        bool confirmTypeChange,
        CancellationToken cancellationToken)
    {
        List<FieldValueValidator.FieldDefinitionSpec> definitions = await context.ContainerFieldDefinitions
            .AsNoTracking()
            .Where(definition => definition.ContainerTypeId == containerTypeId)
            .Select(definition => new FieldValueValidator.FieldDefinitionSpec(
                definition.Id,
                definition.Name,
                definition.FieldType,
                definition.IsRequired))
            .ToListAsync(cancellationToken);

        IReadOnlyList<FieldValueInput> normalized = FieldValueValidator.Normalize(inputs, definitions);
        List<Guid> definitionIds = definitions.Select(definition => definition.Id).ToList();

        bool hasIncompatibleValues = await context.ContainerFieldValues
            .AnyAsync(
                value => value.ContainerId == containerId && !definitionIds.Contains(value.FieldDefinitionId),
                cancellationToken);

        if (hasIncompatibleValues && !confirmTypeChange)
        {
            throw new InventoryRuleException(
                "Changing the type would discard existing field values. Confirm the change to continue.");
        }

        await context.ContainerFieldValues
            .Where(value => value.ContainerId == containerId)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (FieldValueInput input in normalized)
        {
            context.ContainerFieldValues.Add(new ContainerFieldValue
            {
                Id = Guid.NewGuid(),
                ContainerId = containerId,
                FieldDefinitionId = input.FieldDefinitionId,
                NumberValue = input.NumberValue,
                TextValue = input.TextValue,
            });
        }
    }

    private static async Task ReplaceItemFieldValuesAsync(
        InventoryDbContext context,
        Guid itemId,
        Guid itemTypeId,
        IReadOnlyList<FieldValueInput> inputs,
        bool confirmTypeChange,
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

        IReadOnlyList<FieldValueInput> normalized = FieldValueValidator.Normalize(inputs, definitions);
        List<Guid> definitionIds = definitions.Select(definition => definition.Id).ToList();

        bool hasIncompatibleValues = await context.ItemFieldValues
            .AnyAsync(
                value => value.ItemId == itemId && !definitionIds.Contains(value.FieldDefinitionId),
                cancellationToken);

        if (hasIncompatibleValues && !confirmTypeChange)
        {
            throw new InventoryRuleException(
                "Changing the type would discard existing field values. Confirm the change to continue.");
        }

        await context.ItemFieldValues
            .Where(value => value.ItemId == itemId)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (FieldValueInput input in normalized)
        {
            context.ItemFieldValues.Add(new ItemFieldValue
            {
                Id = Guid.NewGuid(),
                ItemId = itemId,
                FieldDefinitionId = input.FieldDefinitionId,
                NumberValue = input.NumberValue,
                TextValue = input.TextValue,
            });
        }
    }

    private static void ValidateQuantity(double quantity)
    {
        if (!NumericRules.IsPlausibleQuantity(quantity))
        {
            throw new InventoryRuleException(
                $"Quantity must be a finite number between zero and {NumericRules.MaxQuantity:0}.");
        }
    }

    /// <summary>
    /// Validates a desired minimum quantity. Content items have no quantity, so a
    /// non-zero minimum is rejected rather than silently dropped.
    /// </summary>
    private static void ValidateMinimumQuantity(double minimumQuantity, ItemKind kind)
    {
        if (!NumericRules.IsPlausibleQuantity(minimumQuantity))
        {
            throw new InventoryRuleException(
                $"Minimum quantity must be a finite number between zero and {NumericRules.MaxQuantity:0}.");
        }

        if (ItemKindRules.IsContent(kind) && minimumQuantity != 0)
        {
            throw new InventoryRuleException(
                "A Note, List, or Attachment item cannot have a minimum quantity.");
        }
    }

    /// <summary>
    /// Normalises checklist text and rejects structural mistakes before any
    /// transaction opens: too many entries, an empty or oversized text, a
    /// non-empty id that is missing, or the same id twice. The entries belong to
    /// one List item.
    /// </summary>
    private static List<NormalizedListEntryInput> NormalizeListEntryInputs(
        IReadOnlyList<ItemListEntryInput> inputs)
    {
        if (inputs.Count > ItemContentRules.MaxListEntriesPerListItem)
        {
            throw new InventoryRuleException(
                $"A List item can hold at most {ItemContentRules.MaxListEntriesPerListItem} checklist entries.");
        }

        HashSet<Guid> seenIds = [];
        List<NormalizedListEntryInput> normalized = new(inputs.Count);

        foreach (ItemListEntryInput input in inputs)
        {
            string text = ItemContentRules.NormalizeListItemText(input.Text);

            if (input.Id is Guid id)
            {
                if (id == Guid.Empty)
                {
                    throw new InventoryRuleException("A checklist entry id must not be empty.");
                }

                if (!seenIds.Add(id))
                {
                    throw new InventoryRuleException(
                        "The same checklist entry id was supplied more than once.");
                }
            }

            normalized.Add(new NormalizedListEntryInput(input.Id, text, input.IsChecked));
        }

        return normalized;
    }

    /// <summary>
    /// Adds the supplied entries to a new List item in order. A new item has no
    /// stored entries, so the supplied ids are not meaningful and every entry
    /// gets a fresh one.
    /// </summary>
    private static void AddListEntries(
        InventoryDbContext context,
        Guid itemId,
        IReadOnlyList<NormalizedListEntryInput> inputs,
        DateTimeOffset now)
    {
        for (int index = 0; index < inputs.Count; index++)
        {
            NormalizedListEntryInput input = inputs[index];

            context.ItemListEntries.Add(new ItemListEntry
            {
                Id = Guid.NewGuid(),
                ItemId = itemId,
                Text = input.Text,
                IsChecked = input.IsChecked,
                DisplayOrder = index,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
    }

    /// <summary>
    /// Replaces the text of a Note item. A null value keeps the stored text, a
    /// supplied value replaces it, and whitespace clears it. The row is created
    /// when the Note item does not have one yet.
    /// </summary>
    private static async Task ReplaceNoteTextAsync(
        InventoryDbContext context,
        Guid itemId,
        string? text,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string? normalized = ItemContentRules.NormalizeNotes(text);
        ItemNote? note = await context.ItemNotes
            .FirstOrDefaultAsync(row => row.ItemId == itemId, cancellationToken);

        if (note is null)
        {
            context.ItemNotes.Add(new ItemNote
            {
                ItemId = itemId,
                Text = normalized,
                CreatedAt = now,
                UpdatedAt = now,
            });
            return;
        }

        note.Text = normalized;
        note.UpdatedAt = now;
    }

    /// <summary>
    /// Replaces every checklist entry of one List item in place. Supplied ids
    /// that already belong to the item keep their row (and creation time);
    /// unknown ids and entries without an id get a new row. An id owned by
    /// another List item is rejected rather than moved.
    /// </summary>
    private static async Task ReplaceListEntriesAsync(
        InventoryDbContext context,
        Guid itemId,
        IReadOnlyList<NormalizedListEntryInput> inputs,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        List<Guid> suppliedIds = inputs
            .Where(input => input.Id is not null)
            .Select(input => input.Id!.Value)
            .ToList();

        if (suppliedIds.Count > 0)
        {
            bool belongsElsewhere = await context.ItemListEntries
                .AsNoTracking()
                .AnyAsync(
                    entry => suppliedIds.Contains(entry.Id) && entry.ItemId != itemId,
                    cancellationToken);

            if (belongsElsewhere)
            {
                throw new InventoryRuleException(
                    "A checklist entry belongs to another List item and cannot be reused here.");
            }
        }

        List<ItemListEntry> existing = await context.ItemListEntries
            .Where(entry => entry.ItemId == itemId)
            .ToListAsync(cancellationToken);

        Dictionary<Guid, ItemListEntry> existingById = existing.ToDictionary(entry => entry.Id);
        HashSet<Guid> retainedIds = [];

        for (int index = 0; index < inputs.Count; index++)
        {
            NormalizedListEntryInput input = inputs[index];

            if (input.Id is Guid suppliedId &&
                existingById.TryGetValue(suppliedId, out ItemListEntry? row))
            {
                row.Text = input.Text;
                row.IsChecked = input.IsChecked;
                row.DisplayOrder = index;
                row.UpdatedAt = now;
                retainedIds.Add(suppliedId);
                continue;
            }

            Guid newId = Guid.NewGuid();

            context.ItemListEntries.Add(new ItemListEntry
            {
                Id = newId,
                ItemId = itemId,
                Text = input.Text,
                IsChecked = input.IsChecked,
                DisplayOrder = index,
                CreatedAt = now,
                UpdatedAt = now,
            });

            retainedIds.Add(newId);
        }

        context.ItemListEntries.RemoveRange(
            existing.Where(entry => !retainedIds.Contains(entry.Id)));
    }

    private sealed record NormalizedListEntryInput(Guid? Id, string Text, bool IsChecked);

    /// <summary>
    /// One log entry per direct child that a reparenting delete moves to
    /// Unallocated, so the survivors' change of container is recorded as one move
    /// each.
    /// </summary>
    private static async Task<List<PendingMovement>> BuildReparentMovementsAsync(
        InventoryDbContext context,
        Container container,
        List<Container> childContainers,
        List<Item> childItems,
        CancellationToken cancellationToken)
    {
        if (childContainers.Count == 0 && childItems.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, string> names = await MovementLogWriter.ReadContainerNamesAsync(
            context,
            [container.Id, ReservedContainers.UnallocatedId],
            cancellationToken);

        string fromContainerName = names[container.Id];
        string toContainerName = names[ReservedContainers.UnallocatedId];

        List<PendingMovement> movements = new(childContainers.Count + childItems.Count);

        foreach (Container child in childContainers)
        {
            movements.Add(new PendingMovement(
                child.Id,
                NodeKind.Container,
                child.Name,
                container.Id,
                fromContainerName,
                ReservedContainers.UnallocatedId,
                toContainerName));
        }

        foreach (Item item in childItems)
        {
            movements.Add(new PendingMovement(
                item.Id,
                NodeKind.Item,
                item.Name,
                container.Id,
                fromContainerName,
                ReservedContainers.UnallocatedId,
                toContainerName));
        }

        return movements;
    }

    /// <summary>
    /// Rejects a write that was composed from a stale read. The check runs inside
    /// the write transaction, so it compares against the row the write replaces.
    /// </summary>
    /// <remarks>
    /// The comparison is only as sharp as the <c>UpdatedAt</c> clock: two writes
    /// that happen within the clock's resolution produce the same timestamp, so a
    /// write composed from the first of them can still pass after the second has
    /// landed. That window is small (the desktop app and the MCP host are the only
    /// writers and both write rarely), but it is not zero. A monotonic counter or
    /// a rowversion column would close it; that needs a schema change and is
    /// deliberately not part of this guard.
    /// </remarks>
    private static void EnsureNotStale(DateTimeOffset storedUpdatedAt, DateTimeOffset? expectedUpdatedAt)
    {
        if (expectedUpdatedAt is DateTimeOffset expected && expected != storedUpdatedAt)
        {
            throw new InventoryRuleException("The node changed since it was read. Reload and try again.")
            {
                IsConflict = true,
            };
        }
    }
}
