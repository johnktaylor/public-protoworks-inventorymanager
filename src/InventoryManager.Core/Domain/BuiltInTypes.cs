namespace InventoryManager.Core.Domain;

/// <summary>
/// The starting catalogue of built-in item and container types, loaded from the
/// embedded JSON profile configurations plus the three reserved content kinds
/// (Note, List, Attachment). Ids are derived from canonical names so that every
/// database, and every import, agrees on the same records.
/// </summary>
public static class BuiltInTypes
{
    public const string DefaultProfileKey = "emergency-preparation";

    private static readonly HashSet<Guid> _builtInItemTypeIds;
    private static readonly HashSet<Guid> _builtInContainerTypeIds;

    static BuiltInTypes()
    {
        InventoryProfileCatalog builtIn = InventoryProfileCatalog.BuiltIn;

        List<BuiltInItemType> itemTypes = builtIn.ItemTypes
            .Select(type => new BuiltInItemType(
                type.Id,
                type.Name,
                type.Kind,
                type.DisplayOrder,
                type.Fields))
            .ToList();

        // Reserved content kinds. A Note, List, or Attachment item is an ordinary
        // leaf in the tree; its payload lives in the matching dedicated table.
        // Users may add fields to these types, but the kinds themselves are not
        // offered when creating a user-defined type.
        itemTypes.Add(new BuiltInItemType(NoteItemTypeId, "Note", ItemKind.Note, 13, []));
        itemTypes.Add(new BuiltInItemType(ListItemTypeId, "List", ItemKind.List, 14, []));
        itemTypes.Add(new BuiltInItemType(AttachmentItemTypeId, "Attachment", ItemKind.Attachment, 15, []));

        ItemTypes = itemTypes;
        ContainerTypes = builtIn.ContainerTypes
            .Select(type => new BuiltInContainerType(
                type.Id,
                type.Name,
                type.DisplayOrder,
                type.Fields))
            .ToList();

        _builtInItemTypeIds = ItemTypes.Select(type => type.Id).ToHashSet();
        _builtInContainerTypeIds = ContainerTypes.Select(type => type.Id).ToHashSet();
    }

    public static IReadOnlyList<BuiltInItemType> ItemTypes { get; }

    public static IReadOnlyList<BuiltInContainerType> ContainerTypes { get; }

    /// <summary>The built-in Household container type (Emergency Preparation).</summary>
    public static Guid HouseholdContainerTypeId { get; } =
        StableIds.Create("container-type", "Household");

    /// <summary>The neutral Storage Room or Zone container type seeded for the main container.</summary>
    public static Guid StorageRoomContainerTypeId { get; } =
        StableIds.Create("container-type", "Storage Room or Zone");

    /// <summary>The seeded type used by Note items.</summary>
    public static Guid NoteItemTypeId { get; } =
        StableIds.Create("item-type", "Note");

    /// <summary>The seeded type used by List (checklist) items.</summary>
    public static Guid ListItemTypeId { get; } =
        StableIds.Create("item-type", "List");

    /// <summary>The seeded type used by Attachment items.</summary>
    public static Guid AttachmentItemTypeId { get; } =
        StableIds.Create("item-type", "Attachment");

    /// <summary>The built-in type id for a content kind.</summary>
    public static Guid ContentItemTypeId(ItemKind kind) => kind switch
    {
        ItemKind.Note => NoteItemTypeId,
        ItemKind.List => ListItemTypeId,
        ItemKind.Attachment => AttachmentItemTypeId,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a content kind."),
    };

    public static bool IsBuiltInItemType(Guid id) => _builtInItemTypeIds.Contains(id);

    public static bool IsBuiltInContainerType(Guid id) =>
        _builtInContainerTypeIds.Contains(id) || ReservedContainerTypes.IsReserved(id);

    public static IReadOnlyList<string> GetItemTypeProfileKeys(Guid itemTypeId) =>
        InventoryProfileCatalog.BuiltIn.GetItemTypeProfileKeys(itemTypeId);

    public static IReadOnlyList<string> GetContainerTypeProfileKeys(Guid containerTypeId) =>
        InventoryProfileCatalog.BuiltIn.GetContainerTypeProfileKeys(containerTypeId);

    public static string? GetDefaultItemIconKey(string typeName) =>
        InventoryProfileCatalog.BuiltIn.GetDefaultItemIconKey(typeName);

    public static string? GetDefaultContainerIconKey(string typeName) =>
        InventoryProfileCatalog.BuiltIn.GetDefaultContainerIconKey(typeName);
}
