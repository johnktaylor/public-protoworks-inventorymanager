namespace InventoryManager.Core.Domain;

/// <summary>
/// The file content of an Attachment item. An Attachment item owns at most one
/// row; the row cascades with the item. <see cref="FileName"/> is a display
/// label only and is never used as a path; <see cref="Content"/> holds the exact
/// bytes.
/// </summary>
public sealed class ItemAttachment
{
    /// <summary>Primary key and foreign key to the owning Attachment item.</summary>
    public Guid ItemId { get; set; }

    public string FileName { get; set; } = string.Empty;

    /// <summary>Optional display metadata; never trusted for behaviour.</summary>
    public string? ContentType { get; set; }

    /// <summary>Number of bytes in <see cref="Content"/>.</summary>
    public long Length { get; set; }

    /// <summary>Lowercase hexadecimal SHA-256 of <see cref="Content"/>.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public byte[] Content { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Item? Item { get; set; }
}
