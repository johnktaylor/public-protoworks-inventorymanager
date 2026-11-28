using InventoryManager.Core.Domain;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Explicit resource budgets for an import source. They are checked while
/// streaming (or by counting rows before materialising an external database), so
/// a hostile file is rejected before it can exhaust memory. Tests override them
/// with small values; the defaults are the documented limits.
/// </summary>
/// <remarks>
/// The source-file budget is 512 MiB because attachments travel base64-encoded:
/// 256 MiB of attachment bytes becomes roughly 342 MiB of text, and the rest of
/// the snapshot still needs headroom. The cumulative text budget matches the
/// source-file budget: decoded text cannot be larger than the source file, so a
/// legal source must never be rejected because of its notes or checklist text.
/// <see cref="MaxAttachmentBytes"/> matches the runtime database-wide cap so an
/// import can never create data the app would refuse to write.
/// </remarks>
public sealed record ImportLimits
{
    public const int DefaultMaxSourceFileBytes = 512 * 1024 * 1024;
    public const int DefaultMaxRecords = 200_000;
    public const long DefaultMaxCumulativeTextBytes = 512L * 1024 * 1024;
    public const int DefaultMaxExternalRows = 200_000;
    public const int DefaultMaxStringValueLength = FieldValueRules.MaxStringValueLength;
    public const int DefaultMaxTextValueLength = FieldValueRules.MaxTextValueLength;

    /// <summary>Total decoded attachment bytes a single import may write.</summary>
    public const long DefaultMaxAttachmentBytes = ItemContentRules.MaxAttachmentBytesPerDatabase;

    public static ImportLimits Default { get; } = new();

    public int MaxSourceFileBytes { get; init; } = DefaultMaxSourceFileBytes;

    public int MaxRecords { get; init; } = DefaultMaxRecords;

    public long MaxCumulativeTextBytes { get; init; } = DefaultMaxCumulativeTextBytes;

    public int MaxExternalRows { get; init; } = DefaultMaxExternalRows;

    public int MaxStringValueLength { get; init; } = DefaultMaxStringValueLength;

    public int MaxTextValueLength { get; init; } = DefaultMaxTextValueLength;

    public long MaxAttachmentBytes { get; init; } = DefaultMaxAttachmentBytes;

    public string FileSizeLimitText => FormatBytes(MaxSourceFileBytes);

    public string TextBudgetText => FormatBytes(MaxCumulativeTextBytes);

    public string AttachmentBudgetText => FormatBytes(MaxAttachmentBytes);

    private static string FormatBytes(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / (1024 * 1024)} MiB"
        : $"{bytes} bytes";
}
