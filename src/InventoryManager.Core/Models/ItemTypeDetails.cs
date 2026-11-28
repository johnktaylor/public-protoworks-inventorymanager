using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

public sealed record ItemTypeDetails(
    Guid Id,
    string Name,
    ItemKind Kind,
    bool IsBuiltIn,
    IReadOnlyList<FieldDefinitionDetails> Fields,
    string? IconKey = null,
    IReadOnlyList<string>? ProfileKeys = null);
