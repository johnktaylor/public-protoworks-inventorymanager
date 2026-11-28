using InventoryManager.Core.Domain;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// A parsed import source. Both JSONL and external SQLite sources are converted
/// to this shape so they share one validation and write pipeline.
/// </summary>
/// <remarks>
/// <c>Line</c> is the 1-based line of a JSONL record, or 0 for a record read
/// from a SQLite source. It exists so validation can point at the bad line.
/// The document retains every attachment's bytes, so its peak memory is bounded
/// by the import's cumulative attachment budget, not by the number of files.
/// Content rows (notes, checklist entries, attachments) are keyed by the item
/// that owns them; content items themselves are ordinary <see cref="ImportedItem"/>
/// records.
/// </remarks>
internal sealed class ImportDocument
{
    public ManifestInfo? Manifest { get; set; }

    public List<ImportedContainerType> ContainerTypes { get; } = [];

    public List<ImportedItemType> ItemTypes { get; } = [];

    public List<ImportedContainerFieldDefinition> ContainerFieldDefinitions { get; } = [];

    public List<ImportedItemFieldDefinition> ItemFieldDefinitions { get; } = [];

    public List<ImportedContainer> Containers { get; } = [];

    public List<ImportedItemNote> ItemNotes { get; } = [];

    public List<ImportedItemListEntry> ItemListEntries { get; } = [];

    public List<ImportedItem> Items { get; } = [];

    public List<ImportedContainerFieldValue> ContainerFieldValues { get; } = [];

    public List<ImportedItemFieldValue> ItemFieldValues { get; } = [];

    public List<ImportedItemAttachment> ItemAttachments { get; } = [];

    public int DataRecordCount =>
        ContainerTypes.Count +
        ItemTypes.Count +
        ContainerFieldDefinitions.Count +
        ItemFieldDefinitions.Count +
        Containers.Count +
        ItemNotes.Count +
        ItemListEntries.Count +
        Items.Count +
        ContainerFieldValues.Count +
        ItemFieldValues.Count +
        ItemAttachments.Count;
}

internal sealed record ManifestInfo(int FormatVersion, DateTimeOffset ExportedAt, string? AppVersion);

internal sealed record ImportedContainerType(
    Guid Id,
    string Name,
    bool IsBuiltIn,
    bool IsSystem,
    int DisplayOrder,
    int Line,
    string? IconKey = null);

internal sealed record ImportedItemType(
    Guid Id,
    string Name,
    ItemKind Kind,
    bool IsBuiltIn,
    int DisplayOrder,
    int Line,
    string? IconKey = null);

internal sealed record ImportedContainerFieldDefinition(
    Guid Id,
    Guid ContainerTypeId,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText,
    int Line);

internal sealed record ImportedItemFieldDefinition(
    Guid Id,
    Guid ItemTypeId,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText,
    int Line);

internal sealed record ImportedContainer(
    Guid Id,
    string Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int Line);

internal sealed record ImportedItemNote(
    Guid ItemId,
    string? Text,
    int Line);

internal sealed record ImportedItemListEntry(
    Guid Id,
    Guid ItemId,
    string Text,
    bool IsChecked,
    int DisplayOrder,
    int Line);

internal sealed record ImportedItem(
    Guid Id,
    string Name,
    Guid ItemTypeId,
    Guid ContainerId,
    double Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int Line,
    double MinimumQuantity = 0);

internal sealed record ImportedContainerFieldValue(
    Guid Id,
    Guid ContainerId,
    Guid FieldDefinitionId,
    double? NumberValue,
    string? TextValue,
    int Line);

internal sealed record ImportedItemFieldValue(
    Guid Id,
    Guid ItemId,
    Guid FieldDefinitionId,
    double? NumberValue,
    string? TextValue,
    int Line);

/// <summary>
/// Attachment metadata plus the decoded content. <see cref="ItemId"/> is the
/// Attachment item that owns the bytes. <see cref="Content"/> is filled after
/// the chunk records are read; the validator checks it against the declared
/// length and hash before anything is written.
/// </summary>
internal sealed class ImportedItemAttachment
{
    public ImportedItemAttachment(
        Guid itemId,
        string fileName,
        string? contentType,
        long length,
        string sha256,
        int line)
    {
        ItemId = itemId;
        FileName = fileName;
        ContentType = contentType;
        Length = length;
        Sha256 = sha256;
        Line = line;
    }

    public Guid ItemId { get; }

    public string FileName { get; }

    public string? ContentType { get; }

    public long Length { get; }

    public string Sha256 { get; }

    public int Line { get; }

    public byte[]? Content { get; set; }
}
