using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>Display choice for an item type's kind.</summary>
public sealed record ItemKindChoice(ItemKind Value, string Name)
{
    /// <summary>
    /// Kinds a user-created type may use. Content kinds (Note, List,
    /// Attachment) are reserved for the built-in types and are never offered
    /// when creating or editing a user-defined type.
    /// </summary>
    public static IReadOnlyList<ItemKindChoice> UserSelectable { get; } =
    [
        new(ItemKind.Food, "Food"),
        new(ItemKind.Equipment, "Equipment"),
    ];

    /// <summary>
    /// Every kind an item can be added with, including the reserved content
    /// leaves. The Add Item flow offers these; the type editor offers
    /// <see cref="UserSelectable"/> only.
    /// </summary>
    public static IReadOnlyList<ItemKindChoice> All { get; } =
    [
        new(ItemKind.Food, "Food"),
        new(ItemKind.Equipment, "Equipment"),
        new(ItemKind.Note, "Note"),
        new(ItemKind.List, "List"),
        new(ItemKind.Attachment, "Attachment"),
    ];

    public bool IsContent => ItemKindRules.IsContent(Value);

    public static ItemKindChoice For(ItemKind value) => All.First(choice => choice.Value == value);
}
