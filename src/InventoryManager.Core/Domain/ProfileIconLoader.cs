using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Loads and strictly validates monochrome path-only icon JSON definitions
/// from profile <c>icons/</c> folders.
/// </summary>
public static class ProfileIconLoader
{
    public const int MaxIconFileBytes = 8 * 1024;
    public const int MaxIconPathLength = 4_096;
    public const int MaxPathCommands = 256;
    public const int MaxNumberTokenLength = 16;
    public const double MaxCoordinateValue = 1024.0;
    public const int MaxIconsPerProfile = 200;
    public const int MaxTotalExternalIcons = 500;
    public const int ExpectedIconViewBox = 24;
    public const int MinKeywordLength = 2;
    public const int MaxKeywordLength = 64;
    public const int MaxKeywordsPerIcon = 32;
    public const int MinKeywordPriority = -100;
    public const int MaxKeywordPriority = 100;
    public const int MaxTotalExternalKeywords = 2_000;

    private static readonly JsonSerializerOptions _serializerOptions = CreateSerializerOptions();

    /// <summary>
    /// Parses and strictly validates one path-only icon JSON file. Built-in
    /// icons use their bare stem key; external profile icons are namespaced as
    /// <c>&lt;profileKey&gt;/&lt;iconStem&gt;</c>.
    /// </summary>
    public static ProfileIconDefinition LoadFromJson(
        string iconStem,
        string json,
        string profileKey,
        bool isBuiltIn = false)
    {
        ArgumentNullException.ThrowIfNull(json);

        string normalizedProfileKey = InventoryProfileLoader.NormalizeProfileKey(profileKey);
        string normalizedStem = InventoryProfileLoader.NormalizeProfileKey(iconStem);
        string canonicalKey = isBuiltIn
            ? normalizedStem
            : $"{normalizedProfileKey}/{normalizedStem}";

        if (canonicalKey.Length > TypeIconKeys.MaxLength)
        {
            throw new InventoryRuleException(
                $"Icon key '{NameRules.FormatForMessage(canonicalKey)}' must be " +
                $"{TypeIconKeys.MaxLength} characters or fewer.");
        }

        int byteCount = Encoding.UTF8.GetByteCount(json);

        if (byteCount == 0)
        {
            throw new InventoryRuleException($"Icon definition '{canonicalKey}' JSON is empty.");
        }

        if (byteCount > MaxIconFileBytes)
        {
            throw new InventoryRuleException(
                $"Icon definition '{canonicalKey}' exceeds the {MaxIconFileBytes} byte size limit.");
        }

        IconDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<IconDocument>(json, _serializerOptions);
        }
        catch (JsonException)
        {
            throw new InventoryRuleException(
                $"Icon definition '{canonicalKey}' is not valid JSON or contains unsupported fields.");
        }

        if (document is null)
        {
            throw new InventoryRuleException(
                $"Icon definition '{canonicalKey}' JSON must be an object.");
        }

        string label = NameRules.NormalizeIconLabel(document.Label);
        int viewBox = document.ViewBox ?? ExpectedIconViewBox;

        if (viewBox != ExpectedIconViewBox)
        {
            throw new InventoryRuleException(
                $"Icon '{canonicalKey}' must use viewBox {ExpectedIconViewBox}.");
        }

        string pathData = ValidatePathData(document.Path, canonicalKey);
        string? pluralPathData = document.PluralPath is null
            ? null
            : ValidatePathData(document.PluralPath, canonicalKey);
        int keywordPriority = ValidateKeywordPriority(document.KeywordPriority, canonicalKey);
        string[] keywords = ValidateKeywords(document.Keywords, canonicalKey);

        return new ProfileIconDefinition(
            canonicalKey,
            label,
            viewBox,
            pathData,
            normalizedProfileKey,
            isBuiltIn,
            pluralPathData,
            keywords,
            keywordPriority);
    }

    private static int ValidateKeywordPriority(int? rawPriority, string iconKey)
    {
        int priority = rawPriority ?? 0;
        if (priority < MinKeywordPriority || priority > MaxKeywordPriority)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' keywordPriority must be between {MinKeywordPriority} and {MaxKeywordPriority}.");
        }

        return priority;
    }

    private static string[] ValidateKeywords(List<string?>? rawKeywords, string iconKey)
    {
        if (rawKeywords is null || rawKeywords.Count == 0)
        {
            return [];
        }

        if (rawKeywords.Count > MaxKeywordsPerIcon)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' defines more than {MaxKeywordsPerIcon} keywords.");
        }

        List<string> validated = new(rawKeywords.Count);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string? rawKeyword in rawKeywords)
        {
            string trimmed = rawKeyword?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' contains an empty or whitespace keyword.");
            }

            if (!string.Equals(NameRules.ToDisplaySafeText(trimmed), trimmed, StringComparison.Ordinal))
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' keyword contains control or format characters.");
            }

            if (trimmed.Length < MinKeywordLength || trimmed.Length > MaxKeywordLength)
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' keyword '{NameRules.FormatForMessage(trimmed)}' must be between " +
                    $"{MinKeywordLength} and {MaxKeywordLength} characters.");
            }

            if (!trimmed.Any(char.IsLetterOrDigit))
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' keyword '{NameRules.FormatForMessage(trimmed)}' must contain a letter or digit.");
            }

            if (!seen.Add(trimmed))
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' defines duplicate keyword '{NameRules.FormatForMessage(trimmed)}'.");
            }

            validated.Add(trimmed);
        }

        return validated.ToArray();
    }

    private static string ValidatePathData(string? value, string iconKey)
    {
        string trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new InventoryRuleException($"Icon '{iconKey}' path is required.");
        }

        if (trimmed.Length > MaxIconPathLength)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path must be {MaxIconPathLength} characters or fewer.");
        }

        if (trimmed[0] is not ('M' or 'm'))
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path must start with a moveto command ('M' or 'm').");
        }

        bool hasDigit = false;

        foreach (char character in trimmed)
        {
            if (character is >= '0' and <= '9')
            {
                hasDigit = true;
                continue;
            }

            if (!IsAllowedPathCharacter(character))
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' path contains unsupported characters.");
            }
        }

        if (!hasDigit)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path must contain coordinate digits.");
        }

        ValidatePathGrammar(trimmed, iconKey);
        return trimmed;
    }

    private static void ValidatePathGrammar(string path, string iconKey)
    {
        int index = 0;
        int length = path.Length;
        int commandCount = 0;

        while (index < length)
        {
            SkipWhitespace(path, ref index);
            if (index >= length)
            {
                break;
            }

            char command = path[index];
            int argCount = GetCommandArgumentCount(command);
            if (argCount < 0)
            {
                throw new InventoryRuleException(
                    $"Icon '{iconKey}' path has invalid SVG path syntax.");
            }

            index++;

            if (argCount == 0)
            {
                IncrementCommandCount(ref commandCount, iconKey);
                SkipWhitespace(path, ref index);

                if (index < length && GetCommandArgumentCount(path[index]) < 0)
                {
                    throw new InventoryRuleException(
                        $"Icon '{iconKey}' path has unexpected arguments after '{command}'.");
                }

                continue;
            }

            bool firstSegment = true;

            while (true)
            {
                IncrementCommandCount(ref commandCount, iconKey);

                if (firstSegment)
                {
                    SkipWhitespace(path, ref index);
                    if (index < length && path[index] == ',')
                    {
                        throw new InventoryRuleException(
                            $"Icon '{iconKey}' path has an unexpected comma after '{command}'.");
                    }
                }
                else
                {
                    SkipOptionalCommaSeparator(path, ref index);
                }

                for (int arg = 0; arg < argCount; arg++)
                {
                    if (arg > 0)
                    {
                        SkipOptionalCommaSeparator(path, ref index);
                    }

                    if ((command is 'A' or 'a') && (arg is 3 or 4))
                    {
                        ReadArcFlag(path, ref index, iconKey);
                    }
                    else
                    {
                        ReadValidatedNumber(path, ref index, iconKey);
                    }
                }

                firstSegment = false;

                int probe = index;
                SkipWhitespace(path, ref probe);
                if (probe >= length || GetCommandArgumentCount(path[probe]) >= 0)
                {
                    index = probe;
                    break;
                }
            }
        }
    }

    private static void IncrementCommandCount(ref int commandCount, string iconKey)
    {
        commandCount++;
        if (commandCount > MaxPathCommands)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path exceeds the limit of {MaxPathCommands} path segments.");
        }
    }

    private static void ReadArcFlag(string path, ref int index, string iconKey)
    {
        if (index >= path.Length || path[index] is not ('0' or '1'))
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path has an invalid arc flag; expected '0' or '1'.");
        }

        index++;
    }

    private static void ReadValidatedNumber(string path, ref int index, string iconKey)
    {
        int start = index;
        int length = path.Length;

        if (index < length && path[index] is '+' or '-')
        {
            index++;
        }

        bool hasDigit = false;
        while (index < length && path[index] is >= '0' and <= '9')
        {
            hasDigit = true;
            index++;
        }

        if (index < length && path[index] == '.')
        {
            index++;
            while (index < length && path[index] is >= '0' and <= '9')
            {
                hasDigit = true;
                index++;
            }
        }

        int tokenLength = index - start;
        if (!hasDigit || tokenLength == 0)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path has an invalid or missing numeric parameter.");
        }

        if (tokenLength > MaxNumberTokenLength)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path contains a coordinate token longer than {MaxNumberTokenLength} characters.");
        }

        ReadOnlySpan<char> token = path.AsSpan(start, tokenLength);
        if (!double.TryParse(
                token,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out double value) ||
            !double.IsFinite(value) ||
            Math.Abs(value) > MaxCoordinateValue)
        {
            throw new InventoryRuleException(
                $"Icon '{iconKey}' path contains an out-of-range coordinate value.");
        }
    }

    private static void SkipWhitespace(string path, ref int index)
    {
        while (index < path.Length && IsAsciiWhitespace(path[index]))
        {
            index++;
        }
    }

    private static void SkipOptionalCommaSeparator(string path, ref int index)
    {
        SkipWhitespace(path, ref index);
        if (index < path.Length && path[index] == ',')
        {
            index++;
            SkipWhitespace(path, ref index);
        }
    }

    private static int GetCommandArgumentCount(char command) => command switch
    {
        'Z' or 'z' => 0,
        'H' or 'h' or 'V' or 'v' => 1,
        'M' or 'm' or 'L' or 'l' or 'T' or 't' => 2,
        'S' or 's' or 'Q' or 'q' => 4,
        'C' or 'c' => 6,
        'A' or 'a' => 7,
        _ => -1,
    };

    private static bool IsAsciiWhitespace(char character) =>
        character is ' ' or '\t' or '\r' or '\n';

    private static bool IsAllowedPathCharacter(char character) => character switch
    {
        'M' or 'm' or 'L' or 'l' or 'H' or 'h' or 'V' or 'v' or
        'C' or 'c' or 'S' or 's' or 'Q' or 'q' or 'T' or 't' or
        'A' or 'a' or 'Z' or 'z' or
        '.' or '-' or '+' or ',' or
        ' ' or '\t' or '\r' or '\n' => true,
        _ => false,
    };

    private static JsonSerializerOptions CreateSerializerOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    private sealed class IconDocument
    {
        public string? Label { get; init; }

        public int? ViewBox { get; init; }

        public string? Path { get; init; }

        public string? PluralPath { get; init; }

        public List<string?>? Keywords { get; init; }

        public int? KeywordPriority { get; init; }
    }
}
