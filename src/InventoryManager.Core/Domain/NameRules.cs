using System.Globalization;
using System.Text;

namespace InventoryManager.Core.Domain;

/// <summary>Shared length limits and trimming for user-supplied names.</summary>
public static class NameRules
{
    public const int MaxNodeNameLength = 200;
    public const int MaxTypeNameLength = 100;
    public const int MaxFieldNameLength = 100;
    public const int MaxHelpTextLength = 1000;
    public const int MaxIconLabelLength = 64;

    /// <summary>Longest web user name accepted by the user store and the API.</summary>
    public const int MaxUserNameLength = 100;

    /// <summary>Default maximum length for untrusted text echoed in an error or warning message.</summary>
    public const int DefaultMessageSnippetLength = 80;

    /// <summary>
    /// The replacement <see cref="ToDisplaySafeText"/> stores in place of a
    /// control or format character.
    /// </summary>
    private const char ReplacementCharacter = '\uFFFD';

    public static string NormalizeNodeName(string? name) =>
        Normalize(name, MaxNodeNameLength, "Name");

    public static string NormalizeTypeName(string? name) =>
        Normalize(name, MaxTypeNameLength, "Type name");

    public static string NormalizeFieldName(string? name) =>
        Normalize(name, MaxFieldNameLength, "Field name");

    public static string NormalizeIconLabel(string? label) =>
        Normalize(label, MaxIconLabelLength, "Icon label");

    /// <summary>
    /// A web user name follows the same trimming, length, and control-character
    /// rules as every other user-supplied name. It is normalised to Unicode NFC
    /// first, so two spellings of the same name cannot become two users, and the
    /// stored value is the normalised form. Case-insensitive uniqueness is
    /// enforced by the user service, not here.
    /// </summary>
    public static string NormalizeUserName(string? name) =>
        Normalize(name?.Normalize(NormalizationForm.FormC), MaxUserNameLength, "User name");

    /// <summary>
    /// Builds the default name for a container duplicate. The source name is truncated
    /// when needed so appending the suffix never exceeds the node-name limit.
    /// </summary>
    public static string CreateCopyName(string sourceName)
    {
        const string suffix = " (copy)";
        int keep = MaxNodeNameLength - suffix.Length;
        string baseName = sourceName.Length > keep ? sourceName[..keep] : sourceName;
        return baseName.TrimEnd() + suffix;
    }

    /// <summary>
    /// Truncates a value to the node-name limit at a text-element (code point)
    /// boundary, so a surrogate pair is never split. Used when a value that came
    /// from another field, such as an attachment file name, becomes a node name.
    /// </summary>
    public static string TruncateNodeName(string value) =>
        Truncate(value, MaxNodeNameLength);

    /// <summary>
    /// Truncates a value to the type-name limit at a text-element (code point)
    /// boundary. Used when a name read from a database is snapshotted into a
    /// history row, where the stored column may not enforce its migration length.
    /// </summary>
    public static string TruncateTypeName(string value) =>
        Truncate(value, MaxTypeNameLength);

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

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

    private static string Normalize(string? value, int maxLength, string label)
    {
        string trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new InventoryRuleException($"{label} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new InventoryRuleException($"{label} must be {maxLength} characters or fewer.");
        }

        // Untrusted names must not carry terminal escape sequences into logs,
        // dialogs, or export files.
        if (trimmed.EnumerateRunes().Any(rune => IsUnsafe(rune)))
        {
            throw new InventoryRuleException($"{label} contains control or format characters.");
        }

        return trimmed;
    }

    /// <summary>
    /// Returns <paramref name="value"/> with every control or format character
    /// replaced by U+FFFD, so text that came from a crafted or imported database
    /// cannot carry terminal escapes or bidi overrides into a log, dialog, or the
    /// screen. Unlike <see cref="NormalizeNodeName"/> it never throws, never trims,
    /// and does not enforce a length: callers that store the result bound it
    /// themselves. The result is what must be hashed, so a record and its hash stay
    /// in agreement.
    /// </summary>
    public static string ToDisplaySafeText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        StringBuilder builder = new(value.Length);
        bool replaced = false;

        foreach (Rune rune in value.EnumerateRunes())
        {
            if (IsUnsafe(rune))
            {
                builder.Append(ReplacementCharacter);
                replaced = true;
            }
            else
            {
                builder.Append(rune.ToString());
            }
        }

        // The common case allocates nothing extra: every stored name is already
        // clean because the write paths reject unsafe input.
        return replaced ? builder.ToString() : value;
    }

    /// <summary>
    /// Formats untrusted text for inclusion in an error message or warning:
    /// replaces control and format characters and truncates at a code-point
    /// boundary so long or crafted input cannot flood or spoof messages.
    /// </summary>
    public static string FormatForMessage(string? value, int maxLength = DefaultMessageSnippetLength)
    {
        string safe = ToDisplaySafeText(value);

        if (safe.Length <= maxLength)
        {
            return safe;
        }

        return Truncate(safe, Math.Max(1, maxLength - 1)) + "…";
    }

    private static bool IsUnsafe(Rune rune) =>
        Rune.IsControl(rune) ||
        Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format;
}
