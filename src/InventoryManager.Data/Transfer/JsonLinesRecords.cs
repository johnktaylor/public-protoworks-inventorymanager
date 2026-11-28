using InventoryManager.Core.Domain;

namespace InventoryManager.Data.Transfer;

// Wire records. Property names become camelCase through the serializer options;
// the explicit RecordType keeps the discriminator on every line.

internal sealed record ManifestRecord(
    string RecordType,
    int FormatVersion,
    DateTimeOffset ExportedAt,
    string AppVersion);

internal sealed record ContainerTypeRecord(
    string RecordType,
    Guid Id,
    string Name,
    bool IsBuiltIn,
    bool IsSystem,
    int DisplayOrder,
    string? IconKey);

internal sealed record ItemTypeRecord(
    string RecordType,
    Guid Id,
    string Name,
    ItemKind Kind,
    bool IsBuiltIn,
    int DisplayOrder,
    string? IconKey);

internal sealed record ContainerFieldDefinitionRecord(
    string RecordType,
    Guid Id,
    Guid ContainerTypeId,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText);

internal sealed record ItemFieldDefinitionRecord(
    string RecordType,
    Guid Id,
    Guid ItemTypeId,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText);

internal sealed record ContainerRecord(
    string RecordType,
    Guid Id,
    string Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? Notes = null);

internal sealed record ContainerListItemRecord(
    string RecordType,
    Guid Id,
    Guid ContainerId,
    string Text,
    bool IsChecked,
    int DisplayOrder);

internal sealed record ContainerAttachmentRecord(
    string RecordType,
    Guid Id,
    Guid ContainerId,
    string FileName,
    string? ContentType,
    long Length,
    string Sha256);

internal sealed record ContainerAttachmentChunkRecord(
    string RecordType,
    Guid AttachmentId,
    int Sequence,
    string ContentBase64);

internal sealed record ItemNoteRecord(
    string RecordType,
    Guid ItemId,
    string? Text);

internal sealed record ItemListEntryRecord(
    string RecordType,
    Guid Id,
    Guid ItemId,
    string Text,
    bool IsChecked,
    int DisplayOrder);

internal sealed record ItemAttachmentRecord(
    string RecordType,
    Guid ItemId,
    string FileName,
    string? ContentType,
    long Length,
    string Sha256);

internal sealed record ItemAttachmentChunkRecord(
    string RecordType,
    Guid AttachmentId,
    int Sequence,
    string ContentBase64);

internal sealed record ItemRecord(
    string RecordType,
    Guid Id,
    string Name,
    Guid ItemTypeId,
    Guid ContainerId,
    double Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    double MinimumQuantity = 0);

internal sealed record ContainerFieldValueRecord(
    string RecordType,
    Guid Id,
    Guid ContainerId,
    Guid FieldDefinitionId,
    double? NumberValue,
    string? TextValue);

internal sealed record ItemFieldValueRecord(
    string RecordType,
    Guid Id,
    Guid ItemId,
    Guid FieldDefinitionId,
    double? NumberValue,
    string? TextValue);
