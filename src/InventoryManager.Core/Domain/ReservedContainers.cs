namespace InventoryManager.Core.Domain;

/// <summary>
/// The three containers every database is seeded with. Their ids never change:
/// import and export recognise them by id so that a database can be merged
/// without creating a second root or a duplicate <c>Unallocated</c>.
/// </summary>
public static class ReservedContainers
{
    public static readonly Guid RootId = new("5d0b1a8e-0f6a-4f1e-9c3b-000000000001");
    public static readonly Guid MainId = new("5d0b1a8e-0f6a-4f1e-9c3b-000000000002");
    public static readonly Guid UnallocatedId = new("5d0b1a8e-0f6a-4f1e-9c3b-000000000003");

    public const string RootName = "Root";
    public const string MainName = "Storage";
    public const string UnallocatedName = "Unallocated";

    /// <summary>Root and Unallocated cannot be renamed, retyped, moved, or deleted.</summary>
    public static bool IsImmutable(Guid id) => id == RootId || id == UnallocatedId;

    /// <summary>Nodes that are neither Root, the main container, nor Unallocated.</summary>
    public static bool IsOrdinary(Guid id) => !IsReserved(id);

    public static bool IsReserved(Guid id) => id == RootId || id == MainId || id == UnallocatedId;

    /// <summary>
    /// Validates that <paramref name="id"/> may be renamed, retyped, or moved.
    /// The main container is editable but may not leave Root.
    /// </summary>
    public static void EnsureEditable(Guid id)
    {
        if (IsImmutable(id))
        {
            throw new InventoryRuleException(
                id == RootId
                    ? "Root cannot be changed."
                    : "Unallocated cannot be changed.");
        }
    }
}
