using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>One row in the type editor's list.</summary>
public sealed record TypeListEntry(
    Guid Id,
    string Name,
    string Category,
    bool IsBuiltIn,
    bool IsItemType,
    ItemKind? Kind,
    string IconKey);
