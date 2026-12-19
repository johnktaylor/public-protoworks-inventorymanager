using System.Diagnostics.CodeAnalysis;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Holds the loaded inventory management profiles, their merged type definitions,
/// and their monochrome icon definitions. Built-in profiles are loaded from
/// embedded profile folders; optional external profile folders can be merged
/// from a user directory without altering built-in identities.
/// </summary>
public sealed class InventoryProfileCatalog : IInventoryProfileCatalog
{
    private readonly Dictionary<string, InventoryProfileSummary> _profilesByKey;
    private readonly Dictionary<string, ProfileIconDefinition> _iconsByKey;
    private readonly Dictionary<Guid, IReadOnlyList<string>> _itemTypeProfileKeys;
    private readonly Dictionary<Guid, IReadOnlyList<string>> _containerTypeProfileKeys;
    private readonly Dictionary<string, string> _itemIconKeysByName;
    private readonly Dictionary<string, string> _containerIconKeysByName;
    private readonly KeywordRule[] _keywordRules;

    private InventoryProfileCatalog(
        IReadOnlyList<InventoryProfileSummary> profiles,
        IReadOnlyList<ProfileItemTypeDefinition> itemTypes,
        IReadOnlyList<ProfileContainerTypeDefinition> containerTypes,
        IReadOnlyList<ProfileIconDefinition> icons,
        IReadOnlyList<string> loadWarnings)
    {
        Profiles = profiles;
        ItemTypes = itemTypes;
        ContainerTypes = containerTypes;
        Icons = icons;
        LoadWarnings = loadWarnings;

        _profilesByKey = profiles.ToDictionary(profile => profile.Key, StringComparer.Ordinal);
        _iconsByKey = icons.ToDictionary(icon => icon.Key, StringComparer.Ordinal);
        _itemTypeProfileKeys = itemTypes.ToDictionary(type => type.Id, type => type.ProfileKeys);
        _containerTypeProfileKeys = containerTypes.ToDictionary(type => type.Id, type => type.ProfileKeys);

        _itemIconKeysByName = BuildIconKeysByName(
            itemTypes,
            static type => type.Name,
            static type => type.IconKey,
            static type => type.IsBuiltIn,
            static type => type.Aliases);

        _containerIconKeysByName = BuildIconKeysByName(
            containerTypes,
            static type => type.Name,
            static type => type.IconKey,
            static type => type.IsBuiltIn,
            static type => type.Aliases);

        _keywordRules = CompileKeywordRules(icons, _profilesByKey);
    }

    private static Dictionary<string, string> BuildIconKeysByName<TType>(
        IReadOnlyList<TType> types,
        Func<TType, string> getName,
        Func<TType, string?> getIconKey,
        Func<TType, bool> getIsBuiltIn,
        Func<TType, IReadOnlyList<string>?> getAliases)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> builtInCanonicalNames = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> allCanonicalNames = new(StringComparer.OrdinalIgnoreCase);

        foreach (TType type in types)
        {
            string name = getName(type);
            allCanonicalNames.Add(name);
            if (getIsBuiltIn(type))
            {
                builtInCanonicalNames.Add(name);
            }
        }

        // Pass 1: Built-in canonical names.
        foreach (TType type in types)
        {
            if (getIsBuiltIn(type) && getIconKey(type) is string iconKey)
            {
                result.TryAdd(getName(type), iconKey);
            }
        }

        // Pass 2: Built-in aliases (never shadow any built-in canonical name).
        foreach (TType type in types)
        {
            if (getIsBuiltIn(type) && getIconKey(type) is string iconKey && getAliases(type) is { } aliases)
            {
                foreach (string alias in aliases)
                {
                    if (!builtInCanonicalNames.Contains(alias))
                    {
                        result.TryAdd(alias, iconKey);
                    }
                }
            }
        }

        // Pass 3: External canonical names.
        foreach (TType type in types)
        {
            if (!getIsBuiltIn(type) && getIconKey(type) is string iconKey)
            {
                result.TryAdd(getName(type), iconKey);
            }
        }

        // Pass 4: External aliases (never shadow any canonical name).
        foreach (TType type in types)
        {
            if (!getIsBuiltIn(type) && getIconKey(type) is string iconKey && getAliases(type) is { } aliases)
            {
                foreach (string alias in aliases)
                {
                    if (!allCanonicalNames.Contains(alias))
                    {
                        result.TryAdd(alias, iconKey);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>The immutable built-in catalog loaded from embedded profile folders.</summary>
    public static InventoryProfileCatalog BuiltIn { get; } =
        FromDefinitions(InventoryProfileLoader.LoadEmbeddedProfiles(), throwOnConflict: true);

    public IReadOnlyList<InventoryProfileSummary> Profiles { get; }

    public IReadOnlyList<ProfileItemTypeDefinition> ItemTypes { get; }

    public IReadOnlyList<ProfileContainerTypeDefinition> ContainerTypes { get; }

    public IReadOnlyList<ProfileIconDefinition> Icons { get; }

    public IReadOnlyList<string> LoadWarnings { get; }

    /// <summary>
    /// Creates a catalog combining the embedded built-in profiles with any valid
    /// external profile folders in <paramref name="externalProfilesDirectory"/>.
    /// Invalid or conflicting external folders are skipped safely and recorded in
    /// <see cref="LoadWarnings"/>.
    /// </summary>
    public static InventoryProfileCatalog Create(string? externalProfilesDirectory = null)
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();

        if (string.IsNullOrWhiteSpace(externalProfilesDirectory))
        {
            return FromDefinitions(embedded, throwOnConflict: true);
        }

        IReadOnlyList<InventoryProfileDefinition> external = InventoryProfileLoader.LoadFromDirectory(
            externalProfilesDirectory,
            out IReadOnlyList<string> warnings,
            throwOnInvalid: false);

        List<InventoryProfileDefinition> combined = [.. embedded, .. external];
        return FromDefinitions(combined, throwOnConflict: false, initialWarnings: warnings);
    }

    /// <summary>Builds a catalog from explicit profile definitions.</summary>
    public static InventoryProfileCatalog FromDefinitions(
        IEnumerable<InventoryProfileDefinition> definitions,
        bool throwOnConflict = true,
        IEnumerable<string>? initialWarnings = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        List<string> warnings = initialWarnings is null ? [] : [.. initialWarnings];
        List<InventoryProfileSummary> profiles = [];
        HashSet<string> seenProfileKeys = new(StringComparer.Ordinal);

        // Built-in profiles always take priority over external profiles so a user
        // folder cannot shadow a built-in profile, built-in icon, or built-in fields.
        List<InventoryProfileDefinition> ordered = definitions
            .OrderByDescending(profile => profile.IsBuiltIn)
            .ThenBy(profile => profile.DisplayOrder)
            .ThenBy(profile => profile.Key, StringComparer.Ordinal)
            .ToList();

        List<MutableItemType> itemTypeList = [];
        Dictionary<string, MutableItemType> itemTypesByName = new(StringComparer.OrdinalIgnoreCase);

        List<MutableContainerType> containerTypeList = [];
        Dictionary<string, MutableContainerType> containerTypesByName = new(StringComparer.OrdinalIgnoreCase);

        List<ProfileIconDefinition> iconList = [];
        Dictionary<string, ProfileIconDefinition> iconsByKey = new(StringComparer.Ordinal);

        int totalExternalTypes = 0;
        int totalExternalFields = 0;
        int totalExternalIcons = 0;
        int totalExternalKeywords = 0;

        foreach (InventoryProfileDefinition profile in ordered)
        {
            if (seenProfileKeys.Contains(profile.Key))
            {
                string message = $"Duplicate profile key '{profile.Key}' was ignored.";
                if (throwOnConflict || profile.IsBuiltIn)
                {
                    throw new InventoryRuleException(message);
                }

                warnings.Add(message);
                continue;
            }

            if (!profile.IsBuiltIn)
            {
                int profileTypes = InventoryProfileLoader.CountTypes(profile);
                int profileFields = InventoryProfileLoader.CountFields(profile);
                int profileIcons = profile.Icons.Count;
                int profileKeywords = InventoryProfileLoader.CountKeywords(profile);

                if (totalExternalTypes + profileTypes > InventoryProfileLoader.MaxTotalExternalTypes)
                {
                    string message =
                        $"External profiles exceed the cumulative limit of {InventoryProfileLoader.MaxTotalExternalTypes} types.";
                    if (throwOnConflict)
                    {
                        throw new InventoryRuleException(message);
                    }

                    warnings.Add($"Skipped profile '{profile.Key}': {message}");
                    continue;
                }

                if (totalExternalFields + profileFields > InventoryProfileLoader.MaxTotalExternalFields)
                {
                    string message =
                        $"External profiles exceed the cumulative limit of {InventoryProfileLoader.MaxTotalExternalFields} fields.";
                    if (throwOnConflict)
                    {
                        throw new InventoryRuleException(message);
                    }

                    warnings.Add($"Skipped profile '{profile.Key}': {message}");
                    continue;
                }

                if (totalExternalIcons + profileIcons > ProfileIconLoader.MaxTotalExternalIcons)
                {
                    string message =
                        $"External profiles exceed the cumulative limit of {ProfileIconLoader.MaxTotalExternalIcons} icons.";
                    if (throwOnConflict)
                    {
                        throw new InventoryRuleException(message);
                    }

                    warnings.Add($"Skipped profile '{profile.Key}': {message}");
                    continue;
                }

                if (profileKeywords > ProfileIconLoader.MaxTotalExternalKeywords - totalExternalKeywords)
                {
                    string message =
                        $"External profiles exceed the cumulative limit of {ProfileIconLoader.MaxTotalExternalKeywords} keywords.";
                    if (throwOnConflict)
                    {
                        throw new InventoryRuleException(message);
                    }

                    warnings.Add($"Skipped profile '{profile.Key}': {message}");
                    continue;
                }
            }

            // Validate the entire profile for kind and icon conflicts before mutating
            // the merged catalog, so a rejected external profile leaves no partial state.
            string? conflictMessage = FindKindConflict(profile, itemTypesByName)
                ?? FindIconConflict(profile, iconsByKey);
            if (conflictMessage is not null)
            {
                if (throwOnConflict || profile.IsBuiltIn)
                {
                    throw new InventoryRuleException(conflictMessage);
                }

                warnings.Add($"Skipped profile '{profile.Key}': {conflictMessage}");
                continue;
            }

            if (!profile.IsBuiltIn)
            {
                totalExternalTypes += InventoryProfileLoader.CountTypes(profile);
                totalExternalFields += InventoryProfileLoader.CountFields(profile);
                totalExternalIcons += profile.Icons.Count;
                totalExternalKeywords += InventoryProfileLoader.CountKeywords(profile);
            }

            seenProfileKeys.Add(profile.Key);
            profiles.Add(new InventoryProfileSummary(
                profile.Key,
                profile.Name,
                profile.Description,
                profile.DisplayOrder,
                profile.IsBuiltIn));

            foreach (ProfileIconDefinition icon in profile.Icons)
            {
                iconsByKey[icon.Key] = icon;
                iconList.Add(icon);
            }

            foreach (ProfileItemTypeDefinition itemType in profile.ItemTypes)
            {
                if (itemTypesByName.TryGetValue(itemType.Name, out MutableItemType? existing))
                {
                    existing.Merge(itemType, profile.Key);
                }
                else
                {
                    MutableItemType created = new(itemType, profile.Key);
                    itemTypesByName[itemType.Name] = created;
                    itemTypeList.Add(created);
                }
            }

            foreach (ProfileContainerTypeDefinition containerType in profile.ContainerTypes)
            {
                if (containerTypesByName.TryGetValue(containerType.Name, out MutableContainerType? existing))
                {
                    existing.Merge(containerType, profile.Key);
                }
                else
                {
                    MutableContainerType created = new(containerType, profile.Key);
                    containerTypesByName[containerType.Name] = created;
                    containerTypeList.Add(created);
                }
            }
        }

        List<InventoryProfileSummary> orderedProfiles = profiles
            .OrderBy(profile => profile.DisplayOrder)
            .ThenBy(profile => profile.Key, StringComparer.Ordinal)
            .ToList();

        List<ProfileItemTypeDefinition> mergedItemTypes = itemTypeList
            .Select(entry => entry.Build())
            .ToList();

        List<ProfileContainerTypeDefinition> mergedContainerTypes = containerTypeList
            .Select(entry => entry.Build())
            .ToList();

        return new InventoryProfileCatalog(
            orderedProfiles,
            mergedItemTypes,
            mergedContainerTypes,
            iconList,
            warnings);
    }

    public bool HasProfile(string? profileKey) =>
        !string.IsNullOrWhiteSpace(profileKey) && _profilesByKey.ContainsKey(profileKey.Trim());

    public InventoryProfileSummary? FindProfile(string? profileKey)
    {
        if (string.IsNullOrWhiteSpace(profileKey))
        {
            return null;
        }

        return _profilesByKey.TryGetValue(profileKey.Trim(), out InventoryProfileSummary? profile)
            ? profile
            : null;
    }

    public bool IsKnownIconKey(string? iconKey) =>
        !string.IsNullOrWhiteSpace(iconKey) && _iconsByKey.ContainsKey(iconKey);

    public bool TryGetIcon(string? iconKey, [NotNullWhen(true)] out ProfileIconDefinition? icon)
    {
        if (string.IsNullOrWhiteSpace(iconKey))
        {
            icon = null;
            return false;
        }

        return _iconsByKey.TryGetValue(iconKey, out icon);
    }

    public IReadOnlyList<string> GetItemTypeProfileKeys(Guid itemTypeId) =>
        _itemTypeProfileKeys.TryGetValue(itemTypeId, out IReadOnlyList<string>? keys)
            ? keys
            : [];

    public IReadOnlyList<string> GetContainerTypeProfileKeys(Guid containerTypeId) =>
        _containerTypeProfileKeys.TryGetValue(containerTypeId, out IReadOnlyList<string>? keys)
            ? keys
            : [];

    public string? GetDefaultItemIconKey(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        return _itemIconKeysByName.TryGetValue(typeName.Trim(), out string? iconKey)
            ? iconKey
            : null;
    }

    public string? GetDefaultContainerIconKey(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        return _containerIconKeysByName.TryGetValue(typeName.Trim(), out string? iconKey)
            ? iconKey
            : null;
    }

    public string? ResolveKeywordIconKey(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        ReadOnlySpan<char> trimmed = typeName.AsSpan().Trim();
        if (trimmed.Length > NameRules.MaxTypeNameLength)
        {
            return null;
        }

        foreach (KeywordRule rule in _keywordRules)
        {
            if (MatchesWholeWord(trimmed, rule.Keyword.AsSpan()))
            {
                return rule.IconKey;
            }
        }

        return null;
    }

    private static KeywordRule[] CompileKeywordRules(
        IReadOnlyList<ProfileIconDefinition> icons,
        Dictionary<string, InventoryProfileSummary> profilesByKey)
    {
        List<KeywordRule> rules = [];

        foreach (ProfileIconDefinition icon in icons)
        {
            if (icon.Keywords is null || icon.Keywords.Count == 0)
            {
                continue;
            }

            int profileDisplayOrder =
                icon.ProfileKey is not null &&
                profilesByKey.TryGetValue(icon.ProfileKey, out InventoryProfileSummary? profile)
                    ? profile.DisplayOrder
                    : int.MaxValue;

            foreach (string rawKeyword in icon.Keywords)
            {
                string trimmed = rawKeyword.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                rules.Add(new KeywordRule(
                    icon.IsBuiltIn,
                    icon.KeywordPriority,
                    CountWords(trimmed),
                    trimmed,
                    profileDisplayOrder,
                    icon.Key));
            }
        }

        return rules
            .OrderByDescending(rule => rule.IsBuiltIn)
            .ThenByDescending(rule => rule.KeywordPriority)
            .ThenByDescending(rule => rule.WordCount)
            .ThenByDescending(rule => rule.Keyword.Length)
            .ThenBy(rule => rule.ProfileDisplayOrder)
            .ThenBy(rule => rule.IconKey, StringComparer.Ordinal)
            .ThenBy(rule => rule.Keyword, StringComparer.Ordinal)
            .ToArray();
    }

    private static int CountWords(string keyword)
    {
        int count = 0;
        bool inWord = false;

        foreach (char character in keyword)
        {
            if (char.IsLetterOrDigit(character))
            {
                if (!inWord)
                {
                    count++;
                    inWord = true;
                }
            }
            else
            {
                inWord = false;
            }
        }

        return count;
    }

    private static bool MatchesWholeWord(ReadOnlySpan<char> haystack, ReadOnlySpan<char> needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return false;
        }

        int offset = 0;
        while (offset <= haystack.Length - needle.Length)
        {
            int relativeIndex = haystack[offset..].IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (relativeIndex < 0)
            {
                return false;
            }

            int start = offset + relativeIndex;
            int end = start + needle.Length;

            bool leftBoundary = start == 0 ||
                !char.IsLetterOrDigit(needle[0]) ||
                !char.IsLetterOrDigit(haystack[start - 1]);

            bool rightBoundary = end == haystack.Length ||
                !char.IsLetterOrDigit(needle[^1]) ||
                !char.IsLetterOrDigit(haystack[end]);

            if (leftBoundary && rightBoundary)
            {
                return true;
            }

            offset = start + 1;
        }

        return false;
    }

    private static string? FindKindConflict(
        InventoryProfileDefinition profile,
        Dictionary<string, MutableItemType> existingByName)
    {
        foreach (ProfileItemTypeDefinition itemType in profile.ItemTypes)
        {
            if (existingByName.TryGetValue(itemType.Name, out MutableItemType? existing) &&
                existing.Kind != itemType.Kind)
            {
                return $"Item type '{itemType.Name}' has kind '{itemType.Kind}', which conflicts with " +
                       $"existing kind '{existing.Kind}'.";
            }
        }

        return null;
    }

    private static string? FindIconConflict(
        InventoryProfileDefinition profile,
        Dictionary<string, ProfileIconDefinition> existingIconsByKey)
    {
        HashSet<string> localKeys = new(StringComparer.Ordinal);
        string requiredPrefix = $"{profile.Key}/";

        foreach (ProfileIconDefinition icon in profile.Icons)
        {
            if (icon.IsBuiltIn != profile.IsBuiltIn)
            {
                return $"Icon '{NameRules.FormatForMessage(icon.Key)}' built-in flag does not match profile '{profile.Key}'.";
            }

            if (!profile.IsBuiltIn && !icon.Key.StartsWith(requiredPrefix, StringComparison.Ordinal))
            {
                return $"External icon '{NameRules.FormatForMessage(icon.Key)}' must be namespaced under '{profile.Key}/'.";
            }

            if (!localKeys.Add(icon.Key) || existingIconsByKey.ContainsKey(icon.Key))
            {
                return $"Duplicate icon key '{NameRules.FormatForMessage(icon.Key)}'.";
            }
        }

        return null;
    }

    private sealed record KeywordRule(
        bool IsBuiltIn,
        int KeywordPriority,
        int WordCount,
        string Keyword,
        int ProfileDisplayOrder,
        string IconKey);

    private static void MergeAliases(
        IReadOnlyList<string>? aliases,
        string canonicalName,
        HashSet<string> seenAliases,
        List<string> target)
    {
        if (aliases is null)
        {
            return;
        }

        foreach (string? rawAlias in aliases)
        {
            string trimmed = rawAlias?.Trim() ?? string.Empty;
            if (trimmed.Length > 0 &&
                !string.Equals(trimmed, canonicalName, StringComparison.OrdinalIgnoreCase) &&
                seenAliases.Add(trimmed))
            {
                target.Add(trimmed);
            }
        }
    }

    private sealed class MutableItemType
    {
        private readonly ProfileItemTypeDefinition _source;
        private readonly List<string> _profileKeys;
        private readonly List<string> _aliases = [];
        private readonly HashSet<string> _seenAliases = new(StringComparer.OrdinalIgnoreCase);

        public MutableItemType(ProfileItemTypeDefinition source, string initialProfileKey)
        {
            _source = source;
            _profileKeys = [initialProfileKey];
            MergeAliases(source.Aliases, _source.Name, _seenAliases, _aliases);
        }

        public ItemKind Kind => _source.Kind;

        public void Merge(ProfileItemTypeDefinition other, string profileKey)
        {
            if (!_profileKeys.Contains(profileKey, StringComparer.Ordinal))
            {
                _profileKeys.Add(profileKey);
            }

            if (other.IsBuiltIn || !_source.IsBuiltIn)
            {
                MergeAliases(other.Aliases, _source.Name, _seenAliases, _aliases);
            }
        }

        public ProfileItemTypeDefinition Build() =>
            _source with
            {
                ProfileKeys = _profileKeys.ToArray(),
                Aliases = _aliases.ToArray(),
            };
    }

    private sealed class MutableContainerType
    {
        private readonly ProfileContainerTypeDefinition _source;
        private readonly List<string> _profileKeys;
        private readonly List<string> _aliases = [];
        private readonly HashSet<string> _seenAliases = new(StringComparer.OrdinalIgnoreCase);

        public MutableContainerType(ProfileContainerTypeDefinition source, string initialProfileKey)
        {
            _source = source;
            _profileKeys = [initialProfileKey];
            MergeAliases(source.Aliases, _source.Name, _seenAliases, _aliases);
        }

        public void Merge(ProfileContainerTypeDefinition other, string profileKey)
        {
            if (!_profileKeys.Contains(profileKey, StringComparer.Ordinal))
            {
                _profileKeys.Add(profileKey);
            }

            if (other.IsBuiltIn || !_source.IsBuiltIn)
            {
                MergeAliases(other.Aliases, _source.Name, _seenAliases, _aliases);
            }
        }

        public ProfileContainerTypeDefinition Build() =>
            _source with
            {
                ProfileKeys = _profileKeys.ToArray(),
                Aliases = _aliases.ToArray(),
            };
    }
}
