namespace InventoryManager.Core.Domain;

/// <summary>
/// A container type. Types are data, not C# classes: users can create their
/// own, and no code path may depend on a specific type existing.
/// </summary>
public sealed class ContainerType
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The user-selected icon key; null uses the name-based fallback.</summary>
    public string? IconKey { get; set; }

    /// <summary>Seeded types cannot be deleted.</summary>
    public bool IsBuiltIn { get; set; }

    /// <summary>Reserved system type (Root, Unallocated); never user-selectable.</summary>
    public bool IsSystem { get; set; }

    public int DisplayOrder { get; set; }

    public ICollection<ContainerFieldDefinition> FieldDefinitions { get; set; } =
        new List<ContainerFieldDefinition>();
}
