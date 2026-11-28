using InventoryManager.Core.Domain;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// SQL fragments for constraints over reserved ids. SQLite compares the TEXT
/// GUIDs case-sensitively, so every comparison lower-cases both sides; the ids
/// are emitted in the canonical lower-case "D" format.
/// </summary>
internal static class ReservedStructureSql
{
    public static string Id(Guid id) => $"'{id:D}'";

    public static string RootId => Id(ReservedContainers.RootId);

    public static string MainId => Id(ReservedContainers.MainId);

    public static string UnallocatedId => Id(ReservedContainers.UnallocatedId);

    public static string RootTypeId => Id(ReservedContainerTypes.RootId);

    public static string UnallocatedTypeId => Id(ReservedContainerTypes.UnallocatedId);

    public static string OnlyRootParentless =>
        $"(\"ParentContainerId\" IS NULL) = (lower(\"Id\") = {RootId})";

    public static string RootHasNoParent =>
        $"NOT (lower(\"Id\") = {RootId} AND \"ParentContainerId\" IS NOT NULL)";

    public static string ContainerTypeFlags =>
        $"((lower(\"Id\") <> {RootId}) OR lower(\"ContainerTypeId\") = {RootTypeId}) AND " +
        $"((lower(\"Id\") <> {UnallocatedId}) OR lower(\"ContainerTypeId\") = {UnallocatedTypeId}) AND " +
        $"(lower(\"Id\") IN ({RootId}, {UnallocatedId}) OR " +
        $"lower(\"ContainerTypeId\") NOT IN ({RootTypeId}, {UnallocatedTypeId}))";

    public static string ReservedPositions =>
        $"((lower(\"Id\") <> {MainId}) OR lower(\"ParentContainerId\") = {RootId}) AND " +
        $"((lower(\"Id\") <> {UnallocatedId}) OR lower(\"ParentContainerId\") = {RootId})";

    public static string ItemsNotInRoot => $"lower(\"ContainerId\") <> {RootId}";

    public static string NoFieldValuesOnSystemContainers =>
        $"lower(\"ContainerId\") NOT IN ({RootId}, {UnallocatedId})";

    public static string NoFieldDefinitionsOnSystemTypes =>
        $"lower(\"ContainerTypeId\") NOT IN ({RootTypeId}, {UnallocatedTypeId})";

    public static string SystemTypeFlags =>
        $"(\"IsSystem\" = 0 AND lower(\"Id\") NOT IN ({RootTypeId}, {UnallocatedTypeId})) OR " +
        $"(\"IsSystem\" = 1 AND lower(\"Id\") IN ({RootTypeId}, {UnallocatedTypeId}))";
}
