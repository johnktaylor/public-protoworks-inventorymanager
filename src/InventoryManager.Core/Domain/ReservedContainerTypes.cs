namespace InventoryManager.Core.Domain;

/// <summary>
/// Container types reserved for the system containers. They are never offered
/// when creating a container and are not user-selectable in the type editor.
/// </summary>
public static class ReservedContainerTypes
{
    public static readonly Guid RootId = new("5d0b1a8e-0f6a-4f1e-9c3b-000000000011");
    public static readonly Guid UnallocatedId = new("5d0b1a8e-0f6a-4f1e-9c3b-000000000012");

    public const string RootName = "System Root";
    public const string UnallocatedName = "System Unallocated";

    public static bool IsReserved(Guid id) => id == RootId || id == UnallocatedId;
}
