using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Creates and edits user-defined types and their field definitions. Built-in
/// types may gain fields but cannot be deleted; changing a field's value type
/// is refused while values exist.
/// </summary>
public sealed class InventoryTypeService : IInventoryTypeService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly IInventoryProfileCatalog _profileCatalog;

    public InventoryTypeService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _contextFactory = contextFactory;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    public async Task<IReadOnlyList<ItemTypeDetails>> GetItemTypesAsync(CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var types = await context.ItemTypes
            .AsNoTracking()
            .OrderBy(type => type.DisplayOrder)
            .ThenBy(type => type.Name)
            .Select(type => new { type.Id, type.Name, type.Kind, type.IsBuiltIn, type.IconKey })
            .ToListAsync(cancellationToken);

        var definitions = await context.ItemFieldDefinitions
            .AsNoTracking()
            .OrderBy(definition => definition.DisplayOrder)
            .ThenBy(definition => definition.Name)
            .Select(definition => new
            {
                definition.Id,
                definition.ItemTypeId,
                definition.Name,
                definition.FieldType,
                definition.IsRequired,
                definition.DisplayOrder,
                definition.HelpText,
                HasValues = context.ItemFieldValues.Any(value => value.FieldDefinitionId == definition.Id),
            })
            .ToListAsync(cancellationToken);

        ILookup<Guid, FieldDefinitionDetails> byType = definitions
            .ToLookup(
                definition => definition.ItemTypeId,
                definition => new FieldDefinitionDetails(
                    definition.Id,
                    definition.Name,
                    definition.FieldType,
                    definition.IsRequired,
                    definition.DisplayOrder,
                    definition.HelpText,
                    definition.HasValues));

        return types
            .Select(type => new ItemTypeDetails(
                type.Id,
                type.Name,
                type.Kind,
                type.IsBuiltIn,
                byType[type.Id].ToList(),
                type.IconKey,
                _profileCatalog.GetItemTypeProfileKeys(type.Id)))
            .ToList();
    }

    public async Task<IReadOnlyList<ContainerTypeDetails>> GetContainerTypesAsync(
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var types = await context.ContainerTypes
            .AsNoTracking()
            .Where(type => !type.IsSystem)
            .OrderBy(type => type.DisplayOrder)
            .ThenBy(type => type.Name)
            .Select(type => new { type.Id, type.Name, type.IsBuiltIn, type.IconKey })
            .ToListAsync(cancellationToken);

        var definitions = await context.ContainerFieldDefinitions
            .AsNoTracking()
            .OrderBy(definition => definition.DisplayOrder)
            .ThenBy(definition => definition.Name)
            .Select(definition => new
            {
                definition.Id,
                definition.ContainerTypeId,
                definition.Name,
                definition.FieldType,
                definition.IsRequired,
                definition.DisplayOrder,
                definition.HelpText,
                HasValues = context.ContainerFieldValues.Any(value => value.FieldDefinitionId == definition.Id),
            })
            .ToListAsync(cancellationToken);

        ILookup<Guid, FieldDefinitionDetails> byType = definitions
            .ToLookup(
                definition => definition.ContainerTypeId,
                definition => new FieldDefinitionDetails(
                    definition.Id,
                    definition.Name,
                    definition.FieldType,
                    definition.IsRequired,
                    definition.DisplayOrder,
                    definition.HelpText,
                    definition.HasValues));

        return types
            .Select(type => new ContainerTypeDetails(
                type.Id,
                type.Name,
                type.IsBuiltIn,
                IsSystem: false,
                byType[type.Id].ToList(),
                type.IconKey,
                _profileCatalog.GetContainerTypeProfileKeys(type.Id)))
            .ToList();
    }

    public async Task<Guid> SaveItemTypeAsync(
        SaveItemTypeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string name = NameRules.NormalizeTypeName(request.Name);
        List<FieldDefinitionRequest> fields = NormalizeFields(request.Fields);
        string? requestedIconKey = request.UseAutomaticIcon
            ? null
            : NormalizeIconKey(request.IconKey);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        ItemType type;
        if (request.Id is null)
        {
            if (!ItemKindRules.IsUserSelectable(request.Kind))
            {
                throw new InventoryRuleException(
                    "Note, List, and Attachment are reserved kinds and cannot be used by a user-created type.");
            }

            await EnsureItemTypeNameAvailableAsync(context, name, existingId: null, cancellationToken);

            type = new ItemType
            {
                Id = Guid.NewGuid(),
                Name = name,
                Kind = request.Kind,
                IconKey = request.UseAutomaticIcon
                    ? null
                    : requestedIconKey ?? TypeIconKeys.DefaultForItem(request.Kind),
                IsBuiltIn = false,
                DisplayOrder = await GetNextItemTypeOrderAsync(context, cancellationToken),
            };
            context.ItemTypes.Add(type);
        }
        else
        {
            type = await context.ItemTypes
                .FirstOrDefaultAsync(row => row.Id == request.Id, cancellationToken)
                ?? throw new InventoryRuleException("The item type was not found.");

            bool existingIsContent = ItemKindRules.IsContent(type.Kind);
            bool requestedIsContent = ItemKindRules.IsContent(request.Kind);

            if (type.IsBuiltIn && type.Kind != request.Kind)
            {
                throw new InventoryRuleException(
                    "The kind of a built-in type cannot be changed. " +
                    "Create a new type if you need a different kind.");
            }

            if (existingIsContent != requestedIsContent ||
                (requestedIsContent && type.Kind != request.Kind))
            {
                throw new InventoryRuleException(
                    "An item type cannot be changed to or from a content kind. " +
                    "Note, List, and Attachment are reserved for their built-in types.");
            }

            await EnsureItemTypeNameAvailableAsync(context, name, type.Id, cancellationToken);
            type.Name = name;
            type.Kind = request.Kind;

            if (request.UseAutomaticIcon)
            {
                type.IconKey = null;
            }
            else if (requestedIconKey is not null)
            {
                type.IconKey = requestedIconKey;
            }
        }

        await ApplyItemFieldDefinitionsAsync(
            context,
            type.Id,
            fields,
            request.ConfirmRemoveFields,
            request.ExpectedRemovedFieldIds,
            cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return type.Id;
    }

    public async Task<Guid> SaveContainerTypeAsync(
        SaveContainerTypeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string name = NameRules.NormalizeTypeName(request.Name);
        List<FieldDefinitionRequest> fields = NormalizeFields(request.Fields);
        string? requestedIconKey = request.UseAutomaticIcon
            ? null
            : NormalizeIconKey(request.IconKey);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        ContainerType type;
        if (request.Id is null)
        {
            await EnsureContainerTypeNameAvailableAsync(context, name, existingId: null, cancellationToken);

            type = new ContainerType
            {
                Id = Guid.NewGuid(),
                Name = name,
                IconKey = request.UseAutomaticIcon
                    ? null
                    : requestedIconKey ?? TypeIconKeys.DefaultForContainer(),
                IsBuiltIn = false,
                IsSystem = false,
                DisplayOrder = await GetNextContainerTypeOrderAsync(context, cancellationToken),
            };
            context.ContainerTypes.Add(type);
        }
        else
        {
            type = await context.ContainerTypes
                .FirstOrDefaultAsync(row => row.Id == request.Id, cancellationToken)
                ?? throw new InventoryRuleException("The container type was not found.");

            if (type.IsSystem)
            {
                throw new InventoryRuleException("System container types cannot be changed.");
            }

            await EnsureContainerTypeNameAvailableAsync(context, name, type.Id, cancellationToken);
            type.Name = name;

            if (request.UseAutomaticIcon)
            {
                type.IconKey = null;
            }
            else if (requestedIconKey is not null)
            {
                type.IconKey = requestedIconKey;
            }
        }

        await ApplyContainerFieldDefinitionsAsync(
            context,
            type.Id,
            fields,
            request.ConfirmRemoveFields,
            request.ExpectedRemovedFieldIds,
            cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return type.Id;
    }

    public async Task DeleteItemTypeAsync(Guid itemTypeId, CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        ItemType type = await context.ItemTypes
            .FirstOrDefaultAsync(row => row.Id == itemTypeId, cancellationToken)
            ?? throw new InventoryRuleException("The item type was not found.");

        if (type.IsBuiltIn)
        {
            throw new InventoryRuleException("Built-in types cannot be deleted.");
        }

        bool inUse = await context.Items.AnyAsync(item => item.ItemTypeId == itemTypeId, cancellationToken);
        if (inUse)
        {
            throw new InventoryRuleException("This type is still used by items. Reassign or delete them first.");
        }

        List<ItemFieldDefinition> definitions = await context.ItemFieldDefinitions
            .Where(definition => definition.ItemTypeId == itemTypeId)
            .ToListAsync(cancellationToken);
        List<Guid> definitionIds = definitions.Select(definition => definition.Id).ToList();

        await context.ItemFieldValues
            .Where(value => definitionIds.Contains(value.FieldDefinitionId))
            .ExecuteDeleteAsync(cancellationToken);

        context.ItemFieldDefinitions.RemoveRange(definitions);
        context.ItemTypes.Remove(type);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteContainerTypeAsync(Guid containerTypeId, CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        ContainerType type = await context.ContainerTypes
            .FirstOrDefaultAsync(row => row.Id == containerTypeId, cancellationToken)
            ?? throw new InventoryRuleException("The container type was not found.");

        if (type.IsSystem)
        {
            throw new InventoryRuleException("System container types cannot be deleted.");
        }

        if (type.IsBuiltIn)
        {
            throw new InventoryRuleException("Built-in types cannot be deleted.");
        }

        bool inUse = await context.Containers.AnyAsync(
            container => container.ContainerTypeId == containerTypeId,
            cancellationToken);

        if (inUse)
        {
            throw new InventoryRuleException("This type is still used by containers. Reassign or delete them first.");
        }

        List<ContainerFieldDefinition> definitions = await context.ContainerFieldDefinitions
            .Where(definition => definition.ContainerTypeId == containerTypeId)
            .ToListAsync(cancellationToken);
        List<Guid> definitionIds = definitions.Select(definition => definition.Id).ToList();

        await context.ContainerFieldValues
            .Where(value => definitionIds.Contains(value.FieldDefinitionId))
            .ExecuteDeleteAsync(cancellationToken);

        context.ContainerFieldDefinitions.RemoveRange(definitions);
        context.ContainerTypes.Remove(type);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private string? NormalizeIconKey(string? iconKey) =>
        iconKey is null ? null : TypeIconKeys.RequireKnown(iconKey, _profileCatalog);

    private static List<FieldDefinitionRequest> NormalizeFields(IReadOnlyList<FieldDefinitionRequest>? fields)
    {
        if (fields is null || fields.Count == 0)
        {
            return [];
        }

        List<FieldDefinitionRequest> normalized = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        HashSet<Guid> ids = [];

        foreach (FieldDefinitionRequest field in fields)
        {
            string name = NameRules.NormalizeFieldName(field.Name);
            if (!names.Add(name))
            {
                throw new InventoryRuleException($"Field name '{name}' is used more than once.");
            }

            if (field.Id is not null && !ids.Add(field.Id.Value))
            {
                throw new InventoryRuleException($"Field '{name}' was supplied more than once.");
            }

            string? helpText = string.IsNullOrWhiteSpace(field.HelpText) ? null : field.HelpText.Trim();
            if (helpText is not null && helpText.Length > NameRules.MaxHelpTextLength)
            {
                throw new InventoryRuleException(
                    $"Help text for '{name}' must be {NameRules.MaxHelpTextLength} characters or fewer.");
            }

            normalized.Add(field with { Name = name, HelpText = helpText });
        }

        return normalized;
    }

    /// <summary>
    /// A caller that enumerated the field definitions a save would remove — the
    /// MCP host does, so it can report them — must see exactly that set here.
    /// The set is recomputed inside the write transaction, so a field another
    /// writer added between the caller's read and this write changes it. Saving
    /// anyway would delete values nobody approved, so the save is refused before
    /// anything is removed.
    /// </summary>
    private static void EnsureRemovalSetMatches(
        IReadOnlyList<Guid>? expectedRemovedFieldIds,
        IEnumerable<Guid> actualRemovedFieldIds)
    {
        if (expectedRemovedFieldIds is null)
        {
            return;
        }

        if (!expectedRemovedFieldIds.ToHashSet().SetEquals(actualRemovedFieldIds))
        {
            throw new InventoryRuleException(
                "The fields this save removes are not the ones that were approved. " +
                "Reload the type and try again.");
        }
    }

    private static async Task ApplyItemFieldDefinitionsAsync(
        InventoryDbContext context,
        Guid itemTypeId,
        IReadOnlyList<FieldDefinitionRequest> requested,
        bool confirmRemoveFields,
        IReadOnlyList<Guid>? expectedRemovedFieldIds,
        CancellationToken cancellationToken)
    {
        List<ItemFieldDefinition> existing = await context.ItemFieldDefinitions
            .Where(definition => definition.ItemTypeId == itemTypeId)
            .ToListAsync(cancellationToken);
        Dictionary<Guid, ItemFieldDefinition> byId = existing.ToDictionary(definition => definition.Id);

        foreach (FieldDefinitionRequest field in requested)
        {
            if (field.Id is not null && !byId.ContainsKey(field.Id.Value))
            {
                throw new InventoryRuleException($"Field '{field.Name}' does not belong to this type.");
            }
        }

        HashSet<Guid> requestedIds = requested
            .Select(field => field.Id)
            .OfType<Guid>()
            .ToHashSet();

        List<ItemFieldDefinition> removed = existing
            .Where(definition => !requestedIds.Contains(definition.Id))
            .ToList();

        EnsureRemovalSetMatches(expectedRemovedFieldIds, removed.Select(definition => definition.Id));

        if (removed.Count > 0 && !confirmRemoveFields)
        {
            throw new InventoryRuleException(
                "Removing a field deletes its values. Confirm the change to continue.");
        }

        foreach (ItemFieldDefinition definition in removed)
        {
            // Delete immediately rather than tracking the removal, so a new
            // field with the same name cannot trip the unique index when EF
            // batches inserts before deletes.
            await context.ItemFieldValues
                .Where(value => value.FieldDefinitionId == definition.Id)
                .ExecuteDeleteAsync(cancellationToken);
            await context.ItemFieldDefinitions
                .Where(row => row.Id == definition.Id)
                .ExecuteDeleteAsync(cancellationToken);
            context.Entry(definition).State = EntityState.Detached;
        }

        foreach (FieldDefinitionRequest field in requested)
        {
            if (field.Id is null)
            {
                context.ItemFieldDefinitions.Add(new ItemFieldDefinition
                {
                    Id = Guid.NewGuid(),
                    ItemTypeId = itemTypeId,
                    Name = field.Name,
                    FieldType = field.FieldType,
                    IsRequired = field.IsRequired,
                    DisplayOrder = field.DisplayOrder,
                    HelpText = field.HelpText,
                });
                continue;
            }

            ItemFieldDefinition definition = byId[field.Id.Value];

            if (definition.FieldType != field.FieldType)
            {
                bool hasValues = await context.ItemFieldValues
                    .AnyAsync(value => value.FieldDefinitionId == definition.Id, cancellationToken);

                if (hasValues)
                {
                    throw new InventoryRuleException(
                        $"Field '{definition.Name}' cannot change type while it has values.");
                }

                definition.FieldType = field.FieldType;
            }

            definition.Name = field.Name;
            definition.IsRequired = field.IsRequired;
            definition.DisplayOrder = field.DisplayOrder;
            definition.HelpText = field.HelpText;
        }
    }

    private static async Task ApplyContainerFieldDefinitionsAsync(
        InventoryDbContext context,
        Guid containerTypeId,
        IReadOnlyList<FieldDefinitionRequest> requested,
        bool confirmRemoveFields,
        IReadOnlyList<Guid>? expectedRemovedFieldIds,
        CancellationToken cancellationToken)
    {
        List<ContainerFieldDefinition> existing = await context.ContainerFieldDefinitions
            .Where(definition => definition.ContainerTypeId == containerTypeId)
            .ToListAsync(cancellationToken);
        Dictionary<Guid, ContainerFieldDefinition> byId = existing.ToDictionary(definition => definition.Id);

        foreach (FieldDefinitionRequest field in requested)
        {
            if (field.Id is not null && !byId.ContainsKey(field.Id.Value))
            {
                throw new InventoryRuleException($"Field '{field.Name}' does not belong to this type.");
            }
        }

        HashSet<Guid> requestedIds = requested
            .Select(field => field.Id)
            .OfType<Guid>()
            .ToHashSet();

        List<ContainerFieldDefinition> removed = existing
            .Where(definition => !requestedIds.Contains(definition.Id))
            .ToList();

        EnsureRemovalSetMatches(expectedRemovedFieldIds, removed.Select(definition => definition.Id));

        if (removed.Count > 0 && !confirmRemoveFields)
        {
            throw new InventoryRuleException(
                "Removing a field deletes its values. Confirm the change to continue.");
        }

        foreach (ContainerFieldDefinition definition in removed)
        {
            await context.ContainerFieldValues
                .Where(value => value.FieldDefinitionId == definition.Id)
                .ExecuteDeleteAsync(cancellationToken);
            await context.ContainerFieldDefinitions
                .Where(row => row.Id == definition.Id)
                .ExecuteDeleteAsync(cancellationToken);
            context.Entry(definition).State = EntityState.Detached;
        }

        foreach (FieldDefinitionRequest field in requested)
        {
            if (field.Id is null)
            {
                context.ContainerFieldDefinitions.Add(new ContainerFieldDefinition
                {
                    Id = Guid.NewGuid(),
                    ContainerTypeId = containerTypeId,
                    Name = field.Name,
                    FieldType = field.FieldType,
                    IsRequired = field.IsRequired,
                    DisplayOrder = field.DisplayOrder,
                    HelpText = field.HelpText,
                });
                continue;
            }

            ContainerFieldDefinition definition = byId[field.Id.Value];

            if (definition.FieldType != field.FieldType)
            {
                bool hasValues = await context.ContainerFieldValues
                    .AnyAsync(value => value.FieldDefinitionId == definition.Id, cancellationToken);

                if (hasValues)
                {
                    throw new InventoryRuleException(
                        $"Field '{definition.Name}' cannot change type while it has values.");
                }

                definition.FieldType = field.FieldType;
            }

            definition.Name = field.Name;
            definition.IsRequired = field.IsRequired;
            definition.DisplayOrder = field.DisplayOrder;
            definition.HelpText = field.HelpText;
        }
    }

    private static async Task EnsureItemTypeNameAvailableAsync(
        InventoryDbContext context,
        string name,
        Guid? existingId,
        CancellationToken cancellationToken)
    {
        // SQLite's NOCASE (and lower()) folds ASCII only, so "Ä" and "ä" would
        // both be stored as distinct types. Compare in memory with managed
        // OrdinalIgnoreCase semantics, the same way AppUserService does, so the
        // application-level guard does not depend on the database collation.
        var types = await context.ItemTypes
            .AsNoTracking()
            .Select(type => new { type.Id, type.Name })
            .ToListAsync(cancellationToken);

        bool taken = types.Any(type =>
            (existingId is not Guid existing || type.Id != existing) &&
            string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));

        if (taken)
        {
            throw new InventoryRuleException($"An item type named '{name}' already exists.");
        }
    }

    private static async Task EnsureContainerTypeNameAvailableAsync(
        InventoryDbContext context,
        string name,
        Guid? existingId,
        CancellationToken cancellationToken)
    {
        // See EnsureItemTypeNameAvailableAsync: match the managed comparison
        // rather than the ASCII-only NOCASE collation.
        var types = await context.ContainerTypes
            .AsNoTracking()
            .Select(type => new { type.Id, type.Name })
            .ToListAsync(cancellationToken);

        bool taken = types.Any(type =>
            (existingId is not Guid existing || type.Id != existing) &&
            string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));

        if (taken)
        {
            throw new InventoryRuleException($"A container type named '{name}' already exists.");
        }
    }

    private static async Task<int> GetNextItemTypeOrderAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        int? highest = await context.ItemTypes.MaxAsync(type => (int?)type.DisplayOrder, cancellationToken);
        return (highest ?? -1) + 1;
    }

    private static async Task<int> GetNextContainerTypeOrderAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        int? highest = await context.ContainerTypes.MaxAsync(type => (int?)type.DisplayOrder, cancellationToken);
        return (highest ?? -1) + 1;
    }
}
