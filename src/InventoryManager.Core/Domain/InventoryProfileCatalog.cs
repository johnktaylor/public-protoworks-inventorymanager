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

        _itemIconKeysByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ProfileItemTypeDefinition type in itemTypes)
        {
            if (type.IconKey is not null)
            {
                _itemIconKeysByName.TryAdd(type.Name, type.IconKey);
            }
        }

        _containerIconKeysByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ProfileContainerTypeDefinition type in containerTypes)
        {
            if (type.IconKey is not null)
            {
                _containerIconKeysByName.TryAdd(type.Name, type.IconKey);
            }
        }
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
                    existing.AddProfileKey(profile.Key);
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
                    existing.AddProfileKey(profile.Key);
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

    private sealed class MutableItemType
    {
        private readonly ProfileItemTypeDefinition _source;
        private readonly List<string> _profileKeys;

        public MutableItemType(ProfileItemTypeDefinition source, string initialProfileKey)
        {
            _source = source;
            _profileKeys = [initialProfileKey];
        }

        public ItemKind Kind => _source.Kind;

        public void AddProfileKey(string key)
        {
            if (!_profileKeys.Contains(key, StringComparer.Ordinal))
            {
                _profileKeys.Add(key);
            }
        }

        public ProfileItemTypeDefinition Build() =>
            _source with { ProfileKeys = _profileKeys.ToArray() };
    }

    private sealed class MutableContainerType
    {
        private readonly ProfileContainerTypeDefinition _source;
        private readonly List<string> _profileKeys;

        public MutableContainerType(ProfileContainerTypeDefinition source, string initialProfileKey)
        {
            _source = source;
            _profileKeys = [initialProfileKey];
        }

        public void AddProfileKey(string key)
        {
            if (!_profileKeys.Contains(key, StringComparer.Ordinal))
            {
                _profileKeys.Add(key);
            }
        }

        public ProfileContainerTypeDefinition Build() =>
            _source with { ProfileKeys = _profileKeys.ToArray() };
    }
}
