using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Loads and strictly validates inventory management profile folders
/// (<c>profile.json</c> plus optional <c>icons/*.json</c>) from embedded
/// assembly resources or an external directory.
/// </summary>
public static class InventoryProfileLoader
{
    public const int MaxProfileFileBytes = 512 * 1024;
    public const int MaxExternalProfileFiles = 64;
    public const int MaxTypesPerProfile = 200;
    public const int MaxFieldsPerType = 50;
    public const int MaxAliasesPerType = 16;
    public const int MaxTotalExternalTypes = 500;
    public const int MaxTotalExternalFields = 5_000;
    public const int MaxProfileKeyLength = DatabaseSettings.MaxProfileKeyLength;
    public const int MaxProfileNameLength = 100;
    public const int MaxProfileDescriptionLength = 500;

    private const string EmbeddedPrefix = "InventoryManager.Core/Profiles/";
    private const string ProfileFileName = "profile.json";
    private const string IconsFolderName = "icons";
    private const string JsonExtension = ".json";

    private static readonly JsonSerializerOptions _serializerOptions = CreateSerializerOptions();

    /// <summary>Validates and normalizes a profile slug key.</summary>
    public static string NormalizeProfileKey(string? value)
    {
        string trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new InventoryRuleException("Profile key is required.");
        }

        if (trimmed.Length > MaxProfileKeyLength)
        {
            throw new InventoryRuleException(
                $"Profile key must be {MaxProfileKeyLength} characters or fewer.");
        }

        if (!IsAsciiAlphanumeric(trimmed[0]) || !IsAsciiAlphanumeric(trimmed[^1]))
        {
            throw new InventoryRuleException(
                "Profile key must start and end with a lowercase ASCII letter or digit.");
        }

        foreach (char character in trimmed)
        {
            if (!IsAsciiAlphanumeric(character) && character != '-')
            {
                throw new InventoryRuleException(
                    "Profile key may only contain lowercase ASCII letters, digits, and hyphens.");
            }
        }

        return trimmed;
    }

    /// <summary>Parses and strictly validates one profile JSON document.</summary>
    public static InventoryProfileDefinition LoadFromJson(
        string json,
        bool isBuiltIn = false,
        IReadOnlyDictionary<string, ProfileIconDefinition>? profileIcons = null) =>
        LoadFromJsonCore(json, isBuiltIn, profileIcons, builtInIconKeys: null);

    /// <summary>Loads all built-in profile folders embedded in <c>InventoryManager.Core</c>.</summary>
    public static IReadOnlyList<InventoryProfileDefinition> LoadEmbeddedProfiles()
    {
        Assembly assembly = typeof(InventoryProfileLoader).Assembly;
        string[] resourceNames = assembly
            .GetManifestResourceNames()
            .Where(name =>
                name.StartsWith(EmbeddedPrefix, StringComparison.Ordinal) &&
                name.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Dictionary<string, string> profileResources = new(StringComparer.Ordinal);
        Dictionary<string, List<(string Stem, string ResourceName)>> iconResourcesByFolder = new(StringComparer.Ordinal);

        foreach (string resourceName in resourceNames)
        {
            string relative = resourceName[EmbeddedPrefix.Length..];
            string[] segments = relative.Split('/');

            if (segments.Length == 2 &&
                string.Equals(segments[1], ProfileFileName, StringComparison.Ordinal))
            {
                string folder = segments[0];
                if (!profileResources.TryAdd(folder, resourceName))
                {
                    throw new InvalidOperationException(
                        $"Duplicate embedded profile resource for '{folder}'.");
                }

                continue;
            }

            if (segments.Length == 3 &&
                string.Equals(segments[1], IconsFolderName, StringComparison.Ordinal) &&
                segments[2].EndsWith(JsonExtension, StringComparison.Ordinal))
            {
                string folder = segments[0];
                string stem = segments[2][..^JsonExtension.Length];

                if (!iconResourcesByFolder.TryGetValue(folder, out List<(string Stem, string ResourceName)>? list))
                {
                    list = [];
                    iconResourcesByFolder[folder] = list;
                }

                list.Add((stem, resourceName));
                continue;
            }

            throw new InvalidOperationException(
                $"Unexpected embedded profile resource '{resourceName}'.");
        }

        foreach (string iconFolder in iconResourcesByFolder.Keys)
        {
            if (!profileResources.ContainsKey(iconFolder))
            {
                throw new InvalidOperationException(
                    $"Embedded icon folder '{iconFolder}' has no matching '{ProfileFileName}'.");
            }
        }

        // Load all built-in icons across all embedded profiles first so profiles
        // can reference icons defined in any built-in profile (e.g. shared box/shelf)
        // without causing circular static initialization with TypeIconKeys.
        HashSet<string> builtInIconKeys = new(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, ProfileIconDefinition>> iconsByFolder = new(StringComparer.Ordinal);

        foreach ((string folder, List<(string Stem, string ResourceName)> iconResources) in iconResourcesByFolder
                     .OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            Dictionary<string, ProfileIconDefinition> folderIcons = new(StringComparer.Ordinal);

            foreach ((string stem, string resourceName) in iconResources
                         .OrderBy(item => item.Stem, StringComparer.Ordinal))
            {
                string iconJson = ReadEmbeddedResourceText(assembly, resourceName);
                ProfileIconDefinition icon = ProfileIconLoader.LoadFromJson(
                    stem,
                    iconJson,
                    folder,
                    isBuiltIn: true);

                if (!builtInIconKeys.Add(icon.Key))
                {
                    throw new InvalidOperationException(
                        $"Duplicate embedded icon key '{icon.Key}'.");
                }

                folderIcons[icon.Key] = icon;
            }

            iconsByFolder[folder] = folderIcons;
        }

        List<InventoryProfileDefinition> profiles = [];
        HashSet<string> keys = new(StringComparer.Ordinal);

        foreach ((string folder, string resourceName) in profileResources
                     .OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            string json = ReadEmbeddedResourceText(assembly, resourceName);
            iconsByFolder.TryGetValue(folder, out Dictionary<string, ProfileIconDefinition>? folderIcons);

            InventoryProfileDefinition profile = LoadFromJsonCore(
                json,
                isBuiltIn: true,
                folderIcons,
                builtInIconKeys);

            if (!string.Equals(folder, profile.Key, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Embedded profile folder '{folder}' does not match profile key '{profile.Key}'.");
            }

            if (!keys.Add(profile.Key))
            {
                throw new InvalidOperationException(
                    $"Duplicate embedded profile key '{profile.Key}'.");
            }

            profiles.Add(profile);
        }

        return profiles
            .OrderBy(profile => profile.DisplayOrder)
            .ThenBy(profile => profile.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Loads external profile folders (<c>&lt;profile-key&gt;/profile.json</c> plus
    /// optional <c>icons/*.json</c>) from direct subdirectories of
    /// <paramref name="directoryPath"/>. Symlinks/reparse points, FIFOs, devices,
    /// and oversized files are rejected.
    /// </summary>
    public static IReadOnlyList<InventoryProfileDefinition> LoadFromDirectory(
        string directoryPath,
        bool throwOnInvalid = false) =>
        LoadFromDirectory(directoryPath, out _, throwOnInvalid);

    /// <summary>
    /// Loads external profile folders from direct subdirectories of
    /// <paramref name="directoryPath"/> and reports any skipped folders in
    /// <paramref name="warnings"/>.
    /// </summary>
    public static IReadOnlyList<InventoryProfileDefinition> LoadFromDirectory(
        string directoryPath,
        out IReadOnlyList<string> warnings,
        bool throwOnInvalid = false)
    {
        List<string> warningList = [];
        warnings = warningList;

        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return [];
        }

        string fullDirectory;

        try
        {
            fullDirectory = Path.GetFullPath(directoryPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            if (throwOnInvalid)
            {
                throw new InventoryRuleException("The profiles directory path is not valid.");
            }

            warningList.Add("Skipped external profiles: directory path is not valid.");
            return [];
        }

        if (!ProfileFileGuard.TryValidateDirectory(fullDirectory, out string canonicalDirectory, out string? directoryError))
        {
            if (directoryError is not null)
            {
                if (throwOnInvalid)
                {
                    throw new InventoryRuleException(directoryError);
                }

                warningList.Add(directoryError);
            }

            return [];
        }

        List<string> enumeratedDirectories;

        try
        {
            enumeratedDirectories = Directory
                .EnumerateDirectories(fullDirectory, "*", SearchOption.TopDirectoryOnly)
                .Take(MaxExternalProfileFiles + 1)
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (throwOnInvalid)
            {
                throw new InventoryRuleException("External profiles directory could not be read.");
            }

            warningList.Add("External profiles directory could not be read.");
            return [];
        }

        if (enumeratedDirectories.Count > MaxExternalProfileFiles)
        {
            string message =
                $"External profiles directory contains more than {MaxExternalProfileFiles} profile folders.";
            if (throwOnInvalid)
            {
                throw new InventoryRuleException(message);
            }

            warningList.Add(message);
            enumeratedDirectories = enumeratedDirectories.Take(MaxExternalProfileFiles).ToList();
        }

        string[] profileDirectories = enumeratedDirectories
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ThenBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();

        List<InventoryProfileDefinition> profiles = [];
        HashSet<string> keys = new(StringComparer.Ordinal);
        int totalExternalTypes = 0;
        int totalExternalFields = 0;
        int totalExternalIcons = 0;
        int totalExternalKeywords = 0;
        int parsedExternalIcons = 0;

        foreach (string profileDirectory in profileDirectories)
        {
            string folderName = Path.GetFileName(profileDirectory);
            string safeFolderName = NameRules.FormatForMessage(folderName);

            try
            {
                if (!ProfileFileGuard.TryValidateSubdirectory(
                        profileDirectory,
                        canonicalDirectory,
                        safeFolderName,
                        out string canonicalProfileDirectory,
                        out string? folderError))
                {
                    throw new InventoryRuleException(
                        folderError ?? $"External profile folder '{safeFolderName}' cannot be loaded.");
                }

                string expectedKey = NormalizeProfileKey(folderName);
                if (!string.Equals(folderName, expectedKey, StringComparison.Ordinal))
                {
                    throw new InventoryRuleException(
                        $"External profile folder '{safeFolderName}' must be a valid lowercase profile key without surrounding whitespace.");
                }

                string profileJsonPath = Path.Combine(profileDirectory, ProfileFileName);
                string profileJson = ProfileFileGuard.ReadBoundedRegularFile(
                    profileJsonPath,
                    canonicalProfileDirectory,
                    NameRules.FormatForMessage($"{folderName}/{ProfileFileName}"),
                    MaxProfileFileBytes);

                // Parse and verify profile.json header before enumerating or
                // reading icons/*.json so invalid or mismatched folders never
                // waste icon budget or touch the icons/ directory.
                ProfileDocument document = DeserializeProfileDocument(profileJson);
                string documentKey = NormalizeProfileKey(document.Key);

                if (!string.Equals(folderName, documentKey, StringComparison.Ordinal))
                {
                    throw new InventoryRuleException(
                        $"External profile folder '{safeFolderName}' does not match profile key '{documentKey}'.");
                }

                if (keys.Contains(documentKey))
                {
                    throw new InventoryRuleException(
                        $"Duplicate external profile key '{documentKey}' in '{safeFolderName}'.");
                }

                _ = NormalizeRequiredText(document.Name, MaxProfileNameLength, "Profile name");
                _ = NormalizeRequiredText(
                    document.Description,
                    MaxProfileDescriptionLength,
                    "Profile description");

                int declaredTypes = (document.ItemTypes?.Count ?? 0) + (document.ContainerTypes?.Count ?? 0);
                if (declaredTypes > MaxTypesPerProfile)
                {
                    throw new InventoryRuleException(
                        $"Profile '{documentKey}' defines more than {MaxTypesPerProfile} types.");
                }

                Dictionary<string, ProfileIconDefinition> profileIcons = LoadExternalProfileIcons(
                    profileDirectory,
                    canonicalProfileDirectory,
                    folderName,
                    expectedKey,
                    ref parsedExternalIcons);

                InventoryProfileDefinition profile = ValidateDocument(
                    document,
                    isBuiltIn: false,
                    profileIcons,
                    builtInIconKeys: null);

                int profileTypes = CountTypes(profile);
                int profileFields = CountFields(profile);
                int profileIconCount = profile.Icons.Count;
                int profileKeywords = CountKeywords(profile);

                if (totalExternalTypes + profileTypes > MaxTotalExternalTypes)
                {
                    throw new InventoryRuleException(
                        $"External profiles exceed the cumulative limit of {MaxTotalExternalTypes} types.");
                }

                if (totalExternalFields + profileFields > MaxTotalExternalFields)
                {
                    throw new InventoryRuleException(
                        $"External profiles exceed the cumulative limit of {MaxTotalExternalFields} fields.");
                }

                if (totalExternalIcons + profileIconCount > ProfileIconLoader.MaxTotalExternalIcons)
                {
                    throw new InventoryRuleException(
                        $"External profiles exceed the cumulative limit of {ProfileIconLoader.MaxTotalExternalIcons} icons.");
                }

                if (totalExternalKeywords + profileKeywords > ProfileIconLoader.MaxTotalExternalKeywords)
                {
                    throw new InventoryRuleException(
                        $"External profiles exceed the cumulative limit of {ProfileIconLoader.MaxTotalExternalKeywords} keywords.");
                }

                keys.Add(profile.Key);
                totalExternalTypes += profileTypes;
                totalExternalFields += profileFields;
                totalExternalIcons += profileIconCount;
                totalExternalKeywords += profileKeywords;
                profiles.Add(profile);
            }
            catch (InventoryRuleException exception)
            {
                if (throwOnInvalid)
                {
                    throw;
                }

                warningList.Add($"Skipped external profile '{safeFolderName}': {exception.Message}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (throwOnInvalid)
                {
                    throw new InventoryRuleException(
                        $"External profile '{safeFolderName}' could not be read.");
                }

                warningList.Add($"Skipped external profile '{safeFolderName}': folder could not be read.");
            }
        }

        return profiles
            .OrderBy(profile => profile.DisplayOrder)
            .ThenBy(profile => profile.Key, StringComparer.Ordinal)
            .ToList();
    }

    internal static int CountTypes(InventoryProfileDefinition profile) =>
        profile.ItemTypes.Count + profile.ContainerTypes.Count;

    internal static int CountFields(InventoryProfileDefinition profile)
    {
        int count = 0;

        foreach (ProfileItemTypeDefinition type in profile.ItemTypes)
        {
            count += type.Fields.Count;
        }

        foreach (ProfileContainerTypeDefinition type in profile.ContainerTypes)
        {
            count += type.Fields.Count;
        }

        return count;
    }

    internal static int CountKeywords(InventoryProfileDefinition profile)
    {
        int count = 0;

        foreach (ProfileIconDefinition icon in profile.Icons)
        {
            if (icon.Keywords is not null)
            {
                count += icon.Keywords.Count;
            }
        }

        return count;
    }

    internal static bool IsAsciiSlug(ReadOnlySpan<char> value)
    {
        if (value.Length == 0 || value.Length > MaxProfileKeyLength)
        {
            return false;
        }

        if (!IsAsciiAlphanumeric(value[0]) || !IsAsciiAlphanumeric(value[^1]))
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!IsAsciiAlphanumeric(character) && character != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<string, ProfileIconDefinition> LoadExternalProfileIcons(
        string profileDirectory,
        string canonicalProfileDirectory,
        string folderName,
        string expectedProfileKey,
        ref int parsedExternalIcons)
    {
        string iconsDirectory = Path.Combine(profileDirectory, IconsFolderName);
        string safeIconsDir = NameRules.FormatForMessage($"{folderName}/{IconsFolderName}");

        if (!ProfileFileGuard.TryValidateOptionalSubdirectory(
                iconsDirectory,
                canonicalProfileDirectory,
                safeIconsDir,
                out bool iconsExist,
                out string canonicalIconsDirectory,
                out string? iconsError))
        {
            throw new InventoryRuleException(
                iconsError ?? $"Icons folder '{safeIconsDir}' cannot be loaded.");
        }

        Dictionary<string, ProfileIconDefinition> icons = new(StringComparer.Ordinal);

        if (!iconsExist)
        {
            return icons;
        }

        List<string> enumeratedIconFiles = Directory
            .EnumerateFiles(iconsDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .Take(ProfileIconLoader.MaxIconsPerProfile + 1)
            .ToList();

        if (enumeratedIconFiles.Count > ProfileIconLoader.MaxIconsPerProfile)
        {
            throw new InventoryRuleException(
                $"Profile '{expectedProfileKey}' defines more than {ProfileIconLoader.MaxIconsPerProfile} icons.");
        }

        if (parsedExternalIcons + enumeratedIconFiles.Count > ProfileIconLoader.MaxTotalExternalIcons)
        {
            throw new InventoryRuleException(
                $"External profiles exceed the cumulative limit of {ProfileIconLoader.MaxTotalExternalIcons} icons.");
        }

        string[] iconFiles = enumeratedIconFiles
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ThenBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();

        foreach (string iconFile in iconFiles)
        {
            if (parsedExternalIcons >= ProfileIconLoader.MaxTotalExternalIcons)
            {
                throw new InventoryRuleException(
                    $"External profiles exceed the cumulative limit of {ProfileIconLoader.MaxTotalExternalIcons} icons.");
            }

            parsedExternalIcons++;

            string fileName = Path.GetFileName(iconFile);
            string stem = Path.GetFileNameWithoutExtension(iconFile);
            string safeIconFile = NameRules.FormatForMessage($"{folderName}/{IconsFolderName}/{fileName}");

            string normalizedStem = NormalizeProfileKey(stem);
            if (!string.Equals(stem, normalizedStem, StringComparison.Ordinal))
            {
                throw new InventoryRuleException(
                    $"Icon file '{safeIconFile}' must use a valid lowercase slug filename without surrounding whitespace.");
            }

            string iconJson = ProfileFileGuard.ReadBoundedRegularFile(
                iconFile,
                canonicalIconsDirectory,
                safeIconFile,
                ProfileIconLoader.MaxIconFileBytes);

            ProfileIconDefinition icon = ProfileIconLoader.LoadFromJson(
                stem,
                iconJson,
                expectedProfileKey,
                isBuiltIn: false);

            if (!icons.TryAdd(icon.Key, icon))
            {
                throw new InventoryRuleException(
                    $"Duplicate icon key '{icon.Key}' in profile '{expectedProfileKey}'.");
            }
        }

        return icons;
    }

    private static InventoryProfileDefinition LoadFromJsonCore(
        string json,
        bool isBuiltIn,
        IReadOnlyDictionary<string, ProfileIconDefinition>? profileIcons,
        IReadOnlySet<string>? builtInIconKeys)
    {
        ProfileDocument document = DeserializeProfileDocument(json);
        return ValidateDocument(document, isBuiltIn, profileIcons, builtInIconKeys);
    }

    private static ProfileDocument DeserializeProfileDocument(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        int byteCount = Encoding.UTF8.GetByteCount(json);

        if (byteCount == 0)
        {
            throw new InventoryRuleException("Profile configuration JSON is empty.");
        }

        if (byteCount > MaxProfileFileBytes)
        {
            throw new InventoryRuleException(
                $"Profile configuration exceeds the {MaxProfileFileBytes} byte size limit.");
        }

        ProfileDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<ProfileDocument>(json, _serializerOptions);
        }
        catch (JsonException)
        {
            throw new InventoryRuleException(
                "Profile configuration is not valid JSON or contains unsupported fields.");
        }

        if (document is null)
        {
            throw new InventoryRuleException("Profile configuration JSON must be an object.");
        }

        return document;
    }

    private static InventoryProfileDefinition ValidateDocument(
        ProfileDocument document,
        bool isBuiltIn,
        IReadOnlyDictionary<string, ProfileIconDefinition>? profileIcons,
        IReadOnlySet<string>? builtInIconKeys)
    {
        string key = NormalizeProfileKey(document.Key);
        string name = NormalizeRequiredText(document.Name, MaxProfileNameLength, "Profile name");
        string description = NormalizeRequiredText(
            document.Description,
            MaxProfileDescriptionLength,
            "Profile description");
        int displayOrder = document.DisplayOrder ?? 100;

        List<ItemTypeDocument> itemTypeDocs = document.ItemTypes ?? [];
        List<ContainerTypeDocument> containerTypeDocs = document.ContainerTypes ?? [];

        if (itemTypeDocs.Count + containerTypeDocs.Count > MaxTypesPerProfile)
        {
            throw new InventoryRuleException(
                $"Profile '{key}' defines more than {MaxTypesPerProfile} types.");
        }

        List<ProfileItemTypeDefinition> itemTypes = [];
        HashSet<string> itemTypeNames = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < itemTypeDocs.Count; index++)
        {
            ItemTypeDocument typeDoc = itemTypeDocs[index]
                ?? throw new InventoryRuleException($"Profile '{key}' contains a null item type.");

            string typeName = NameRules.NormalizeTypeName(typeDoc.Name);

            if (!itemTypeNames.Add(typeName))
            {
                throw new InventoryRuleException(
                    $"Profile '{key}' defines item type '{typeName}' more than once.");
            }

            if (typeDoc.Kind is null || !Enum.IsDefined(typeDoc.Kind.Value))
            {
                throw new InventoryRuleException(
                    $"Item type '{typeName}' in profile '{key}' must specify a valid kind.");
            }

            ItemKind kind = typeDoc.Kind.Value;
            if (!ItemKindRules.IsUserSelectable(kind))
            {
                throw new InventoryRuleException(
                    $"Item type '{typeName}' in profile '{key}' cannot use reserved kind '{kind}'.");
            }

            if (IsReservedContentTypeName(typeName))
            {
                throw new InventoryRuleException(
                    $"Item type '{typeName}' in profile '{key}' uses a reserved content type name.");
            }

            string? iconKey = ValidateOptionalIconKey(
                typeDoc.IconKey,
                typeName,
                key,
                isBuiltIn,
                profileIcons,
                builtInIconKeys);
            IReadOnlyList<BuiltInFieldDefinition> fields = ValidateFields(
                "item-field-definition",
                typeName,
                typeDoc.Fields);
            string[] aliases = ValidateAliases(
                typeName,
                key,
                typeDoc.Aliases,
                rejectReservedContentNames: true);

            itemTypes.Add(new ProfileItemTypeDefinition(
                StableIds.Create("item-type", typeName),
                typeName,
                kind,
                typeDoc.DisplayOrder ?? index,
                iconKey,
                isBuiltIn,
                fields,
                [key],
                aliases));
        }

        List<ProfileContainerTypeDefinition> containerTypes = [];
        HashSet<string> containerTypeNames = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < containerTypeDocs.Count; index++)
        {
            ContainerTypeDocument typeDoc = containerTypeDocs[index]
                ?? throw new InventoryRuleException($"Profile '{key}' contains a null container type.");

            string typeName = NameRules.NormalizeTypeName(typeDoc.Name);

            if (!containerTypeNames.Add(typeName))
            {
                throw new InventoryRuleException(
                    $"Profile '{key}' defines container type '{typeName}' more than once.");
            }

            if (string.Equals(typeName, ReservedContainerTypes.RootName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(typeName, ReservedContainerTypes.UnallocatedName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InventoryRuleException(
                    $"Container type '{typeName}' in profile '{key}' uses a reserved system name.");
            }

            string? iconKey = ValidateOptionalIconKey(
                typeDoc.IconKey,
                typeName,
                key,
                isBuiltIn,
                profileIcons,
                builtInIconKeys);
            IReadOnlyList<BuiltInFieldDefinition> fields = ValidateFields(
                "container-field-definition",
                typeName,
                typeDoc.Fields);
            string[] aliases = ValidateAliases(
                typeName,
                key,
                typeDoc.Aliases,
                rejectReservedContentNames: false);

            containerTypes.Add(new ProfileContainerTypeDefinition(
                StableIds.Create("container-type", typeName),
                typeName,
                typeDoc.DisplayOrder ?? index,
                iconKey,
                isBuiltIn,
                fields,
                [key],
                aliases));
        }

        IReadOnlyList<ProfileIconDefinition> icons = profileIcons is null || profileIcons.Count == 0
            ? []
            : profileIcons.Values
                .Where(icon => string.Equals(icon.ProfileKey, key, StringComparison.Ordinal))
                .OrderBy(icon => icon.Key, StringComparer.Ordinal)
                .ToList();

        return new InventoryProfileDefinition(
            key,
            name,
            description,
            displayOrder,
            isBuiltIn,
            itemTypes,
            containerTypes)
        {
            Icons = icons,
        };
    }

    private static List<BuiltInFieldDefinition> ValidateFields(
        string stableCategory,
        string ownerName,
        List<FieldDocument>? fieldDocs)
    {
        if (fieldDocs is null || fieldDocs.Count == 0)
        {
            return [];
        }

        if (fieldDocs.Count > MaxFieldsPerType)
        {
            throw new InventoryRuleException(
                $"Type '{ownerName}' defines more than {MaxFieldsPerType} fields.");
        }

        List<BuiltInFieldDefinition> fields = [];
        HashSet<string> fieldNames = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < fieldDocs.Count; index++)
        {
            FieldDocument fieldDoc = fieldDocs[index]
                ?? throw new InventoryRuleException($"Type '{ownerName}' contains a null field.");

            string fieldName = NameRules.NormalizeFieldName(fieldDoc.Name);

            if (!fieldNames.Add(fieldName))
            {
                throw new InventoryRuleException(
                    $"Type '{ownerName}' defines field '{fieldName}' more than once.");
            }

            if (fieldDoc.FieldType is null || !Enum.IsDefined(fieldDoc.FieldType.Value))
            {
                throw new InventoryRuleException(
                    $"Field '{fieldName}' on type '{ownerName}' must specify a valid fieldType.");
            }

            string? helpText = null;
            if (fieldDoc.HelpText is not null)
            {
                string trimmedHelp = fieldDoc.HelpText.Trim();
                if (trimmedHelp.Length > 0)
                {
                    if (trimmedHelp.Length > NameRules.MaxHelpTextLength)
                    {
                        throw new InventoryRuleException(
                            $"Help text for '{fieldName}' must be {NameRules.MaxHelpTextLength} characters or fewer.");
                    }

                    if (!string.Equals(NameRules.ToDisplaySafeText(trimmedHelp), trimmedHelp, StringComparison.Ordinal))
                    {
                        throw new InventoryRuleException(
                            $"Help text for '{fieldName}' contains control or format characters.");
                    }

                    helpText = trimmedHelp;
                }
            }

            fields.Add(new BuiltInFieldDefinition(
                StableIds.Create(stableCategory, $"{ownerName}/{fieldName}"),
                fieldName,
                fieldDoc.FieldType.Value,
                fieldDoc.IsRequired,
                fieldDoc.DisplayOrder ?? index,
                helpText));
        }

        return fields;
    }

    private static string[] ValidateAliases(
        string ownerName,
        string profileKey,
        List<string?>? rawAliases,
        bool rejectReservedContentNames)
    {
        if (rawAliases is null || rawAliases.Count == 0)
        {
            return [];
        }

        if (rawAliases.Count > MaxAliasesPerType)
        {
            throw new InventoryRuleException(
                $"Type '{ownerName}' defines more than {MaxAliasesPerType} aliases.");
        }

        List<string> aliases = new(rawAliases.Count);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string? rawAlias in rawAliases)
        {
            string alias = NameRules.NormalizeTypeName(rawAlias);

            if (rejectReservedContentNames && IsReservedContentTypeName(alias))
            {
                throw new InventoryRuleException(
                    $"Item type '{ownerName}' in profile '{profileKey}' cannot use reserved content type name '{alias}' as an alias.");
            }

            if (!rejectReservedContentNames &&
                (string.Equals(alias, ReservedContainerTypes.RootName, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(alias, ReservedContainerTypes.UnallocatedName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InventoryRuleException(
                    $"Container type '{ownerName}' in profile '{profileKey}' cannot use reserved system name '{alias}' as an alias.");
            }

            if (string.Equals(alias, ownerName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InventoryRuleException(
                    $"Type '{ownerName}' in profile '{profileKey}' cannot list itself as an alias.");
            }

            if (!seen.Add(alias))
            {
                throw new InventoryRuleException(
                    $"Type '{ownerName}' in profile '{profileKey}' defines duplicate alias '{alias}'.");
            }

            aliases.Add(alias);
        }

        return aliases.ToArray();
    }

    private static string? ValidateOptionalIconKey(
        string? iconKey,
        string typeName,
        string profileKey,
        bool isBuiltIn,
        IReadOnlyDictionary<string, ProfileIconDefinition>? profileIcons,
        IReadOnlySet<string>? builtInIconKeys)
    {
        if (iconKey is null)
        {
            return null;
        }

        string trimmed = iconKey.Trim();
        if (trimmed.Length == 0)
        {
            throw new InventoryRuleException(
                $"Type '{NameRules.FormatForMessage(typeName)}' references unknown icon key ''.");
        }

        if (isBuiltIn)
        {
            bool knownBuiltIn = builtInIconKeys is not null
                ? builtInIconKeys.Contains(trimmed)
                : TypeIconKeys.IsKnown(trimmed);

            if (!knownBuiltIn)
            {
                throw new InventoryRuleException(
                    $"Type '{NameRules.FormatForMessage(typeName)}' references unknown icon key '{NameRules.FormatForMessage(trimmed)}'.");
            }

            return trimmed;
        }

        // External profile icon resolution:
        // 1. Bare "<stem>" matching this profile's own icons/<stem>.json normalizes to "<profileKey>/<stem>".
        // 2. Explicit "<profileKey>/<stem>" matching this profile's own icons/<stem>.json is accepted.
        // 3. Built-in icon key when no local icons/<stem>.json exists references that built-in icon.
        // 4. Anything else is rejected.
        if (profileIcons is not null)
        {
            if (!trimmed.Contains('/') &&
                profileIcons.TryGetValue($"{profileKey}/{trimmed}", out ProfileIconDefinition? localByStem) &&
                string.Equals(localByStem.ProfileKey, profileKey, StringComparison.Ordinal))
            {
                return localByStem.Key;
            }

            if (profileIcons.TryGetValue(trimmed, out ProfileIconDefinition? localDirect) &&
                string.Equals(localDirect.ProfileKey, profileKey, StringComparison.Ordinal))
            {
                return localDirect.Key;
            }
        }

        bool isBuiltInKey = builtInIconKeys is not null
            ? builtInIconKeys.Contains(trimmed)
            : TypeIconKeys.IsKnown(trimmed);

        if (isBuiltInKey)
        {
            return trimmed;
        }

        throw new InventoryRuleException(
            $"Type '{NameRules.FormatForMessage(typeName)}' references unknown icon key '{NameRules.FormatForMessage(trimmed)}'.");
    }

    private static string ReadEmbeddedResourceText(Assembly assembly, string resourceName)
    {
        using Stream stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded profile resource '{resourceName}' could not be opened.");
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string NormalizeRequiredText(string? value, int maxLength, string label)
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

        if (!string.Equals(NameRules.ToDisplaySafeText(trimmed), trimmed, StringComparison.Ordinal))
        {
            throw new InventoryRuleException($"{label} contains control or format characters.");
        }

        return trimmed;
    }

    private static bool IsReservedContentTypeName(string name) =>
        string.Equals(name, "Note", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "List", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "Attachment", StringComparison.OrdinalIgnoreCase);

    private static bool IsAsciiAlphanumeric(char character) =>
        (character >= 'a' && character <= 'z') ||
        (character >= '0' && character <= '9');

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 16,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        return options;
    }

    private sealed class ProfileDocument
    {
        public string? Key { get; init; }

        public string? Name { get; init; }

        public string? Description { get; init; }

        public int? DisplayOrder { get; init; }

        public List<ItemTypeDocument>? ItemTypes { get; init; }

        public List<ContainerTypeDocument>? ContainerTypes { get; init; }
    }

    private sealed class ItemTypeDocument
    {
        public string? Name { get; init; }

        public ItemKind? Kind { get; init; }

        public int? DisplayOrder { get; init; }

        public string? IconKey { get; init; }

        public List<string?>? Aliases { get; init; }

        public List<FieldDocument>? Fields { get; init; }
    }

    private sealed class ContainerTypeDocument
    {
        public string? Name { get; init; }

        public int? DisplayOrder { get; init; }

        public string? IconKey { get; init; }

        public List<string?>? Aliases { get; init; }

        public List<FieldDocument>? Fields { get; init; }
    }

    private sealed class FieldDocument
    {
        public string? Name { get; init; }

        public FieldType? FieldType { get; init; }

        public bool IsRequired { get; init; }

        public int? DisplayOrder { get; init; }

        public string? HelpText { get; init; }
    }
}
