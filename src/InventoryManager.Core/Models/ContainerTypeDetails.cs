namespace InventoryManager.Core.Models;

public sealed record ContainerTypeDetails(
    Guid Id,
    string Name,
    bool IsBuiltIn,
    bool IsSystem,
    IReadOnlyList<FieldDefinitionDetails> Fields,
    string? IconKey = null,
    IReadOnlyList<string>? ProfileKeys = null);
