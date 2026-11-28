using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Writes a validated import source into the target database.
/// </summary>
/// <remarks>
/// The source's Root acts as a wrapper. Its main container and the contents of
/// its Unallocated node are attached under the target's Unallocated. An empty
/// target keeps user-created ids; a populated target remaps them so imported
/// rows never overwrite existing ones. Reserved and built-in records always map
/// onto the target's seeded records.
/// </remarks>
internal sealed class ImportWriter
{
    private readonly InventoryDbContext _context;
    private readonly IInventoryProfileCatalog _profileCatalog;

    public ImportWriter(
        InventoryDbContext context,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _context = context;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    public async Task<ImportResult> WriteAsync(ImportDocument document, CancellationToken cancellationToken)
    {
        TargetState target = await TargetState.LoadAsync(_context, _profileCatalog, cancellationToken);
        bool preserveIds = !target.HasUserData;

        Dictionary<Guid, Guid> containerTypeMap = MapContainerTypes(document, target, preserveIds);
        Dictionary<Guid, Guid> itemTypeMap = MapItemTypes(document, target, preserveIds);
        Dictionary<Guid, Guid> containerDefinitionMap = MapContainerDefinitions(
            document,
            target,
            containerTypeMap,
            preserveIds);
        Dictionary<Guid, Guid> itemDefinitionMap = MapItemDefinitions(
            document,
            target,
            itemTypeMap,
            preserveIds);
        Dictionary<Guid, Guid> containerMap = MapContainers(document, target, preserveIds);
        Dictionary<Guid, Guid> itemMap = MapItems(document, target, preserveIds);

        Dictionary<Guid, FieldType> effectiveContainerFieldTypes = BuildEffectiveFieldTypes(
            target.ContainerDefinitionTypes,
            document.ContainerFieldDefinitions.Select(definition => (definition.Id, definition.FieldType)),
            containerDefinitionMap);
        Dictionary<Guid, FieldType> effectiveItemFieldTypes = BuildEffectiveFieldTypes(
            target.ItemDefinitionTypes,
            document.ItemFieldDefinitions.Select(definition => (definition.Id, definition.FieldType)),
            itemDefinitionMap);

        Dictionary<Guid, HashSet<Guid>> requiredContainerDefinitions = BuildEffectiveRequiredDefinitions(
            target.ContainerDefinitionOwners,
            target.ContainerDefinitionRequired,
            document.ContainerFieldDefinitions.Select(definition =>
                (definition.Id, definition.ContainerTypeId, definition.IsRequired)),
            containerTypeMap,
            containerDefinitionMap);
        Dictionary<Guid, HashSet<Guid>> requiredItemDefinitions = BuildEffectiveRequiredDefinitions(
            target.ItemDefinitionOwners,
            target.ItemDefinitionRequired,
            document.ItemFieldDefinitions.Select(definition =>
                (definition.Id, definition.ItemTypeId, definition.IsRequired)),
            itemTypeMap,
            itemDefinitionMap);

        Dictionary<Guid, string> effectiveContainerFieldNames = BuildEffectiveFieldNames(
            target.ContainerDefinitionNamesById,
            document.ContainerFieldDefinitions.Select(definition => (definition.Id, definition.Name)),
            containerDefinitionMap);
        Dictionary<Guid, string> effectiveItemFieldNames = BuildEffectiveFieldNames(
            target.ItemDefinitionNamesById,
            document.ItemFieldDefinitions.Select(definition => (definition.Id, definition.Name)),
            itemDefinitionMap);

        ValidateRequiredContainerValues(
            document,
            containerTypeMap,
            containerDefinitionMap,
            effectiveContainerFieldTypes,
            requiredContainerDefinitions,
            effectiveContainerFieldNames);
        ValidateRequiredItemValues(
            document,
            itemTypeMap,
            itemDefinitionMap,
            effectiveItemFieldTypes,
            requiredItemDefinitions,
            effectiveItemFieldNames);

        await PreserveBuiltInTypeIconsAsync(document, cancellationToken);

        int containerTypesAdded = AddContainerTypes(document, containerTypeMap, target);
        int itemTypesAdded = AddItemTypes(document, itemTypeMap, target);
        await _context.SaveChangesAsync(cancellationToken);

        int definitionsAdded =
            AddContainerFieldDefinitions(document, containerDefinitionMap, containerTypeMap, target) +
            AddItemFieldDefinitions(document, itemDefinitionMap, itemTypeMap, target);
        await _context.SaveChangesAsync(cancellationToken);

        int containersAdded = AddContainers(document, containerMap, containerTypeMap);
        await _context.SaveChangesAsync(cancellationToken);

        await EnsureContentBudgetsFitAsync(document, containerMap, itemMap, target.ContainerIds, cancellationToken);

        int itemsAdded = AddItems(document, containerMap, itemMap, itemTypeMap);
        await _context.SaveChangesAsync(cancellationToken);

        (int containerValuesAdded, int itemValuesAdded) = AddFieldValues(
            document,
            containerMap,
            itemMap,
            containerDefinitionMap,
            itemDefinitionMap,
            effectiveContainerFieldTypes,
            effectiveItemFieldTypes);

        await _context.SaveChangesAsync(cancellationToken);

        AddItemNotes(document, itemMap);
        await _context.SaveChangesAsync(cancellationToken);

        await AddItemListEntriesAsync(document, itemMap, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);

        AddItemAttachments(document, itemMap);
        await _context.SaveChangesAsync(cancellationToken);

        return new ImportResult(
            ContainerTypes: containerTypesAdded,
            ItemTypes: itemTypesAdded,
            FieldDefinitions: definitionsAdded,
            Containers: containersAdded,
            Items: itemsAdded,
            FieldValues: containerValuesAdded + itemValuesAdded);
    }

    private static Dictionary<Guid, Guid> MapContainerTypes(
        ImportDocument document,
        TargetState target,
        bool preserveIds)
    {
        Dictionary<Guid, Guid> map = [];

        foreach (ImportedContainerType type in document.ContainerTypes)
        {
            if (type.IsBuiltIn)
            {
                if (!target.ContainerTypeIds.Contains(type.Id))
                {
                    throw new ImportException(
                        $"The target database is missing the built-in container type '{type.Name}'.");
                }

                map[type.Id] = type.Id;
            }
            else if (target.ContainerTypesById.TryGetValue(type.Id, out TargetContainerTypeInfo existing) &&
                     !existing.IsBuiltIn &&
                     string.Equals(existing.Name, type.Name, StringComparison.OrdinalIgnoreCase))
            {
                // Shared non-built-in type (e.g. seeded from the same external
                // profile on both databases): reuse the existing row instead of
                // remapping to a fresh id that would collide on the unique name.
                map[type.Id] = type.Id;
            }
            else
            {
                map[type.Id] = preserveIds && !target.ContainerTypeIds.Contains(type.Id)
                    ? type.Id
                    : Guid.NewGuid();
            }
        }

        return map;
    }

    private static Dictionary<Guid, Guid> MapItemTypes(
        ImportDocument document,
        TargetState target,
        bool preserveIds)
    {
        Dictionary<Guid, Guid> map = [];

        foreach (ImportedItemType type in document.ItemTypes)
        {
            if (type.IsBuiltIn)
            {
                // Defence in depth: the validator already checks this, but the
                // writer is the last place a forged kind could change content
                // ownership or caps.
                BuiltInItemType? catalogue = BuiltInTypes.ItemTypes
                    .FirstOrDefault(builtIn => builtIn.Id == type.Id);

                if (catalogue is null || catalogue.Kind != type.Kind)
                {
                    throw new ImportException(
                        $"The source declares the built-in item type '{type.Name}' with kind " +
                        $"'{type.Kind}', but the catalogue requires '{catalogue?.Kind}'.",
                        type.Line);
                }

                if (!target.ItemTypeIds.Contains(type.Id))
                {
                    throw new ImportException(
                        $"The target database is missing the built-in item type '{type.Name}'.");
                }

                map[type.Id] = type.Id;
            }
            else if (target.ItemTypesById.TryGetValue(type.Id, out TargetItemTypeInfo existing) &&
                     !existing.IsBuiltIn &&
                     existing.Kind == type.Kind &&
                     string.Equals(existing.Name, type.Name, StringComparison.OrdinalIgnoreCase))
            {
                // Shared non-built-in type (e.g. seeded from the same external
                // profile on both databases): reuse the existing row instead of
                // remapping to a fresh id that would collide on the unique name.
                map[type.Id] = type.Id;
            }
            else
            {
                map[type.Id] = preserveIds && !target.ItemTypeIds.Contains(type.Id)
                    ? type.Id
                    : Guid.NewGuid();
            }
        }

        return map;
    }

    private static Dictionary<Guid, Guid> MapContainerDefinitions(
        ImportDocument document,
        TargetState target,
        Dictionary<Guid, Guid> containerTypeMap,
        bool preserveIds)
    {
        Dictionary<Guid, Guid> map = [];
        HashSet<Guid> usedTargetIds = [];

        foreach (ImportedContainerFieldDefinition definition in document.ContainerFieldDefinitions)
        {
            Guid mappedTypeId = containerTypeMap[definition.ContainerTypeId];

            if (target.ContainerDefinitionOwners.TryGetValue(definition.Id, out Guid existingOwner) &&
                existingOwner == mappedTypeId)
            {
                EnsureSameFieldType(
                    definition.Name,
                    definition.FieldType,
                    target.ContainerDefinitionTypes[definition.Id],
                    definition.Line);

                AddDefinitionMapping(map, usedTargetIds, definition.Id, definition.Id, definition.Line);
                continue;
            }

            if (target.ContainerDefinitionNames.TryGetValue(mappedTypeId, out Dictionary<string, Guid>? names) &&
                names.TryGetValue(definition.Name, out Guid existingId))
            {
                // The target already has a field with this name. Reuse it when
                // the types agree so the (type, name) unique index is not
                // violated; otherwise the source cannot be imported safely.
                EnsureSameFieldType(
                    definition.Name,
                    definition.FieldType,
                    target.ContainerDefinitionTypes[existingId],
                    definition.Line);

                AddDefinitionMapping(map, usedTargetIds, definition.Id, existingId, definition.Line);
                continue;
            }

            Guid mappedId = preserveIds && !target.ContainerDefinitionOwners.ContainsKey(definition.Id)
                ? definition.Id
                : Guid.NewGuid();

            AddDefinitionMapping(map, usedTargetIds, definition.Id, mappedId, definition.Line);
        }

        return map;
    }

    private static Dictionary<Guid, Guid> MapItemDefinitions(
        ImportDocument document,
        TargetState target,
        Dictionary<Guid, Guid> itemTypeMap,
        bool preserveIds)
    {
        Dictionary<Guid, Guid> map = [];
        HashSet<Guid> usedTargetIds = [];

        foreach (ImportedItemFieldDefinition definition in document.ItemFieldDefinitions)
        {
            Guid mappedTypeId = itemTypeMap[definition.ItemTypeId];

            if (target.ItemDefinitionOwners.TryGetValue(definition.Id, out Guid existingOwner) &&
                existingOwner == mappedTypeId)
            {
                EnsureSameFieldType(
                    definition.Name,
                    definition.FieldType,
                    target.ItemDefinitionTypes[definition.Id],
                    definition.Line);

                AddDefinitionMapping(map, usedTargetIds, definition.Id, definition.Id, definition.Line);
                continue;
            }

            if (target.ItemDefinitionNames.TryGetValue(mappedTypeId, out Dictionary<string, Guid>? names) &&
                names.TryGetValue(definition.Name, out Guid existingId))
            {
                EnsureSameFieldType(
                    definition.Name,
                    definition.FieldType,
                    target.ItemDefinitionTypes[existingId],
                    definition.Line);

                AddDefinitionMapping(map, usedTargetIds, definition.Id, existingId, definition.Line);
                continue;
            }

            Guid mappedId = preserveIds && !target.ItemDefinitionOwners.ContainsKey(definition.Id)
                ? definition.Id
                : Guid.NewGuid();

            AddDefinitionMapping(map, usedTargetIds, definition.Id, mappedId, definition.Line);
        }

        return map;
    }

    private static void EnsureSameFieldType(
        string fieldName,
        FieldType sourceType,
        FieldType targetType,
        int line)
    {
        if (sourceType == targetType)
        {
            return;
        }

        throw new ImportException(
            $"Field '{fieldName}' already exists in the target type with a different field type. " +
            "Rename or remove it before importing.",
            line);
    }

    private static void AddDefinitionMapping(
        Dictionary<Guid, Guid> map,
        HashSet<Guid> usedTargetIds,
        Guid sourceId,
        Guid targetId,
        int line)
    {
        if (!usedTargetIds.Add(targetId))
        {
            throw new ImportException(
                "Two source fields map to the same field in the target database. " +
                "Rename one of them before importing.",
                line);
        }

        map[sourceId] = targetId;
    }

    private static Dictionary<Guid, Guid> MapContainers(
        ImportDocument document,
        TargetState target,
        bool preserveIds)
    {
        Dictionary<Guid, Guid> map = [];

        foreach (ImportedContainer container in document.Containers)
        {
            if (container.Id == ReservedContainers.RootId)
            {
                map[container.Id] = ReservedContainers.RootId;
                continue;
            }

            if (container.Id == ReservedContainers.UnallocatedId)
            {
                map[container.Id] = ReservedContainers.UnallocatedId;
                continue;
            }

            if (container.ParentContainerId == ReservedContainers.RootId)
            {
                // The source's main container becomes ordinary content with a
                // new id, attached under the target's Unallocated.
                map[container.Id] = Guid.NewGuid();
                continue;
            }

            map[container.Id] = preserveIds && !target.ContainerIds.Contains(container.Id)
                ? container.Id
                : Guid.NewGuid();
        }

        return map;
    }

    private static Dictionary<Guid, Guid> MapItems(
        ImportDocument document,
        TargetState target,
        bool preserveIds)
    {
        Dictionary<Guid, Guid> map = [];

        foreach (ImportedItem item in document.Items)
        {
            map[item.Id] = preserveIds && !target.ItemIds.Contains(item.Id)
                ? item.Id
                : Guid.NewGuid();
        }

        return map;
    }

    private static Dictionary<Guid, HashSet<Guid>> BuildEffectiveRequiredDefinitions(
        IReadOnlyDictionary<Guid, Guid> targetOwners,
        IReadOnlyDictionary<Guid, bool> targetRequired,
        IEnumerable<(Guid Id, Guid TypeId, bool IsRequired)> sourceDefinitions,
        Dictionary<Guid, Guid> typeMap,
        Dictionary<Guid, Guid> definitionMap)
    {
        Dictionary<Guid, HashSet<Guid>> requiredByType = [];

        foreach ((Guid definitionId, bool isRequired) in targetRequired)
        {
            if (!isRequired || !targetOwners.TryGetValue(definitionId, out Guid typeId))
            {
                continue;
            }

            GetRequiredSet(requiredByType, typeId).Add(definitionId);
        }

        foreach ((Guid id, Guid typeId, bool isRequired) in sourceDefinitions)
        {
            if (!isRequired)
            {
                continue;
            }

            Guid mappedTypeId = typeMap[typeId];
            Guid mappedDefinitionId = definitionMap[id];
            GetRequiredSet(requiredByType, mappedTypeId).Add(mappedDefinitionId);
        }

        return requiredByType;
    }

    private static HashSet<Guid> GetRequiredSet(
        Dictionary<Guid, HashSet<Guid>> requiredByType,
        Guid typeId)
    {
        if (!requiredByType.TryGetValue(typeId, out HashSet<Guid>? required))
        {
            required = [];
            requiredByType[typeId] = required;
        }

        return required;
    }

    private static Dictionary<Guid, string> BuildEffectiveFieldNames(
        IReadOnlyDictionary<Guid, string> targetNames,
        IEnumerable<(Guid Id, string Name)> sourceDefinitions,
        Dictionary<Guid, Guid> definitionMap)
    {
        Dictionary<Guid, string> names = new(targetNames);

        foreach ((Guid id, string name) in sourceDefinitions)
        {
            Guid mappedId = definitionMap[id];

            // A target definition keeps its local display name when reused.
            if (!names.ContainsKey(mappedId))
            {
                names[mappedId] = name;
            }
        }

        return names;
    }

    private static void ValidateRequiredContainerValues(
        ImportDocument document,
        Dictionary<Guid, Guid> containerTypeMap,
        Dictionary<Guid, Guid> definitionMap,
        IReadOnlyDictionary<Guid, FieldType> fieldTypes,
        IReadOnlyDictionary<Guid, HashSet<Guid>> requiredByType,
        IReadOnlyDictionary<Guid, string> fieldNames)
    {
        Dictionary<(Guid OwnerId, Guid DefinitionId), ImportedContainerFieldValue> values = [];

        foreach (ImportedContainerFieldValue value in document.ContainerFieldValues)
        {
            values[(value.ContainerId, definitionMap[value.FieldDefinitionId])] = value;
        }

        foreach (ImportedContainer container in document.Containers)
        {
            if (container.Id == ReservedContainers.RootId ||
                container.Id == ReservedContainers.UnallocatedId)
            {
                continue;
            }

            Guid typeId = containerTypeMap[container.ContainerTypeId];

            if (!requiredByType.TryGetValue(typeId, out HashSet<Guid>? required))
            {
                continue;
            }

            foreach (Guid definitionId in required)
            {
                bool hasValue =
                    values.TryGetValue((container.Id, definitionId), out ImportedContainerFieldValue? value) &&
                    HasNonEmptyValue(fieldTypes[definitionId], value.NumberValue, value.TextValue);

                if (!hasValue)
                {
                    throw MissingRequiredField(
                        "container",
                        container.Name,
                        container.Line,
                        fieldNames,
                        definitionId);
                }
            }
        }
    }

    private static void ValidateRequiredItemValues(
        ImportDocument document,
        Dictionary<Guid, Guid> itemTypeMap,
        Dictionary<Guid, Guid> definitionMap,
        IReadOnlyDictionary<Guid, FieldType> fieldTypes,
        IReadOnlyDictionary<Guid, HashSet<Guid>> requiredByType,
        IReadOnlyDictionary<Guid, string> fieldNames)
    {
        Dictionary<(Guid OwnerId, Guid DefinitionId), ImportedItemFieldValue> values = [];

        foreach (ImportedItemFieldValue value in document.ItemFieldValues)
        {
            values[(value.ItemId, definitionMap[value.FieldDefinitionId])] = value;
        }

        foreach (ImportedItem item in document.Items)
        {
            Guid typeId = itemTypeMap[item.ItemTypeId];

            if (!requiredByType.TryGetValue(typeId, out HashSet<Guid>? required))
            {
                continue;
            }

            foreach (Guid definitionId in required)
            {
                bool hasValue =
                    values.TryGetValue((item.Id, definitionId), out ImportedItemFieldValue? value) &&
                    HasNonEmptyValue(fieldTypes[definitionId], value.NumberValue, value.TextValue);

                if (!hasValue)
                {
                    throw MissingRequiredField(
                        "item",
                        item.Name,
                        item.Line,
                        fieldNames,
                        definitionId);
                }
            }
        }
    }

    private static bool HasNonEmptyValue(FieldType fieldType, double? numberValue, string? textValue) =>
        fieldType == FieldType.Number
            ? numberValue is not null
            : !string.IsNullOrWhiteSpace(textValue);

    private static ImportException MissingRequiredField(
        string ownerKind,
        string ownerName,
        int line,
        IReadOnlyDictionary<Guid, string> fieldNames,
        Guid definitionId)
    {
        string fieldName = fieldNames.TryGetValue(definitionId, out string? name)
            ? name
            : "required field";

        return new ImportException(
            $"A {ownerKind} named '{ownerName}' is missing a value for the target's required field '{fieldName}'.",
            line);
    }

    private static Dictionary<Guid, FieldType> BuildEffectiveFieldTypes(
        IReadOnlyDictionary<Guid, FieldType> targetTypes,
        IEnumerable<(Guid Id, FieldType FieldType)> sourceDefinitions,
        Dictionary<Guid, Guid> definitionMap)
    {
        Dictionary<Guid, FieldType> effective = new(targetTypes);

        foreach ((Guid id, FieldType fieldType) in sourceDefinitions)
        {
            Guid mappedId = definitionMap[id];
            if (!effective.ContainsKey(mappedId))
            {
                effective[mappedId] = fieldType;
            }
        }

        return effective;
    }

    private async Task PreserveBuiltInTypeIconsAsync(
        ImportDocument document,
        CancellationToken cancellationToken)
    {
        // Built-in records map onto the target's seeded rows, so never replace
        // a local override. A source icon may fill a target that has none.
        Dictionary<Guid, ImportedContainerType> sourceContainerTypes = document.ContainerTypes
            .Where(type => type.IsBuiltIn)
            .ToDictionary(type => type.Id);
        Dictionary<Guid, ImportedItemType> sourceItemTypes = document.ItemTypes
            .Where(type => type.IsBuiltIn)
            .ToDictionary(type => type.Id);

        List<ContainerType> targetContainerTypes = await _context.ContainerTypes
            .Where(type => type.IsBuiltIn)
            .ToListAsync(cancellationToken);
        List<ItemType> targetItemTypes = await _context.ItemTypes
            .Where(type => type.IsBuiltIn)
            .ToListAsync(cancellationToken);

        foreach (ContainerType targetType in targetContainerTypes)
        {
            if (targetType.IconKey is null &&
                sourceContainerTypes.TryGetValue(targetType.Id, out ImportedContainerType? sourceType) &&
                TypeIconKeys.IsValidStoredOrImportedKey(sourceType.IconKey, _profileCatalog))
            {
                targetType.IconKey = sourceType.IconKey;
            }
        }

        foreach (ItemType targetType in targetItemTypes)
        {
            if (targetType.IconKey is null &&
                sourceItemTypes.TryGetValue(targetType.Id, out ImportedItemType? sourceType) &&
                TypeIconKeys.IsValidStoredOrImportedKey(sourceType.IconKey, _profileCatalog))
            {
                targetType.IconKey = sourceType.IconKey;
            }
        }
    }

    private int AddContainerTypes(
        ImportDocument document,
        Dictionary<Guid, Guid> containerTypeMap,
        TargetState target)
    {
        int added = 0;

        foreach (ImportedContainerType type in document.ContainerTypes)
        {
            if (type.IsBuiltIn)
            {
                continue;
            }

            Guid mappedId = containerTypeMap[type.Id];
            if (target.ContainerTypeIds.Contains(mappedId))
            {
                continue;
            }

            if (!target.ContainerTypeNames.Add(type.Name))
            {
                throw new ImportException(
                    $"A container type named '{type.Name}' already exists in the target database. " +
                    "Rename it in the source before importing.",
                    type.Line);
            }

            _context.ContainerTypes.Add(new ContainerType
            {
                Id = mappedId,
                Name = type.Name,
                IconKey = type.IconKey,
                IsBuiltIn = false,
                IsSystem = false,
                DisplayOrder = type.DisplayOrder,
            });
            added++;
        }

        return added;
    }

    private int AddItemTypes(
        ImportDocument document,
        Dictionary<Guid, Guid> itemTypeMap,
        TargetState target)
    {
        int added = 0;

        foreach (ImportedItemType type in document.ItemTypes)
        {
            if (type.IsBuiltIn)
            {
                continue;
            }

            Guid mappedId = itemTypeMap[type.Id];
            if (target.ItemTypeIds.Contains(mappedId))
            {
                continue;
            }

            if (!Enum.IsDefined(type.Kind))
            {
                throw new ImportException("An item type has an unsupported kind.", type.Line);
            }

            if (!target.ItemTypeNames.Add(type.Name))
            {
                throw new ImportException(
                    $"An item type named '{type.Name}' already exists in the target database. " +
                    "Rename it in the source before importing.",
                    type.Line);
            }

            _context.ItemTypes.Add(new ItemType
            {
                Id = mappedId,
                Name = type.Name,
                IconKey = type.IconKey,
                Kind = type.Kind,
                IsBuiltIn = false,
                DisplayOrder = type.DisplayOrder,
            });
            added++;
        }

        return added;
    }

    private int AddContainerFieldDefinitions(
        ImportDocument document,
        Dictionary<Guid, Guid> definitionMap,
        Dictionary<Guid, Guid> containerTypeMap,
        TargetState target)
    {
        int added = 0;

        foreach (ImportedContainerFieldDefinition definition in document.ContainerFieldDefinitions)
        {
            Guid mappedId = definitionMap[definition.Id];
            if (target.ContainerDefinitionOwners.ContainsKey(mappedId))
            {
                continue;
            }

            if (!Enum.IsDefined(definition.FieldType))
            {
                throw new ImportException("A container field definition has an unsupported field type.", definition.Line);
            }

            _context.ContainerFieldDefinitions.Add(new ContainerFieldDefinition
            {
                Id = mappedId,
                ContainerTypeId = containerTypeMap[definition.ContainerTypeId],
                Name = definition.Name,
                FieldType = definition.FieldType,
                IsRequired = definition.IsRequired,
                DisplayOrder = definition.DisplayOrder,
                HelpText = definition.HelpText,
            });
            added++;
        }

        return added;
    }

    private int AddItemFieldDefinitions(
        ImportDocument document,
        Dictionary<Guid, Guid> definitionMap,
        Dictionary<Guid, Guid> itemTypeMap,
        TargetState target)
    {
        int added = 0;

        foreach (ImportedItemFieldDefinition definition in document.ItemFieldDefinitions)
        {
            Guid mappedId = definitionMap[definition.Id];
            if (target.ItemDefinitionOwners.ContainsKey(mappedId))
            {
                continue;
            }

            if (!Enum.IsDefined(definition.FieldType))
            {
                throw new ImportException("An item field definition has an unsupported field type.", definition.Line);
            }

            _context.ItemFieldDefinitions.Add(new ItemFieldDefinition
            {
                Id = mappedId,
                ItemTypeId = itemTypeMap[definition.ItemTypeId],
                Name = definition.Name,
                FieldType = definition.FieldType,
                IsRequired = definition.IsRequired,
                DisplayOrder = definition.DisplayOrder,
                HelpText = definition.HelpText,
            });
            added++;
        }

        return added;
    }

    private int AddContainers(
        ImportDocument document,
        Dictionary<Guid, Guid> containerMap,
        Dictionary<Guid, Guid> containerTypeMap)
    {
        int added = 0;

        // Parents before children, so the self-referencing foreign key is met
        // even without relying on EF's dependency ordering.
        foreach (ImportedContainer container in OrderContainers(document))
        {
            if (container.Id == ReservedContainers.RootId ||
                container.Id == ReservedContainers.UnallocatedId)
            {
                continue;
            }

            if (container.ParentContainerId is not Guid sourceParentId)
            {
                throw new ImportException("A container has no parent.", container.Line);
            }

            Guid mappedParentId = sourceParentId == ReservedContainers.RootId
                ? ReservedContainers.UnallocatedId
                : containerMap[sourceParentId];

            _context.Containers.Add(new Container
            {
                Id = containerMap[container.Id],
                Name = container.Name,
                ContainerTypeId = containerTypeMap[container.ContainerTypeId],
                ParentContainerId = mappedParentId,
                CreatedAt = container.CreatedAt.ToUniversalTime(),
                UpdatedAt = container.UpdatedAt.ToUniversalTime(),
            });
            added++;
        }

        return added;
    }

    /// <summary>
    /// Rejects an import that would push an existing target container past a
    /// content cap. New containers are covered by the source validator; only
    /// containers already in the target (notably Unallocated) can receive extra
    /// content. Note, List, and Attachment caps count direct child content items,
    /// and attachment bytes count per container and per database.
    /// </summary>
    private async Task EnsureContentBudgetsFitAsync(
        ImportDocument document,
        Dictionary<Guid, Guid> containerMap,
        Dictionary<Guid, Guid> itemMap,
        HashSet<Guid> existingContainerIds,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, ItemKind> sourceKindByItem = BuildSourceKindByItem(document);
        Dictionary<Guid, Guid> sourceContainerByItem = document.Items
            .ToDictionary(item => item.Id, item => item.ContainerId);

        // Incoming counts per mapped container and kind, only for containers
        // that already exist in the target. New containers were bounded by the
        // source validator and cannot exceed their own caps.
        Dictionary<(Guid ContainerId, ItemKind Kind), int> incomingCounts = [];
        Dictionary<Guid, long> incomingBytesByContainer = [];

        foreach (ImportedItem item in document.Items)
        {
            ItemKind kind = sourceKindByItem[item.Id];

            if (!ItemKindRules.IsContent(kind))
            {
                continue;
            }

            Guid mappedContainerId = containerMap[item.ContainerId];

            if (existingContainerIds.Contains(mappedContainerId))
            {
                incomingCounts.TryGetValue((mappedContainerId, kind), out int count);
                incomingCounts[(mappedContainerId, kind)] = count + 1;
            }
        }

        foreach (ImportedItemAttachment attachment in document.ItemAttachments)
        {
            Guid sourceContainerId = sourceContainerByItem[attachment.ItemId];
            Guid mappedContainerId = containerMap[sourceContainerId];

            if (existingContainerIds.Contains(mappedContainerId))
            {
                incomingBytesByContainer.TryGetValue(mappedContainerId, out long bytes);
                incomingBytesByContainer[mappedContainerId] = bytes + attachment.Length;
            }
        }

        var existingCounts = await (
            from item in _context.Items.AsNoTracking()
            join type in _context.ItemTypes.AsNoTracking() on item.ItemTypeId equals type.Id
            where existingContainerIds.Contains(item.ContainerId) &&
                  (type.Kind == ItemKind.Note ||
                   type.Kind == ItemKind.List ||
                   type.Kind == ItemKind.Attachment)
            group item by new { item.ContainerId, type.Kind } into g
            select new { g.Key.ContainerId, g.Key.Kind, Count = g.Count() })
            .ToListAsync(cancellationToken);

        Dictionary<(Guid ContainerId, ItemKind Kind), int> storedCounts =
            existingCounts.ToDictionary(
                row => (row.ContainerId, row.Kind),
                row => row.Count);

        foreach (KeyValuePair<(Guid ContainerId, ItemKind Kind), int> incoming in incomingCounts)
        {
            storedCounts.TryGetValue(incoming.Key, out int stored);

            int cap = incoming.Key.Kind switch
            {
                ItemKind.Note => ItemContentRules.MaxNoteItemsPerContainer,
                ItemKind.List => ItemContentRules.MaxListItemsPerContainer,
                _ => ItemContentRules.MaxAttachmentsPerContainer,
            };

            if (stored + incoming.Value > cap)
            {
                throw new ImportException(
                    "The import would put a target container over the " +
                    $"{cap} {incoming.Key.Kind} item limit.");
            }
        }

        long incomingBytes = document.ItemAttachments.Sum(attachment => attachment.Length);
        long storedBytes = await _context.ItemAttachments
            .SumAsync(attachment => (long?)attachment.Length, cancellationToken) ?? 0;

        if (storedBytes + incomingBytes > ItemContentRules.MaxAttachmentBytesPerDatabase)
        {
            throw new ImportException(
                "The import would put the target database over the " +
                $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerDatabase)} " +
                "attachment limit.");
        }

        var storedContainerBytes = await (
            from attachment in _context.ItemAttachments.AsNoTracking()
            join item in _context.Items.AsNoTracking() on attachment.ItemId equals item.Id
            where existingContainerIds.Contains(item.ContainerId)
            group attachment by item.ContainerId into g
            select new { ContainerId = g.Key, Bytes = g.Sum(attachment => attachment.Length) })
            .ToListAsync(cancellationToken);

        Dictionary<Guid, long> storedBytesByContainer =
            storedContainerBytes.ToDictionary(row => row.ContainerId, row => row.Bytes);

        foreach (KeyValuePair<Guid, long> incoming in incomingBytesByContainer)
        {
            storedBytesByContainer.TryGetValue(incoming.Key, out long storedContainerBytesValue);

            if (storedContainerBytesValue + incoming.Value > ItemContentRules.MaxAttachmentBytesPerContainer)
            {
                throw new ImportException(
                    "The import would put a target container over the " +
                    $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytesPerContainer)} " +
                    "attachment limit.");
            }
        }
    }

    /// <summary>
    /// Inserts one row per Note item. A source Note item without a row stays
    /// without one, which renders as an empty note. Text is already normalised by
    /// the validator.
    /// </summary>
    private void AddItemNotes(
        ImportDocument document,
        Dictionary<Guid, Guid> itemMap)
    {
        DateTimeOffset timestamp =
            (document.Manifest?.ExportedAt ?? DateTimeOffset.UnixEpoch).ToUniversalTime();

        foreach (ImportedItemNote note in document.ItemNotes)
        {
            _context.ItemNotes.Add(new ItemNote
            {
                ItemId = itemMap[note.ItemId],
                Text = ItemContentRules.NormalizeNotes(note.Text),
                CreatedAt = timestamp,
                UpdatedAt = timestamp,
            });
        }
    }

    /// <summary>
    /// Inserts checklist entries with new ids. Entry ids are not referenced by
    /// any other record, so they need no preservation. The validator already
    /// guarantees unique, non-negative display orders per List item, so the
    /// source order is preserved as-is.
    /// </summary>
    private Task<int> AddItemListEntriesAsync(
        ImportDocument document,
        Dictionary<Guid, Guid> itemMap,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        int added = 0;
        DateTimeOffset timestamp =
            (document.Manifest?.ExportedAt ?? DateTimeOffset.UnixEpoch).ToUniversalTime();

        foreach (ImportedItemListEntry entry in document.ItemListEntries)
        {
            _context.ItemListEntries.Add(new ItemListEntry
            {
                Id = Guid.NewGuid(),
                ItemId = itemMap[entry.ItemId],
                Text = ItemContentRules.NormalizeListItemText(entry.Text),
                IsChecked = entry.IsChecked,
                DisplayOrder = entry.DisplayOrder,
                CreatedAt = timestamp,
                UpdatedAt = timestamp,
            });
            added++;
        }

        return Task.FromResult(added);
    }

    /// <summary>
    /// Inserts one row per Attachment item, bytes included. The validator has
    /// already checked the length and hash against the decoded chunks.
    /// </summary>
    private int AddItemAttachments(
        ImportDocument document,
        Dictionary<Guid, Guid> itemMap)
    {
        int added = 0;
        DateTimeOffset createdAt = (document.Manifest?.ExportedAt ?? DateTimeOffset.UnixEpoch).ToUniversalTime();

        foreach (ImportedItemAttachment attachment in document.ItemAttachments)
        {
            byte[] content = attachment.Content
                ?? throw new ImportException(
                    $"Attachment '{attachment.FileName}' has no content chunks.",
                    attachment.Line);

            _context.ItemAttachments.Add(new ItemAttachment
            {
                ItemId = itemMap[attachment.ItemId],
                FileName = ItemContentRules.NormalizeAttachmentFileName(attachment.FileName),
                ContentType = ItemContentRules.NormalizeContentType(attachment.ContentType),
                Length = content.LongLength,
                Sha256 = attachment.Sha256,
                Content = content,
                CreatedAt = createdAt,
            });
            added++;
        }

        return added;
    }

    /// <summary>
    /// Resolves each source item's kind from its type, so content rows can be
    /// grouped by kind without a second pass over the type table.
    /// </summary>
    private static Dictionary<Guid, ItemKind> BuildSourceKindByItem(ImportDocument document)
    {
        Dictionary<Guid, ItemKind> kindByType = document.ItemTypes
            .ToDictionary(type => type.Id, type => type.Kind);

        return document.Items.ToDictionary(
            item => item.Id,
            item => kindByType[item.ItemTypeId]);
    }

    private int AddItems(
        ImportDocument document,
        Dictionary<Guid, Guid> containerMap,
        Dictionary<Guid, Guid> itemMap,
        Dictionary<Guid, Guid> itemTypeMap)
    {
        int added = 0;

        foreach (ImportedItem item in document.Items)
        {
            _context.Items.Add(new Item
            {
                Id = itemMap[item.Id],
                Name = item.Name,
                ItemTypeId = itemTypeMap[item.ItemTypeId],
                ContainerId = containerMap[item.ContainerId],
                Quantity = item.Quantity,
                MinimumQuantity = item.MinimumQuantity,
                ExpiryDate = item.ExpiryDate,
                MaintenanceDate = item.MaintenanceDate,
                CreatedAt = item.CreatedAt.ToUniversalTime(),
                UpdatedAt = item.UpdatedAt.ToUniversalTime(),
            });
            added++;
        }

        return added;
    }

    private (int ContainerValues, int ItemValues) AddFieldValues(
        ImportDocument document,
        Dictionary<Guid, Guid> containerMap,
        Dictionary<Guid, Guid> itemMap,
        Dictionary<Guid, Guid> containerDefinitionMap,
        Dictionary<Guid, Guid> itemDefinitionMap,
        IReadOnlyDictionary<Guid, FieldType> containerFieldTypes,
        IReadOnlyDictionary<Guid, FieldType> itemFieldTypes)
    {
        int containerValues = 0;
        int itemValues = 0;

        Dictionary<Guid, FieldType> sourceContainerTypes = document.ContainerFieldDefinitions
            .ToDictionary(definition => definition.Id, definition => definition.FieldType);
        Dictionary<Guid, FieldType> sourceItemTypes = document.ItemFieldDefinitions
            .ToDictionary(definition => definition.Id, definition => definition.FieldType);

        foreach (ImportedContainerFieldValue value in document.ContainerFieldValues)
        {
            Guid definitionId = containerDefinitionMap[value.FieldDefinitionId];
            EnsureValueFitsDefinition(
                containerFieldTypes,
                definitionId,
                sourceContainerTypes[value.FieldDefinitionId],
                value.NumberValue,
                value.TextValue,
                value.Line);

            _context.ContainerFieldValues.Add(new ContainerFieldValue
            {
                Id = Guid.NewGuid(),
                ContainerId = containerMap[value.ContainerId],
                FieldDefinitionId = definitionId,
                NumberValue = value.NumberValue,
                TextValue = value.TextValue,
            });
            containerValues++;
        }

        foreach (ImportedItemFieldValue value in document.ItemFieldValues)
        {
            Guid definitionId = itemDefinitionMap[value.FieldDefinitionId];
            EnsureValueFitsDefinition(
                itemFieldTypes,
                definitionId,
                sourceItemTypes[value.FieldDefinitionId],
                value.NumberValue,
                value.TextValue,
                value.Line);

            _context.ItemFieldValues.Add(new ItemFieldValue
            {
                Id = Guid.NewGuid(),
                ItemId = itemMap[value.ItemId],
                FieldDefinitionId = definitionId,
                NumberValue = value.NumberValue,
                TextValue = value.TextValue,
            });
            itemValues++;
        }

        return (containerValues, itemValues);
    }

    private static void EnsureValueFitsDefinition(
        IReadOnlyDictionary<Guid, FieldType> fieldTypes,
        Guid definitionId,
        FieldType sourceFieldType,
        double? numberValue,
        string? textValue,
        int line)
    {
        if (!fieldTypes.TryGetValue(definitionId, out FieldType fieldType))
        {
            throw new ImportException("A field value points at an unknown field definition.", line);
        }

        if (sourceFieldType != fieldType)
        {
            throw new ImportException(
                "A field value's type does not match the target field definition.",
                line);
        }

        bool valid = fieldType == FieldType.Number
            ? numberValue is not null && textValue is null
            : textValue is not null && numberValue is null;

        if (!valid)
        {
            throw new ImportException(
                "A field value does not match the field definition's type in the target database.",
                line);
        }

        if (fieldType == FieldType.Number)
        {
            return;
        }

        int maxLength = fieldType == FieldType.String
            ? FieldValueRules.MaxStringValueLength
            : FieldValueRules.MaxTextValueLength;

        if (textValue!.Length > maxLength)
        {
            throw new ImportException(
                "A field value is longer than the target field allows.",
                line);
        }
    }

    private static List<ImportedContainer> OrderContainers(ImportDocument document)
    {
        ILookup<Guid?, ImportedContainer> childrenByParent =
            document.Containers.ToLookup(container => container.ParentContainerId);

        List<ImportedContainer> ordered = [];
        Queue<ImportedContainer> pending = new();

        foreach (ImportedContainer root in document.Containers.Where(container => container.ParentContainerId is null))
        {
            pending.Enqueue(root);
        }

        while (pending.Count > 0)
        {
            ImportedContainer current = pending.Dequeue();
            ordered.Add(current);

            foreach (ImportedContainer child in childrenByParent[current.Id])
            {
                pending.Enqueue(child);
            }
        }

        return ordered;
    }

    private static Dictionary<Guid, Dictionary<string, Guid>> BuildDefinitionNames(
        IEnumerable<(Guid OwnerId, string Name, Guid Id)> definitions)
    {
        Dictionary<Guid, Dictionary<string, Guid>> result = [];

        foreach ((Guid ownerId, string name, Guid id) in definitions)
        {
            if (!result.TryGetValue(ownerId, out Dictionary<string, Guid>? names))
            {
                names = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                result[ownerId] = names;
            }

            names[name] = id;
        }

        return result;
    }

    private readonly record struct TargetContainerTypeInfo(string Name, bool IsBuiltIn);

    private readonly record struct TargetItemTypeInfo(string Name, ItemKind Kind, bool IsBuiltIn);

    private sealed class TargetState
    {
        public HashSet<Guid> ContainerTypeIds { get; init; } = [];

        public HashSet<Guid> ItemTypeIds { get; init; } = [];

        public Dictionary<Guid, TargetContainerTypeInfo> ContainerTypesById { get; init; } = [];

        public Dictionary<Guid, TargetItemTypeInfo> ItemTypesById { get; init; } = [];

        public HashSet<Guid> ContainerIds { get; init; } = [];

        public HashSet<Guid> ItemIds { get; init; } = [];

        public Dictionary<Guid, Guid> ContainerDefinitionOwners { get; init; } = [];

        public Dictionary<Guid, FieldType> ContainerDefinitionTypes { get; init; } = [];

        public Dictionary<Guid, bool> ContainerDefinitionRequired { get; init; } = [];

        public Dictionary<Guid, string> ContainerDefinitionNamesById { get; init; } = [];

        public Dictionary<Guid, Dictionary<string, Guid>> ContainerDefinitionNames { get; init; } = [];

        public Dictionary<Guid, Guid> ItemDefinitionOwners { get; init; } = [];

        public Dictionary<Guid, FieldType> ItemDefinitionTypes { get; init; } = [];

        public Dictionary<Guid, bool> ItemDefinitionRequired { get; init; } = [];

        public Dictionary<Guid, string> ItemDefinitionNamesById { get; init; } = [];

        public Dictionary<Guid, Dictionary<string, Guid>> ItemDefinitionNames { get; init; } = [];

        public HashSet<string> ContainerTypeNames { get; init; } =
            new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> ItemTypeNames { get; init; } =
            new(StringComparer.OrdinalIgnoreCase);

        public bool HasUserData { get; init; }

        public static async Task<TargetState> LoadAsync(
            InventoryDbContext context,
            IInventoryProfileCatalog profileCatalog,
            CancellationToken cancellationToken)
        {
            var containerTypes = await context.ContainerTypes
                .AsNoTracking()
                .Select(type => new { type.Id, type.Name, type.IsBuiltIn })
                .ToListAsync(cancellationToken);

            var itemTypes = await context.ItemTypes
                .AsNoTracking()
                .Select(type => new { type.Id, type.Name, type.Kind, type.IsBuiltIn })
                .ToListAsync(cancellationToken);

            HashSet<Guid> containerTypeIds = containerTypes
                .Select(type => type.Id)
                .ToHashSet();

            HashSet<Guid> itemTypeIds = itemTypes
                .Select(type => type.Id)
                .ToHashSet();

            Dictionary<Guid, TargetContainerTypeInfo> containerTypesById = containerTypes.ToDictionary(
                type => type.Id,
                type => new TargetContainerTypeInfo(type.Name, type.IsBuiltIn));

            Dictionary<Guid, TargetItemTypeInfo> itemTypesById = itemTypes.ToDictionary(
                type => type.Id,
                type => new TargetItemTypeInfo(type.Name, type.Kind, type.IsBuiltIn));

            HashSet<Guid> containerIds = (await context.Containers
                    .AsNoTracking()
                    .Select(container => container.Id)
                    .ToListAsync(cancellationToken))
                .ToHashSet();

            HashSet<Guid> itemIds = (await context.Items
                    .AsNoTracking()
                    .Select(item => item.Id)
                    .ToListAsync(cancellationToken))
                .ToHashSet();

            var containerDefinitions = await context.ContainerFieldDefinitions
                .AsNoTracking()
                .Select(definition => new
                {
                    definition.Id,
                    definition.ContainerTypeId,
                    definition.Name,
                    definition.FieldType,
                    definition.IsRequired,
                })
                .ToListAsync(cancellationToken);

            var itemDefinitions = await context.ItemFieldDefinitions
                .AsNoTracking()
                .Select(definition => new
                {
                    definition.Id,
                    definition.ItemTypeId,
                    definition.Name,
                    definition.FieldType,
                    definition.IsRequired,
                })
                .ToListAsync(cancellationToken);

            HashSet<string> containerTypeNames = containerTypes
                .Select(type => type.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            HashSet<string> itemTypeNames = itemTypes
                .Select(type => type.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            HashSet<Guid> externalProfileContainerTypeIds = profileCatalog.ContainerTypes
                .Where(type => !type.IsBuiltIn)
                .Select(type => type.Id)
                .ToHashSet();
            HashSet<Guid> externalProfileItemTypeIds = profileCatalog.ItemTypes
                .Where(type => !type.IsBuiltIn)
                .Select(type => type.Id)
                .ToHashSet();

            // External profile types are seeded automatically on open/create;
            // they must not make an otherwise empty target look populated.
            bool hasUserContainerTypes = containerTypes.Any(type =>
                !type.IsBuiltIn && !externalProfileContainerTypeIds.Contains(type.Id));
            bool hasUserItemTypes = itemTypes.Any(type =>
                !type.IsBuiltIn && !externalProfileItemTypeIds.Contains(type.Id));
            bool hasUserContainers = await context.Containers.AnyAsync(
                container => container.Id != ReservedContainers.RootId &&
                             container.Id != ReservedContainers.MainId &&
                             container.Id != ReservedContainers.UnallocatedId,
                cancellationToken);
            bool hasItems = await context.Items.AnyAsync(cancellationToken);

            return new TargetState
            {
                ContainerTypeIds = containerTypeIds,
                ItemTypeIds = itemTypeIds,
                ContainerTypesById = containerTypesById,
                ItemTypesById = itemTypesById,
                ContainerIds = containerIds,
                ItemIds = itemIds,
                ContainerDefinitionOwners = containerDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.ContainerTypeId),
                ContainerDefinitionTypes = containerDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.FieldType),
                ContainerDefinitionRequired = containerDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.IsRequired),
                ContainerDefinitionNamesById = containerDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.Name),
                ContainerDefinitionNames = BuildDefinitionNames(
                    containerDefinitions.Select(definition =>
                        (definition.ContainerTypeId, definition.Name, definition.Id))),
                ItemDefinitionOwners = itemDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.ItemTypeId),
                ItemDefinitionTypes = itemDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.FieldType),
                ItemDefinitionRequired = itemDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.IsRequired),
                ItemDefinitionNamesById = itemDefinitions.ToDictionary(
                    definition => definition.Id,
                    definition => definition.Name),
                ItemDefinitionNames = BuildDefinitionNames(
                    itemDefinitions.Select(definition =>
                        (definition.ItemTypeId, definition.Name, definition.Id))),
                ContainerTypeNames = containerTypeNames,
                ItemTypeNames = itemTypeNames,
                HasUserData = hasUserContainerTypes || hasUserItemTypes || hasUserContainers || hasItems,
            };
        }
    }
}
