namespace InventoryManager.Core.Domain;

/// <summary>
/// The high-level behaviour of an item type. Expiry matters for food; equipment
/// usually carries a maintenance date instead. Note, List, and Attachment are
/// reserved content kinds: an item of one of those kinds is an ordinary leaf in
/// the tree that carries its content in the matching table.
/// </summary>
public enum ItemKind
{
    Food,
    Equipment,

    /// <summary>A note leaf. Its text lives in <see cref="ItemNote"/>.</summary>
    Note,

    /// <summary>A checklist leaf. Its ordered entries live in <see cref="ItemListEntry"/>.</summary>
    List,

    /// <summary>A file leaf. Its bytes and metadata live in <see cref="ItemAttachment"/>.</summary>
    Attachment,
}

/// <summary>Helpers over <see cref="ItemKind"/>.</summary>
public static class ItemKindRules
{
    /// <summary>
    /// Content kinds are reserved: only the built-in types may use them, and the
    /// type editor never offers them to a user-created type.
    /// </summary>
    public static bool IsContent(ItemKind kind) =>
        kind is ItemKind.Note or ItemKind.List or ItemKind.Attachment;

    /// <summary>Kinds a user-created type may use.</summary>
    public static bool IsUserSelectable(ItemKind kind) => !IsContent(kind);
}
