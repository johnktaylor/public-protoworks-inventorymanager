using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Limits and normalisation for the content an item can carry: note text,
/// checklist entries on a List item, and file attachments on an Attachment item.
/// The limits live here so the database schema, the JSON Lines format, the MCP
/// tools, and the desktop UI all cite one source.
/// </summary>
/// <remarks>
/// A container may hold at most 50 Note items, 50 List items, and 50 Attachment
/// items directly. A List item may hold at most 200 entries. These caps keep one
/// container from accumulating an unbounded number of content leaves. The
/// per-container attachment byte and count caps count the direct child
/// Attachment items; the database cap counts every Attachment item.
/// </remarks>
public static class ItemContentRules
{
    public const int MaxNotesLength = 32_768;

    public const int MaxListItemTextLength = 1_000;

    /// <summary>Entries allowed on one List item.</summary>
    public const int MaxListEntriesPerListItem = 200;

    /// <summary>Note items allowed directly under one container.</summary>
    public const int MaxNoteItemsPerContainer = 50;

    /// <summary>List items allowed directly under one container.</summary>
    public const int MaxListItemsPerContainer = 50;

    /// <summary>Attachment items allowed directly under one container.</summary>
    public const int MaxAttachmentsPerContainer = 50;

    /// <summary>Largest single attachment, in bytes.</summary>
    public const long MaxAttachmentBytes = 10L * 1024 * 1024;

    public const long MaxAttachmentBytesPerContainer = 100L * 1024 * 1024;

    public const long MaxAttachmentBytesPerDatabase = 256L * 1024 * 1024;

    public const int MaxAttachmentFileNameLength = 255;

    public const int MaxAttachmentContentTypeLength = 200;

    /// <summary>Longest file name quoted in an error message, before truncation.</summary>
    public const int MaxFileNameInMessageLength = 64;

    private const string FallbackAttachmentFileName = "attachment";

    /// <summary>
    /// A fixed invalid set rather than <see cref="Path.GetInvalidFileNameChars"/>,
    /// so the same display label is produced on every platform. Windows device
    /// names and a few path-only characters are handled separately below.
    /// </summary>
    private static readonly char[] InvalidAttachmentFileNameCharacters =
        ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>
    /// Zero-width joiner. It is a format character but it is also what makes an
    /// emoji sequence such as a family render as one glyph, so it is kept while
    /// other format controls (bidi overrides and the like) are stripped.
    /// </summary>
    private const char ZeroWidthJoiner = '\u200D';

    private static readonly string[] ReservedDeviceNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    /// <summary>
    /// A small extension map for the optional content type. The value is display
    /// metadata only and is never trusted for behaviour; an unknown extension
    /// simply yields <c>null</c>.
    /// </summary>
    private static readonly Dictionary<string, string> ContentTypesByExtension =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".txt"] = "text/plain",
            [".csv"] = "text/csv",
            [".md"] = "text/markdown",
            [".json"] = "application/json",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".heic"] = "image/heic",
            [".zip"] = "application/zip",
            [".gz"] = "application/gzip",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".xls"] = "application/vnd.ms-excel",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        };

    /// <summary>
    /// Note text is optional. A whitespace-only value is stored as <c>null</c>,
    /// and trailing whitespace is removed while internal newlines and leading
    /// indentation are kept. This applies to the text of a Note item.
    /// </summary>
    public static string? NormalizeNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        string trimmed = notes.TrimEnd();

        if (trimmed.Length > MaxNotesLength)
        {
            throw new InventoryRuleException(
                $"Notes must be {MaxNotesLength} characters or fewer.");
        }

        return trimmed;
    }

    /// <summary>Checklist entry text on a List item is trimmed and required.</summary>
    public static string NormalizeListItemText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InventoryRuleException("Checklist entries need some text.");
        }

        string trimmed = text.Trim();

        if (trimmed.Length > MaxListItemTextLength)
        {
            throw new InventoryRuleException(
                $"Checklist entries must be {MaxListItemTextLength} characters or fewer.");
        }

        return trimmed;
    }

    /// <summary>
    /// Reduces a user-chosen file name to a display label. The result is never
    /// used as a path: the attachment's bytes live in the database, so only the
    /// name is kept. Directory components are dropped, characters that are
    /// invalid on any supported platform are removed, and a reserved or
    /// ambiguous name becomes <c>attachment</c>. The rule is the same on every
    /// platform, so an export made on Linux imports on Windows and vice versa.
    /// </summary>
    public static string NormalizeAttachmentFileName(string? fileName)
    {
        string candidate = string.IsNullOrWhiteSpace(fileName) ? string.Empty : fileName;

        // Treat both separators as separators on every platform, so a name
        // captured on Windows is reduced the same way on Linux and vice versa.
        int separatorIndex = candidate.LastIndexOfAny(['/', '\\']);

        if (separatorIndex >= 0)
        {
            candidate = candidate[(separatorIndex + 1)..];
        }

        StringBuilder builder = new(candidate.Length);

        foreach (Rune rune in candidate.EnumerateRunes())
        {
            if (Rune.IsControl(rune) ||
                (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format && rune.Value != ZeroWidthJoiner))
            {
                continue;
            }

            if (rune.Value <= char.MaxValue &&
                Array.IndexOf(InvalidAttachmentFileNameCharacters, (char)rune.Value) >= 0)
            {
                continue;
            }

            builder.Append(rune.ToString());
        }

        string normalized = builder.ToString().Trim();

        if (normalized.Length == 0 ||
            normalized is "." or ".." ||
            IsReservedDeviceName(normalized))
        {
            return FallbackAttachmentFileName;
        }

        return TruncateAttachmentFileName(normalized);
    }

    /// <summary>
    /// Text safe to place in an error message. Import errors echo a name that
    /// came from an untrusted file or database, so control and format characters
    /// are replaced with a space (they would otherwise reach a terminal as escape
    /// sequences) and a very long value is truncated. The result is display text
    /// only and is never a path.
    /// </summary>
    public static string FormatForMessage(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "(unnamed)";
        }

        StringBuilder builder = new(MaxFileNameInMessageLength + 3);
        int length = 0;

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (length >= MaxFileNameInMessageLength)
            {
                builder.Append("...");
                break;
            }

            bool isUnsafe = Rune.IsControl(rune) ||
                            Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format;
            builder.Append(isUnsafe ? " " : rune.ToString());
            length++;
        }

        return builder.ToString();
    }

    private static bool IsReservedDeviceName(string fileName)
    {
        int dotIndex = fileName.IndexOf('.');
        string stem = dotIndex >= 0 ? fileName[..dotIndex] : fileName;

        return ReservedDeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Truncates at a text-element (code point) boundary and keeps the extension,
    /// so a surrogate pair is never split and a display name stays useful.
    /// </summary>
    private static string TruncateAttachmentFileName(string fileName)
    {
        if (fileName.Length <= MaxAttachmentFileNameLength)
        {
            return fileName;
        }

        string extension = Path.GetExtension(fileName);

        if (extension.Length >= MaxAttachmentFileNameLength)
        {
            extension = string.Empty;
        }

        int stemLimit = MaxAttachmentFileNameLength - extension.Length;
        string stem = extension.Length == 0 ? fileName : fileName[..^extension.Length];
        string truncatedStem = TruncateToTextElements(stem, stemLimit);
        string result = truncatedStem + extension;

        return result.Length == 0 ? FallbackAttachmentFileName : result;
    }

    private static string TruncateToTextElements(string value, int maxLength)
    {
        StringBuilder builder = new(maxLength);
        int length = 0;

        foreach (Rune rune in value.EnumerateRunes())
        {
            int runeLength = rune.Utf16SequenceLength;

            if (length + runeLength > maxLength)
            {
                break;
            }

            builder.Append(rune.ToString());
            length += runeLength;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Trims an optional content type and bounds its length. A missing value is
    /// left as <c>null</c>; control characters are rejected because this value is
    /// display metadata that may be written to a log or a header-like field.
    /// </summary>
    public static string? NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return null;
        }

        string trimmed = contentType.Trim();

        if (trimmed.Length > MaxAttachmentContentTypeLength)
        {
            throw new InventoryRuleException(
                $"An attachment's content type must be {MaxAttachmentContentTypeLength} characters or fewer.");
        }

        if (trimmed.Any(char.IsControl))
        {
            throw new InventoryRuleException(
                "An attachment's content type cannot contain control characters.");
        }

        return trimmed;
    }

    /// <summary>Best-effort content type for a file name; display metadata only.</summary>
    public static string? DetectContentType(string fileName) =>
        ContentTypesByExtension.TryGetValue(Path.GetExtension(fileName), out string? contentType)
            ? contentType
            : null;

    /// <summary>Rejects an empty or oversized attachment before it is stored.</summary>
    public static void ValidateAttachmentLength(long length)
    {
        if (length <= 0)
        {
            throw new InventoryRuleException("An attachment must not be empty.");
        }

        if (length > MaxAttachmentBytes)
        {
            throw new InventoryRuleException(
                $"An attachment must be {FormatBytes(MaxAttachmentBytes)} or smaller.");
        }
    }

    public static bool IsSha256Hex(string? value) =>
        value is { Length: 64 } && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Lowercase hexadecimal SHA-256 of the exact bytes that are stored.</summary>
    public static string ComputeSha256(ReadOnlySpan<byte> content) =>
        Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>A compact size for messages and the UI, for example <c>12.3 KiB</c>.</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double value = bytes;
        string[] units = ["KiB", "MiB", "GiB"];
        int unitIndex = -1;

        do
        {
            value /= 1024;
            unitIndex++;
        }
        while (value >= 1024 && unitIndex < units.Length - 1);

        return $"{value:0.#} {units[unitIndex]}";
    }
}
