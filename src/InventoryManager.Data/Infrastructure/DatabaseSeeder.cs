using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Ensures the reserved scaffolding, the built-in and configured profile type
/// catalogue, and the single <see cref="DatabaseSettings"/> row exist.
/// Seeding only adds missing records: it never renames, retypes, or deletes
/// anything, because types and field definitions are user configuration.
/// </summary>
public sealed class DatabaseSeeder
{
    private readonly InventoryDbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly IInventoryProfileCatalog _profileCatalog;

    public DatabaseSeeder(
        InventoryDbContext context,
        TimeProvider timeProvider,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _context = context;
        _timeProvider = timeProvider;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    public Task EnsureSeededAsync(CancellationToken cancellationToken = default) =>
        EnsureSeededAsync(defaultProfileKey: null, cancellationToken);

    public async Task EnsureSeededAsync(
        string? defaultProfileKey,
        CancellationToken cancellationToken = default)
    {
        string resolvedProfileKey = ResolveDefaultProfileKey(defaultProfileKey);

        await using IDbContextTransaction transaction =
            await _context.Database.BeginTransactionAsync(cancellationToken);

        await EnsureContainerTypesAsync(cancellationToken);
        await EnsureItemTypesAsync(cancellationToken);
        await EnsureReservedContainersAsync(cancellationToken);
        await EnsureDatabaseSettingsAsync(resolvedProfileKey, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private string ResolveDefaultProfileKey(string? defaultProfileKey)
    {
        if (string.IsNullOrWhiteSpace(defaultProfileKey))
        {
            return BuiltInTypes.DefaultProfileKey;
        }

        string normalized = InventoryProfileLoader.NormalizeProfileKey(defaultProfileKey);

        if (!_profileCatalog.HasProfile(normalized))
        {
            throw new InventoryRuleException($"Unknown inventory profile '{normalized}'.");
        }

        return normalized;
    }

    private async Task EnsureContainerTypesAsync(CancellationToken cancellationToken)
    {
        HashSet<Guid> typeIds = (await _context.ContainerTypes.Select(type => type.Id).ToListAsync(cancellationToken))
            .ToHashSet();
        HashSet<string> typeNames = (await _context.ContainerTypes.Select(type => type.Name).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<Guid> definitionIds = (await _context.ContainerFieldDefinitions
                .Select(definition => definition.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        AddContainerType(
            ReservedContainerTypes.RootId,
            ReservedContainerTypes.RootName,
            isBuiltIn: true,
            isSystem: true,
            displayOrder: 0,
            iconKey: null,
            []);
        AddContainerType(
            ReservedContainerTypes.UnallocatedId,
            ReservedContainerTypes.UnallocatedName,
            isBuiltIn: true,
            isSystem: true,
            displayOrder: 1,
            iconKey: null,
            []);

        foreach (BuiltInContainerType seed in BuiltInTypes.ContainerTypes)
        {
            AddContainerType(
                seed.Id,
                seed.Name,
                isBuiltIn: true,
                isSystem: false,
                seed.DisplayOrder,
                iconKey: null,
                seed.Fields);
        }

        // External (non-built-in) profile types are seeded as portable user types
        // so exports and imports remain valid on machines without the profile JSON.
        foreach (ProfileContainerTypeDefinition seed in _profileCatalog.ContainerTypes)
        {
            if (seed.IsBuiltIn)
            {
                continue;
            }

            AddContainerType(
                seed.Id,
                seed.Name,
                isBuiltIn: false,
                isSystem: false,
                seed.DisplayOrder,
                seed.IconKey,
                seed.Fields);
        }

        await _context.SaveChangesAsync(cancellationToken);

        void AddContainerType(
            Guid id,
            string name,
            bool isBuiltIn,
            bool isSystem,
            int displayOrder,
            string? iconKey,
            IReadOnlyList<BuiltInFieldDefinition> fields)
        {
            if (!typeIds.Add(id) || !typeNames.Add(name))
            {
                // The type already exists, so its field definitions are user
                // configuration. Re-adding a removed seeded field would undo a
                // deliberate removal, and if the user replaced it with a
                // same-named field the unique index would make every later open
                // fail. Seed fields only with a brand-new type row.
                //
                // The name check also protects databases whose built-in ids
                // drifted from the canonical derivation: never insert a
                // duplicate name just because the id is unfamiliar.
                return;
            }

            _context.ContainerTypes.Add(new ContainerType
            {
                Id = id,
                Name = name,
                IsBuiltIn = isBuiltIn,
                IsSystem = isSystem,
                DisplayOrder = displayOrder,
                IconKey = iconKey,
            });

            foreach (BuiltInFieldDefinition field in fields)
            {
                if (!definitionIds.Add(field.Id))
                {
                    continue;
                }

                _context.ContainerFieldDefinitions.Add(new ContainerFieldDefinition
                {
                    Id = field.Id,
                    ContainerTypeId = id,
                    Name = field.Name,
                    FieldType = field.FieldType,
                    IsRequired = field.IsRequired,
                    DisplayOrder = field.DisplayOrder,
                    HelpText = field.HelpText,
                });
            }
        }
    }

    private async Task EnsureItemTypesAsync(CancellationToken cancellationToken)
    {
        List<ItemType> existing = await _context.ItemTypes
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        Dictionary<Guid, ItemType> typesById = existing.ToDictionary(type => type.Id);
        Dictionary<string, ItemType> typesByName = new(StringComparer.OrdinalIgnoreCase);

        foreach (ItemType type in existing)
        {
            // The unique name index means two rows cannot share a name. Trim so a
            // legacy " Note " still collides with the reserved "Note".
            typesByName.TryAdd(type.Name.Trim(), type);
        }

        HashSet<Guid> definitionIds = (await _context.ItemFieldDefinitions
                .Select(definition => definition.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        HashSet<string> typeNames = new(
            existing.Select(type => type.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);

        // Note, List, and Attachment items only work when their type row exists
        // with the reserved kind. Abort with an actionable message rather than
        // silently leaving content items whose type is missing, and never let a
        // legacy user type with the same name shadow the reserved row.
        EnsureReservedContentType(BuiltInTypes.NoteItemTypeId, "Note", ItemKind.Note);
        EnsureReservedContentType(BuiltInTypes.ListItemTypeId, "List", ItemKind.List);
        EnsureReservedContentType(BuiltInTypes.AttachmentItemTypeId, "Attachment", ItemKind.Attachment);

        foreach (BuiltInItemType seed in BuiltInTypes.ItemTypes)
        {
            if (ItemKindRules.IsContent(seed.Kind))
            {
                // Already ensured above, with the reserved id and kind.
                continue;
            }

            AddItemType(
                seed.Id,
                seed.Name,
                seed.Kind,
                isBuiltIn: true,
                seed.DisplayOrder,
                iconKey: null,
                seed.Fields);
        }

        foreach (ProfileItemTypeDefinition seed in _profileCatalog.ItemTypes)
        {
            if (seed.IsBuiltIn || ItemKindRules.IsContent(seed.Kind))
            {
                continue;
            }

            AddItemType(
                seed.Id,
                seed.Name,
                seed.Kind,
                isBuiltIn: false,
                seed.DisplayOrder,
                seed.IconKey,
                seed.Fields);
        }

        await _context.SaveChangesAsync(cancellationToken);

        void AddItemType(
            Guid id,
            string name,
            ItemKind kind,
            bool isBuiltIn,
            int displayOrder,
            string? iconKey,
            IReadOnlyList<BuiltInFieldDefinition> fields)
        {
            if (typesById.ContainsKey(id) || !typeNames.Add(name))
            {
                // Existing type: fields are user configuration (see the
                // container-type seeder above). The name check prevents a
                // duplicate insert if a built-in id has drifted.
                return;
            }

            ItemType created = new()
            {
                Id = id,
                Name = name,
                Kind = kind,
                IsBuiltIn = isBuiltIn,
                DisplayOrder = displayOrder,
                IconKey = iconKey,
            };

            _context.ItemTypes.Add(created);
            typesById[id] = created;

            foreach (BuiltInFieldDefinition field in fields)
            {
                if (!definitionIds.Add(field.Id))
                {
                    continue;
                }

                _context.ItemFieldDefinitions.Add(new ItemFieldDefinition
                {
                    Id = field.Id,
                    ItemTypeId = id,
                    Name = field.Name,
                    FieldType = field.FieldType,
                    IsRequired = field.IsRequired,
                    DisplayOrder = field.DisplayOrder,
                    HelpText = field.HelpText,
                });
            }
        }

        void EnsureReservedContentType(Guid id, string name, ItemKind kind)
        {
            if (typesById.TryGetValue(id, out ItemType? type))
            {
                if (type.Kind != kind)
                {
                    throw new InventoryRuleException(
                        $"The built-in item type '{type.Name}' must keep the reserved '{kind}' kind, " +
                        "because Note, List, and Attachment items store their content by kind. " +
                        "Restore the type's kind or restore a backup before opening this database.");
                }

                // A renamed built-in type is user configuration; keep it.
                return;
            }

            if (typesByName.TryGetValue(name, out ItemType? clash))
            {
                throw new InventoryRuleException(
                    $"The database already has an item type named '{clash.Name}' with a different " +
                    $"identifier, so the reserved '{name}' type cannot be created. " +
                    "Rename that user type before opening this database. No data was changed.");
            }

            BuiltInItemType seed = BuiltInTypes.ItemTypes.First(type => type.Id == id);

            ItemType created = new()
            {
                Id = id,
                Name = name,
                Kind = kind,
                IsBuiltIn = true,
                DisplayOrder = seed.DisplayOrder,
            };

            _context.ItemTypes.Add(created);
            typesById[id] = created;
            typesByName[name] = created;
            typeNames.Add(name);
        }
    }

    private async Task EnsureReservedContainersAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        HashSet<Guid> containerIds = (await _context.Containers.Select(container => container.Id).ToListAsync(cancellationToken))
            .ToHashSet();

        if (containerIds.Add(ReservedContainers.RootId))
        {
            _context.Containers.Add(new Container
            {
                Id = ReservedContainers.RootId,
                Name = ReservedContainers.RootName,
                ContainerTypeId = ReservedContainerTypes.RootId,
                ParentContainerId = null,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await _context.SaveChangesAsync(cancellationToken);
        }

        if (containerIds.Add(ReservedContainers.MainId))
        {
            _context.Containers.Add(new Container
            {
                Id = ReservedContainers.MainId,
                Name = ReservedContainers.MainName,
                ContainerTypeId = BuiltInTypes.StorageRoomContainerTypeId,
                ParentContainerId = ReservedContainers.RootId,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        if (containerIds.Add(ReservedContainers.UnallocatedId))
        {
            _context.Containers.Add(new Container
            {
                Id = ReservedContainers.UnallocatedId,
                Name = ReservedContainers.UnallocatedName,
                ContainerTypeId = ReservedContainerTypes.UnallocatedId,
                ParentContainerId = ReservedContainers.RootId,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureDatabaseSettingsAsync(
        string defaultProfileKey,
        CancellationToken cancellationToken)
    {
        bool exists = await _context.DatabaseSettings
            .AsNoTracking()
            .AnyAsync(settings => settings.Id == DatabaseSettings.SingletonId, cancellationToken);

        if (exists)
        {
            return;
        }

        _context.DatabaseSettings.Add(new DatabaseSettings
        {
            Id = DatabaseSettings.SingletonId,
            DefaultProfileKey = defaultProfileKey,
            UpdatedAt = _timeProvider.GetUtcNow(),
        });

        await _context.SaveChangesAsync(cancellationToken);
    }
}
