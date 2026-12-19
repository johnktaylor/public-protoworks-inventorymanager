using System.Globalization;
using System.Text;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Validates a parsed import source before anything is written: unique ids,
/// referential integrity, exactly one acyclic tree rooted at Root, items as
/// leaves, plausible names/numbers/dates, reserved-node rules, and field values
/// that match their definition's owner, type, length, and required state.
/// </summary>
internal static class ImportValidator
{
    public static void Validate(
        ImportDocument document,
        ImportLimits limits,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        if (document.Manifest is null)
        {
            throw new ImportException("The import source has no manifest.");
        }

        if (!TemporalRules.IsPlausibleTimestamp(document.Manifest.ExportedAt))
        {
            throw new ImportException("The manifest has an implausible exportedAt timestamp.");
        }

        Dictionary<Guid, ImportedContainerType> containerTypes = IndexUnique(
            document.ContainerTypes,
            type => type.Id,
            type => type.Line,
            "container type");

        Dictionary<Guid, ImportedItemType> itemTypes = IndexUnique(
            document.ItemTypes,
            type => type.Id,
            type => type.Line,
            "item type");

        Dictionary<Guid, ImportedContainerFieldDefinition> containerDefinitions = IndexUnique(
            document.ContainerFieldDefinitions,
            definition => definition.Id,
            definition => definition.Line,
            "container field definition");

        Dictionary<Guid, ImportedItemFieldDefinition> itemDefinitions = IndexUnique(
            document.ItemFieldDefinitions,
            definition => definition.Id,
            definition => definition.Line,
            "item field definition");

        Dictionary<Guid, ImportedContainer> containers = IndexUnique(
            document.Containers,
            container => container.Id,
            container => container.Line,
            "container");

        Dictionary<Guid, ImportedItem> items = IndexUnique(
            document.Items,
            item => item.Id,
            item => item.Line,
            "item");

        ValidateCrossGroupIds(containers, items);
        ValidateContainerTypes(containerTypes, profileCatalog);
        ValidateItemTypes(itemTypes, profileCatalog);
        ValidateContainerDefinitions(containerDefinitions, containerTypes);
        ValidateItemDefinitions(itemDefinitions, itemTypes);
        ValidateContainers(containers, containerTypes);
        ValidateItems(items, containers, itemTypes);
        ValidateItemNotes(document.ItemNotes, items, itemTypes);
        ValidateItemListEntries(document.ItemListEntries, items, itemTypes);
        ValidateItemAttachments(document.ItemAttachments, items, itemTypes, limits);
        ValidateContainerFieldValues(document.ContainerFieldValues, containers, containerDefinitions, limits);
        ValidateItemFieldValues(document.ItemFieldValues, items, itemDefinitions, limits);
    }

    private static void ValidateCrossGroupIds(
        Dictionary<Guid, ImportedContainer> containers,
        Dictionary<Guid, ImportedItem> items)
    {
        foreach (ImportedItem item in items.Values)
        {
            if (ReservedContainers.IsReserved(item.Id))
            {
                throw Fail(item.Line, "An item cannot use a reserved container id.");
            }

            if (containers.ContainsKey(item.Id))
            {
                throw Fail(item.Line, "An item id collides with a container id.");
            }
        }
    }

    private static void ValidateContainerTypes(
        Dictionary<Guid, ImportedContainerType> types,
        IInventoryProfileCatalog? profileCatalog)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

        foreach (ImportedContainerType type in types.Values)
        {
            ValidateName(type.Name, NameRules.MaxTypeNameLength, type.Line, "A container type");

            if (!names.Add(type.Name))
            {
                throw Fail(type.Line, $"Container type name '{Safe(type.Name)}' is used more than once.");
            }

            bool reserved = ReservedContainerTypes.IsReserved(type.Id);
            if (type.IsSystem != reserved)
            {
                throw Fail(type.Line, "System container types are reserved for Root and Unallocated.");
            }

            bool knownBuiltIn = BuiltInTypes.IsBuiltInContainerType(type.Id);
            if (type.IsBuiltIn && !knownBuiltIn)
            {
                throw Fail(type.Line, $"Unknown built-in container type '{Safe(type.Name)}'.");
            }

            if (!type.IsBuiltIn && knownBuiltIn)
            {
                throw Fail(type.Line, $"Container type '{Safe(type.Name)}' is built in but is not marked as such.");
            }

            if (type.IconKey is not null && !TypeIconKeys.IsValidStoredOrImportedKey(type.IconKey, profileCatalog))
            {
                throw Fail(
                    type.Line,
                    $"Container type '{Safe(type.Name)}' has an unknown icon key '{Safe(type.IconKey)}'.");
            }
        }

        if (!types.ContainsKey(ReservedContainerTypes.RootId) ||
            !types.ContainsKey(ReservedContainerTypes.UnallocatedId))
        {
            throw new ImportException("The source is missing the reserved Root or Unallocated container type.");
        }
    }

    private static void ValidateItemTypes(
        Dictionary<Guid, ImportedItemType> types,
        IInventoryProfileCatalog? profileCatalog)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

        foreach (ImportedItemType type in types.Values)
        {
            ValidateName(type.Name, NameRules.MaxTypeNameLength, type.Line, "An item type");

            if (!names.Add(type.Name))
            {
                throw Fail(type.Line, $"Item type name '{Safe(type.Name)}' is used more than once.");
            }

            if (!Enum.IsDefined(type.Kind))
            {
                throw Fail(type.Line, "An item type has an unsupported kind.");
            }

            bool knownBuiltIn = BuiltInTypes.IsBuiltInItemType(type.Id);
            if (type.IsBuiltIn && !knownBuiltIn)
            {
                throw Fail(type.Line, $"Unknown built-in item type '{Safe(type.Name)}'.");
            }

            if (!type.IsBuiltIn && knownBuiltIn)
            {
                throw Fail(type.Line, $"Item type '{Safe(type.Name)}' is built in but is not marked as such.");
            }

            if (type.IsBuiltIn)
            {
                // A built-in type maps onto the target's seeded row by id, and
                // content ownership and caps are derived from its kind. A forged
                // kind would let a source reclassify the Attachment type as a
                // Note, so require the catalogue kind. The name may legitimately
                // differ because users can rename a built-in type.
                BuiltInItemType catalogue = BuiltInTypes.ItemTypes
                    .First(builtIn => builtIn.Id == type.Id);

                if (catalogue.Kind != type.Kind)
                {
                    throw Fail(
                        type.Line,
                        $"Built-in item type '{Safe(type.Name)}' has kind '{type.Kind}', but the catalogue " +
                        $"requires '{catalogue.Kind}'.");
                }
            }

            if (type.IconKey is not null && !TypeIconKeys.IsValidStoredOrImportedKey(type.IconKey, profileCatalog))
            {
                throw Fail(
                    type.Line,
                    $"Item type '{Safe(type.Name)}' has an unknown icon key '{Safe(type.IconKey)}'.");
            }

            if (!type.IsBuiltIn && ItemKindRules.IsContent(type.Kind))
            {
                throw Fail(
                    type.Line,
                    $"Item type '{Safe(type.Name)}' uses a reserved content kind that only built-in types may use.");
            }
        }
    }

    private static void ValidateContainerDefinitions(
        Dictionary<Guid, ImportedContainerFieldDefinition> definitions,
        Dictionary<Guid, ImportedContainerType> types)
    {
        Dictionary<Guid, HashSet<string>> namesByType = [];

        foreach (ImportedContainerFieldDefinition definition in definitions.Values)
        {
            ValidateName(definition.Name, NameRules.MaxFieldNameLength, definition.Line, "A container field definition");

            if (!Enum.IsDefined(definition.FieldType))
            {
                throw Fail(definition.Line, "A container field definition has an unsupported field type.");
            }

            if (!types.ContainsKey(definition.ContainerTypeId))
            {
                throw Fail(definition.Line, $"Field '{Safe(definition.Name)}' belongs to a container type that is not in the source.");
            }

            if (ReservedContainerTypes.IsReserved(definition.ContainerTypeId))
            {
                throw Fail(
                    definition.Line,
                    "Field definitions cannot belong to a reserved system container type.");
            }

            ValidateHelpText(definition.HelpText, definition.Line, definition.Name);
            EnsureUniqueFieldName(namesByType, definition.ContainerTypeId, definition.Name, definition.Line);
        }
    }

    private static void ValidateItemDefinitions(
        Dictionary<Guid, ImportedItemFieldDefinition> definitions,
        Dictionary<Guid, ImportedItemType> types)
    {
        Dictionary<Guid, HashSet<string>> namesByType = [];

        foreach (ImportedItemFieldDefinition definition in definitions.Values)
        {
            ValidateName(definition.Name, NameRules.MaxFieldNameLength, definition.Line, "An item field definition");

            if (!Enum.IsDefined(definition.FieldType))
            {
                throw Fail(definition.Line, "An item field definition has an unsupported field type.");
            }

            if (!types.ContainsKey(definition.ItemTypeId))
            {
                throw Fail(definition.Line, $"Field '{Safe(definition.Name)}' belongs to an item type that is not in the source.");
            }

            ValidateHelpText(definition.HelpText, definition.Line, definition.Name);
            EnsureUniqueFieldName(namesByType, definition.ItemTypeId, definition.Name, definition.Line);
        }
    }

    private static void ValidateContainers(
        Dictionary<Guid, ImportedContainer> containers,
        Dictionary<Guid, ImportedContainerType> types)
    {
        if (!containers.TryGetValue(ReservedContainers.RootId, out ImportedContainer? root))
        {
            throw new ImportException("The source has no Root container.");
        }

        if (root.ParentContainerId is not null)
        {
            throw Fail(root.Line, "Root must not have a parent.");
        }

        if (root.ContainerTypeId != ReservedContainerTypes.RootId)
        {
            throw Fail(root.Line, "Root must use the reserved Root container type.");
        }

        if (!containers.TryGetValue(ReservedContainers.UnallocatedId, out ImportedContainer? unallocated))
        {
            throw new ImportException("The source has no Unallocated container.");
        }

        if (unallocated.ParentContainerId != ReservedContainers.RootId)
        {
            throw Fail(unallocated.Line, "Unallocated must be a child of Root.");
        }

        if (unallocated.ContainerTypeId != ReservedContainerTypes.UnallocatedId)
        {
            throw Fail(unallocated.Line, "Unallocated must use the reserved Unallocated container type.");
        }

        List<ImportedContainer> rootChildren = containers.Values
            .Where(container => container.ParentContainerId == ReservedContainers.RootId)
            .ToList();

        bool hasMain = rootChildren.Any(container => container.Id == ReservedContainers.MainId);
        bool hasUnallocated = rootChildren.Any(container => container.Id == ReservedContainers.UnallocatedId);

        if (rootChildren.Count != 2 || !hasMain || !hasUnallocated)
        {
            throw new ImportException(
                "Root must have exactly two children: the main container with the fixed id and Unallocated.");
        }

        foreach (ImportedContainer container in containers.Values)
        {
            ValidateName(container.Name, NameRules.MaxNodeNameLength, container.Line, "A container");

            if (!types.ContainsKey(container.ContainerTypeId))
            {
                throw Fail(
                    container.Line,
                    $"Container '{Safe(container.Name)}' uses a container type that is not in the source.");
            }

            ValidateTimestamp(container.CreatedAt, container.Line, "createdAt");
            ValidateTimestamp(container.UpdatedAt, container.Line, "updatedAt");

            if (container.Id == ReservedContainers.RootId)
            {
                continue;
            }

            if (container.ParentContainerId is null)
            {
                throw Fail(container.Line, $"Container '{Safe(container.Name)}' has no parent.");
            }

            if (container.ParentContainerId == container.Id)
            {
                throw Fail(container.Line, $"Container '{Safe(container.Name)}' is its own parent.");
            }

            if (!containers.ContainsKey(container.ParentContainerId.Value))
            {
                throw Fail(
                    container.Line,
                    $"Container '{Safe(container.Name)}' has a parent that is not in the source.");
            }

            // Root and Unallocated were validated in detail above.
            if (container.Id == ReservedContainers.UnallocatedId)
            {
                continue;
            }

            if (ReservedContainerTypes.IsReserved(container.ContainerTypeId))
            {
                throw Fail(
                    container.Line,
                    "System container types are reserved for Root and Unallocated.");
            }
        }

        HashSet<Guid> reachable = [ReservedContainers.RootId];
        Queue<Guid> pending = new();
        pending.Enqueue(ReservedContainers.RootId);
        ILookup<Guid?, ImportedContainer> childrenByParent = containers.Values.ToLookup(container => container.ParentContainerId);

        while (pending.Count > 0)
        {
            Guid current = pending.Dequeue();

            foreach (ImportedContainer child in childrenByParent[current])
            {
                if (reachable.Add(child.Id))
                {
                    pending.Enqueue(child.Id);
                }
            }
        }

        if (reachable.Count != containers.Count)
        {
            throw new ImportException(
                "Some containers are not reachable from Root; the tree is disconnected or contains a cycle.");
        }
    }

    /// <summary>
    /// Validates note content: each row belongs to an existing Note item and no
    /// Note item carries more than one row. A note row may be absent for a Note
    /// item, which means the note is empty.
    /// </summary>
    private static void ValidateItemNotes(
        List<ImportedItemNote> notes,
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedItemType> itemTypes)
    {
        HashSet<Guid> seenItemIds = [];

        foreach (ImportedItemNote note in notes)
        {
            if (!items.TryGetValue(note.ItemId, out ImportedItem? owner))
            {
                throw Fail(note.Line, "A note points at an item that is not in the source.");
            }

            if (GetKind(owner, itemTypes) != ItemKind.Note)
            {
                throw Fail(note.Line, $"Note content belongs to a non-Note item '{Safe(owner.Name)}'.");
            }

            if (note.Text is not null)
            {
                if (note.Text.Length > ItemContentRules.MaxNotesLength)
                {
                    throw Fail(
                        note.Line,
                        $"Notes on '{Safe(owner.Name)}' must be " +
                        $"{ItemContentRules.MaxNotesLength} characters or fewer.");
                }

                // The writer normalises trailing whitespace; a source that would
                // change under that rule is rejected rather than repaired.
                string? normalized = ItemContentRules.NormalizeNotes(note.Text);

                if (!string.Equals(normalized, note.Text, StringComparison.Ordinal))
                {
                    throw Fail(note.Line, $"Notes on '{Safe(owner.Name)}' are not normalised.");
                }
            }

            if (!seenItemIds.Add(note.ItemId))
            {
                throw Fail(note.Line, $"Note item '{Safe(owner.Name)}' has more than one note row.");
            }
        }
    }

    /// <summary>
    /// Validates checklist entries: unique ids, an existing List-item owner,
    /// required bounded text, a non-negative display order, and the per-item
    /// entry cap. Entries are content, not tree nodes.
    /// </summary>
    private static void ValidateItemListEntries(
        List<ImportedItemListEntry> entries,
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedItemType> itemTypes)
    {
        IndexUnique(entries, entry => entry.Id, entry => entry.Line, "list entry");

        Dictionary<Guid, int> countsByItem = [];
        Dictionary<Guid, HashSet<int>> ordersByItem = [];

        foreach (ImportedItemListEntry entry in entries)
        {
            if (!items.TryGetValue(entry.ItemId, out ImportedItem? owner))
            {
                throw Fail(entry.Line, "A checklist entry points at an item that is not in the source.");
            }

            if (GetKind(owner, itemTypes) != ItemKind.List)
            {
                throw Fail(entry.Line, $"Checklist entries belong to a non-List item '{Safe(owner.Name)}'.");
            }

            if (string.IsNullOrWhiteSpace(entry.Text))
            {
                throw Fail(entry.Line, $"A checklist entry on '{Safe(owner.Name)}' has no text.");
            }

            if (entry.Text.Length > ItemContentRules.MaxListItemTextLength)
            {
                throw Fail(
                    entry.Line,
                    $"A checklist entry on '{Safe(owner.Name)}' must be " +
                    $"{ItemContentRules.MaxListItemTextLength} characters or fewer.");
            }

            if (entry.DisplayOrder < 0)
            {
                throw Fail(entry.Line, "A checklist entry has a negative display order.");
            }

            if (!ordersByItem.TryGetValue(entry.ItemId, out HashSet<int>? orders))
            {
                orders = [];
                ordersByItem[entry.ItemId] = orders;
            }

            if (!orders.Add(entry.DisplayOrder))
            {
                throw Fail(
                    entry.Line,
                    $"List item '{Safe(owner.Name)}' has more than one entry at display order {entry.DisplayOrder}.");
            }

            countsByItem.TryGetValue(entry.ItemId, out int count);
            count++;
            countsByItem[entry.ItemId] = count;

            if (count > ItemContentRules.MaxListEntriesPerListItem)
            {
                throw Fail(
                    entry.Line,
                    $"List item '{Safe(owner.Name)}' has more than " +
                    $"{ItemContentRules.MaxListEntriesPerListItem} checklist entries.");
            }
        }
    }

    /// <summary>
    /// Validates attachment metadata and the decoded content: an existing
    /// Attachment-item owner that is not Root, a display-safe file name, a
    /// bounded length and content type, a lowercase SHA-256, chunks whose total
    /// size and hash match the metadata, and the per-item, per-container, and
    /// cumulative byte budgets. Every Attachment item must carry exactly one
    /// metadata row; an extra row is rejected.
    /// </summary>
    private static void ValidateItemAttachments(
        List<ImportedItemAttachment> attachments,
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedItemType> itemTypes,
        ImportLimits limits)
    {
        IndexUnique(attachments, attachment => attachment.ItemId, attachment => attachment.Line, "item attachment");

        Dictionary<Guid, long> bytesByContainer = [];
        long totalBytes = 0;

        foreach (ImportedItemAttachment attachment in attachments)
        {
            if (!items.TryGetValue(attachment.ItemId, out ImportedItem? owner))
            {
                throw Fail(attachment.Line, "An attachment points at an item that is not in the source.");
            }

            if (GetKind(owner, itemTypes) != ItemKind.Attachment)
            {
                throw Fail(attachment.Line, $"Attachment content belongs to a non-Attachment item '{Safe(owner.Name)}'.");
            }

            if (owner.ContainerId == ReservedContainers.RootId)
            {
                throw Fail(attachment.Line, "Root cannot carry attachments.");
            }

            if (string.IsNullOrWhiteSpace(attachment.FileName))
            {
                throw Fail(
                    attachment.Line,
                    $"An attachment on '{Safe(owner.Name)}' must have a file name.");
            }

            // The name comes from an untrusted file or database and is echoed in
            // every message below, so make it safe for desktop and MCP error
            // text before it is interpolated.
            string displayName = ItemContentRules.FormatForMessage(attachment.FileName);

            // A display label never contains a path. Reject a path here rather
            // than silently reducing it, so a hostile source cannot smuggle a
            // path-looking value into the database.
            if (attachment.FileName.Contains('/') || attachment.FileName.Contains('\\'))
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' is not a plain display file name.");
            }

            if (attachment.FileName.Length > ItemContentRules.MaxAttachmentFileNameLength)
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' has a file name longer than " +
                    $"{ItemContentRules.MaxAttachmentFileNameLength} characters.");
            }

            // The writer normalises as defence in depth, but the source must
            // already hold the exact label it will be stored under. Anything the
            // normaliser would change (invalid characters, a device name, or a
            // missing extension after truncation) is rejected instead of repaired.
            string normalizedFileName =
                ItemContentRules.NormalizeAttachmentFileName(attachment.FileName);

            if (!string.Equals(normalizedFileName, attachment.FileName, StringComparison.Ordinal))
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' is not a plain display file name.");
            }

            if (attachment.ContentType is not null)
            {
                try
                {
                    ItemContentRules.NormalizeContentType(attachment.ContentType);
                }
                catch (InventoryRuleException exception)
                {
                    throw Fail(
                        attachment.Line,
                        $"Attachment '{displayName}' has an invalid content type: {exception.Message}");
                }
            }

            if (attachment.Length <= 0 ||
                attachment.Length > ItemContentRules.MaxAttachmentBytes)
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' must be between 1 and " +
                    $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytes)}.");
            }

            if (!ItemContentRules.IsSha256Hex(attachment.Sha256))
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' needs a lowercase 64-character SHA-256.");
            }

            if (attachment.Content is not byte[] content)
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' has no content chunks.");
            }

            if (content.LongLength != attachment.Length)
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' has {content.LongLength} bytes but declares " +
                    $"{attachment.Length}.");
            }

            if (!string.Equals(
                    ItemContentRules.ComputeSha256(content),
                    attachment.Sha256,
                    StringComparison.Ordinal))
            {
                throw Fail(
                    attachment.Line,
                    $"Attachment '{displayName}' does not match its SHA-256.");
            }

            bytesByContainer.TryGetValue(owner.ContainerId, out long containerBytes);
            containerBytes += attachment.Length;
            bytesByContainer[owner.ContainerId] = containerBytes;

            if (containerBytes > ItemContentRules.MaxAttachmentBytesPerContainer)
            {
                throw Fail(
                    attachment.Line,
                    $"Container '{Safe(owner.Name)}' has more than " +
                    $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                    "of attachments.");
            }

            totalBytes += attachment.Length;

            if (totalBytes > Math.Min(limits.MaxAttachmentBytes, ItemContentRules.MaxAttachmentBytesPerDatabase))
            {
                throw new ImportException(
                    $"The source contains more than {limits.AttachmentBudgetText} of attachments, " +
                    "which exceeds the import limit.");
            }
        }

        ValidateContentItemCounts(items, itemTypes);
        ValidateEveryAttachmentItemHasContent(items, itemTypes, attachments);
    }

    /// <summary>
    /// Bounds how many content leaves one container may hold directly. The caps
    /// live in <see cref="ItemContentRules"/> so the schema, the services, the
    /// JSON Lines format, and the UI cannot drift apart.
    /// </summary>
    private static void ValidateContentItemCounts(
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedItemType> itemTypes)
    {
        Dictionary<(Guid ContainerId, ItemKind Kind), int> counts = [];

        foreach (ImportedItem item in items.Values)
        {
            ItemKind kind = GetKind(item, itemTypes);

            if (!ItemKindRules.IsContent(kind))
            {
                continue;
            }

            counts.TryGetValue((item.ContainerId, kind), out int count);
            count++;
            counts[(item.ContainerId, kind)] = count;

            int cap = kind switch
            {
                ItemKind.Note => ItemContentRules.MaxNoteItemsPerContainer,
                ItemKind.List => ItemContentRules.MaxListItemsPerContainer,
                _ => ItemContentRules.MaxAttachmentsPerContainer,
            };

            if (count > cap)
            {
                throw Fail(
                    item.Line,
                    $"Container '{item.ContainerId}' has more than {cap} " +
                    $"{kind} items directly.");
            }
        }
    }

    /// <summary>
    /// An Attachment item without a metadata row would render as a file with no
    /// bytes. Reject it rather than importing a broken leaf.
    /// </summary>
    private static void ValidateEveryAttachmentItemHasContent(
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedItemType> itemTypes,
        List<ImportedItemAttachment> attachments)
    {
        HashSet<Guid> attachmentItemIds = attachments.Select(attachment => attachment.ItemId).ToHashSet();

        foreach (ImportedItem item in items.Values)
        {
            if (GetKind(item, itemTypes) == ItemKind.Attachment && !attachmentItemIds.Contains(item.Id))
            {
                throw Fail(item.Line, $"Attachment item '{Safe(item.Name)}' has no attachment content.");
            }
        }
    }

    private static void ValidateItems(
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedContainer> containers,
        Dictionary<Guid, ImportedItemType> itemTypes)
    {
        foreach (ImportedItem item in items.Values)
        {
            ValidateName(item.Name, NameRules.MaxNodeNameLength, item.Line, "An item");

            if (!itemTypes.TryGetValue(item.ItemTypeId, out ImportedItemType? itemType))
            {
                throw Fail(item.Line, $"Item '{Safe(item.Name)}' uses an item type that is not in the source.");
            }

            if (!containers.ContainsKey(item.ContainerId))
            {
                throw Fail(item.Line, $"Item '{Safe(item.Name)}' has a container that is not in the source.");
            }

            if (item.ContainerId == ReservedContainers.RootId)
            {
                throw Fail(item.Line, $"Item '{Safe(item.Name)}' cannot be stored directly in Root.");
            }

            if (!NumericRules.IsPlausibleQuantity(item.Quantity))
            {
                throw Fail(
                    item.Line,
                    $"Item '{Safe(item.Name)}' has a quantity outside the allowed range of zero to {NumericRules.MaxQuantity:0}.");
            }

            if (!NumericRules.IsPlausibleQuantity(item.MinimumQuantity))
            {
                throw Fail(
                    item.Line,
                    $"Item '{Safe(item.Name)}' has a minimum quantity outside the allowed range of zero to {NumericRules.MaxQuantity:0}.");
            }

            if (item.MinimumQuantity != 0 &&
                ItemKindRules.IsContent(itemType.Kind))
            {
                throw Fail(
                    item.Line,
                    $"Item '{Safe(item.Name)}' is a content item and cannot have a minimum quantity.");
            }

            ValidateTimestamp(item.CreatedAt, item.Line, "createdAt");
            ValidateTimestamp(item.UpdatedAt, item.Line, "updatedAt");
            ValidateDate(item.ExpiryDate, item.Line, "expiryDate");
            ValidateDate(item.MaintenanceDate, item.Line, "maintenanceDate");
        }
    }

    private static void ValidateContainerFieldValues(
        List<ImportedContainerFieldValue> values,
        Dictionary<Guid, ImportedContainer> containers,
        Dictionary<Guid, ImportedContainerFieldDefinition> definitions,
        ImportLimits limits)
    {
        IndexUnique(values, value => value.Id, value => value.Line, "container field value");
        Dictionary<(Guid OwnerId, Guid DefinitionId), ImportedContainerFieldValue> byOwner = [];

        foreach (ImportedContainerFieldValue value in values)
        {
            if (!containers.TryGetValue(value.ContainerId, out ImportedContainer? owner))
            {
                throw Fail(value.Line, "A container field value points at a container that is not in the source.");
            }

            if (value.ContainerId == ReservedContainers.RootId ||
                value.ContainerId == ReservedContainers.UnallocatedId)
            {
                throw Fail(value.Line, "Root and Unallocated cannot hold field values.");
            }

            if (!definitions.TryGetValue(value.FieldDefinitionId, out ImportedContainerFieldDefinition? definition))
            {
                throw Fail(value.Line, "A container field value points at a field definition that is not in the source.");
            }

            if (definition.ContainerTypeId != owner.ContainerTypeId)
            {
                throw Fail(
                    value.Line,
                    $"Field '{Safe(definition.Name)}' does not belong to the type of container '{Safe(owner.Name)}'.");
            }

            ValidateValueShape(
                definition.FieldType,
                definition.Name,
                value.NumberValue,
                value.TextValue,
                value.Line,
                limits);

            if (!byOwner.TryAdd((value.ContainerId, value.FieldDefinitionId), value))
            {
                throw Fail(value.Line, $"Container '{Safe(owner.Name)}' has more than one value for field '{Safe(definition.Name)}'.");
            }
        }

        ILookup<Guid, ImportedContainerFieldDefinition> requiredDefinitions = definitions.Values
            .Where(definition => definition.IsRequired)
            .ToLookup(definition => definition.ContainerTypeId);

        foreach (ImportedContainer container in containers.Values)
        {
            foreach (ImportedContainerFieldDefinition definition in requiredDefinitions[container.ContainerTypeId])
            {
                if (!byOwner.TryGetValue((container.Id, definition.Id), out ImportedContainerFieldValue? value) ||
                    IsEffectivelyEmpty(definition.FieldType, value))
                {
                    throw Fail(
                        container.Line,
                        $"Container '{Safe(container.Name)}' is missing required field '{Safe(definition.Name)}'.");
                }
            }
        }
    }

    private static void ValidateItemFieldValues(
        List<ImportedItemFieldValue> values,
        Dictionary<Guid, ImportedItem> items,
        Dictionary<Guid, ImportedItemFieldDefinition> definitions,
        ImportLimits limits)
    {
        IndexUnique(values, value => value.Id, value => value.Line, "item field value");
        Dictionary<(Guid OwnerId, Guid DefinitionId), ImportedItemFieldValue> byOwner = [];

        foreach (ImportedItemFieldValue value in values)
        {
            if (!items.TryGetValue(value.ItemId, out ImportedItem? owner))
            {
                throw Fail(value.Line, "An item field value points at an item that is not in the source.");
            }

            if (!definitions.TryGetValue(value.FieldDefinitionId, out ImportedItemFieldDefinition? definition))
            {
                throw Fail(value.Line, "An item field value points at a field definition that is not in the source.");
            }

            if (definition.ItemTypeId != owner.ItemTypeId)
            {
                throw Fail(
                    value.Line,
                    $"Field '{Safe(definition.Name)}' does not belong to the type of item '{Safe(owner.Name)}'.");
            }

            ValidateValueShape(
                definition.FieldType,
                definition.Name,
                value.NumberValue,
                value.TextValue,
                value.Line,
                limits);

            if (!byOwner.TryAdd((value.ItemId, value.FieldDefinitionId), value))
            {
                throw Fail(value.Line, $"Item '{Safe(owner.Name)}' has more than one value for field '{Safe(definition.Name)}'.");
            }
        }

        ILookup<Guid, ImportedItemFieldDefinition> requiredDefinitions = definitions.Values
            .Where(definition => definition.IsRequired)
            .ToLookup(definition => definition.ItemTypeId);

        foreach (ImportedItem item in items.Values)
        {
            foreach (ImportedItemFieldDefinition definition in requiredDefinitions[item.ItemTypeId])
            {
                if (!byOwner.TryGetValue((item.Id, definition.Id), out ImportedItemFieldValue? value) ||
                    IsEffectivelyEmpty(definition.FieldType, value))
                {
                    throw Fail(
                        item.Line,
                        $"Item '{Safe(item.Name)}' is missing required field '{Safe(definition.Name)}'.");
                }
            }
        }
    }

    private static bool IsEffectivelyEmpty(FieldType fieldType, ImportedContainerFieldValue value) =>
        fieldType != FieldType.Number && string.IsNullOrWhiteSpace(value.TextValue);

    private static bool IsEffectivelyEmpty(FieldType fieldType, ImportedItemFieldValue value) =>
        fieldType != FieldType.Number && string.IsNullOrWhiteSpace(value.TextValue);

    private static void ValidateValueShape(
        FieldType fieldType,
        string fieldName,
        double? numberValue,
        string? textValue,
        int line,
        ImportLimits limits)
    {
        if (fieldType == FieldType.Number)
        {
            if (numberValue is null || textValue is not null)
            {
                throw Fail(line, $"Field '{Safe(fieldName)}' expects a number.");
            }

            if (!NumericRules.IsPlausibleNumber(numberValue.Value))
            {
                throw Fail(
                    line,
                    $"Field '{Safe(fieldName)}' must be a finite number between " +
                    $"-{NumericRules.MaxMagnitude:0} and {NumericRules.MaxMagnitude:0}.");
            }

            return;
        }

        if (textValue is null || numberValue is not null)
        {
            throw Fail(line, $"Field '{Safe(fieldName)}' expects text.");
        }

        int maxLength = fieldType == FieldType.String
            ? limits.MaxStringValueLength
            : limits.MaxTextValueLength;

        if (textValue.Length > maxLength)
        {
            throw Fail(line, $"Field '{Safe(fieldName)}' must be {maxLength} characters or fewer.");
        }
    }

    private static void ValidateName(string? name, int maxLength, int line, string label)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw Fail(line, $"{label} has no name.");
        }

        // A name from an untrusted file must never carry control or format
        // characters into an error message (terminal escape sequences) or into a
        // stored row. Reject it at the boundary without echoing the raw value.
        if (name.EnumerateRunes().Any(rune =>
                Rune.IsControl(rune) ||
                Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format))
        {
            throw Fail(line, $"{label} name contains control or format characters.");
        }

        if (name.Length > maxLength)
        {
            throw Fail(line, $"{label} name is longer than {maxLength} characters.");
        }
    }

    private static string Safe(string? value) => ItemContentRules.FormatForMessage(value);

    private static void ValidateHelpText(string? helpText, int line, string fieldName)
    {
        if (helpText is not null && helpText.Length > NameRules.MaxHelpTextLength)
        {
            throw Fail(
                line,
                $"Help text for '{Safe(fieldName)}' must be {NameRules.MaxHelpTextLength} characters or fewer.");
        }
    }

    private static void ValidateTimestamp(DateTimeOffset value, int line, string member)
    {
        if (!TemporalRules.IsPlausibleTimestamp(value))
        {
            throw Fail(
                line,
                $"The {member} timestamp is outside the plausible range of 1900 to 2200.");
        }
    }

    private static void ValidateDate(DateOnly? value, int line, string member)
    {
        if (value is DateOnly date && !TemporalRules.IsPlausibleDate(date))
        {
            throw Fail(line, $"The {member} date is outside the plausible range of 1900 to 2200.");
        }
    }

    private static void EnsureUniqueFieldName(
        Dictionary<Guid, HashSet<string>> namesByType,
        Guid typeId,
        string name,
        int line)
    {
        if (!namesByType.TryGetValue(typeId, out HashSet<string>? names))
        {
            names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            namesByType[typeId] = names;
        }

        if (!names.Add(name))
        {
            throw Fail(line, $"Field name '{Safe(name)}' is used more than once by its type.");
        }
    }

    /// <summary>
    /// Resolves the kind of an item from its type. Every item's type is already
    /// validated to exist in the source before this is called.
    /// </summary>
    private static ItemKind GetKind(ImportedItem item, Dictionary<Guid, ImportedItemType> itemTypes) =>
        itemTypes[item.ItemTypeId].Kind;

    private static Dictionary<Guid, T> IndexUnique<T>(
        IEnumerable<T> records,
        Func<T, Guid> idSelector,
        Func<T, int> lineSelector,
        string label)
    {
        Dictionary<Guid, T> result = [];

        foreach (T record in records)
        {
            Guid id = idSelector(record);
            if (id == Guid.Empty)
            {
                throw Fail(lineSelector(record), $"A {label} has no id.");
            }

            if (!result.TryAdd(id, record))
            {
                throw Fail(lineSelector(record), $"Duplicate {label} id '{id}'.");
            }
        }

        return result;
    }

    private static ImportException Fail(int line, string message) =>
        line > 0 ? new ImportException(message, line) : new ImportException(message);
}
