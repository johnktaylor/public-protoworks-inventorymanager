using InventoryManager.Core.Abstractions;

namespace InventoryManager.Core.Domain;

/// <summary>
/// The icon keys a user may choose for an item or container type. Built-in keys
/// come dynamically from the embedded profile icon definitions; external profile
/// icons use the namespaced <c>&lt;profile-key&gt;/&lt;icon-stem&gt;</c> form.
/// </summary>
public static class TypeIconKeys
{
    public const int MaxLength = 64;

    public static IReadOnlyList<string> All { get; } =
        InventoryProfileCatalog.BuiltIn.Icons
            .Select(icon => icon.Key)
            .ToArray();

    private static readonly HashSet<string> _known = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? iconKey) =>
        !string.IsNullOrWhiteSpace(iconKey) && _known.Contains(iconKey);

    /// <summary>
    /// Returns true when <paramref name="iconKey"/> is a syntactically valid
    /// namespaced external profile icon key (<c>&lt;slug&gt;/&lt;slug&gt;</c>)
    /// within <see cref="MaxLength"/>.
    /// </summary>
    public static bool IsNamespacedExternalKey(string? iconKey)
    {
        if (string.IsNullOrEmpty(iconKey) || iconKey.Length > MaxLength)
        {
            return false;
        }

        int slash = iconKey.IndexOf('/');
        if (slash <= 0 || slash == iconKey.Length - 1 || iconKey.IndexOf('/', slash + 1) >= 0)
        {
            return false;
        }

        ReadOnlySpan<char> profileSlug = iconKey.AsSpan(0, slash);
        ReadOnlySpan<char> iconSlug = iconKey.AsSpan(slash + 1);

        return InventoryProfileLoader.IsAsciiSlug(profileSlug) &&
               InventoryProfileLoader.IsAsciiSlug(iconSlug);
    }

    /// <summary>
    /// Returns true when <paramref name="iconKey"/> is known to
    /// <paramref name="catalog"/> (or built-in) OR is a well-formed namespaced
    /// external icon key so databases and JSONL exports remain portable across
    /// machines with different installed external profiles.
    /// </summary>
    public static bool IsValidStoredOrImportedKey(
        string? iconKey,
        IInventoryProfileCatalog? catalog = null)
    {
        if (string.IsNullOrWhiteSpace(iconKey))
        {
            return false;
        }

        IInventoryProfileCatalog resolved = catalog ?? InventoryProfileCatalog.BuiltIn;
        return resolved.IsKnownIconKey(iconKey) || IsNamespacedExternalKey(iconKey);
    }

    public static string DefaultForContainer() => "box";

    public static string DefaultForItem(ItemKind kind) => kind switch
    {
        ItemKind.Food => "can",
        ItemKind.Equipment => "package",
        ItemKind.Note => "inbox",
        ItemKind.List => "basket",
        ItemKind.Attachment => "package",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown item kind."),
    };

    /// <summary>
    /// Trims and validates a supplied built-in key. Null or whitespace is not a
    /// valid selection; callers that treat an omitted key differently must check
    /// before calling this helper.
    /// </summary>
    public static string RequireKnown(string? iconKey) =>
        RequireKnown(iconKey, catalog: null);

    /// <summary>
    /// Trims and validates a supplied key against <paramref name="catalog"/>
    /// (falling back to the built-in icon keys when <paramref name="catalog"/>
    /// is null).
    /// </summary>
    public static string RequireKnown(string? iconKey, IInventoryProfileCatalog? catalog)
    {
        string key = iconKey?.Trim() ?? string.Empty;
        bool known = catalog is null
            ? IsKnown(key)
            : catalog.IsKnownIconKey(key);

        if (!known)
        {
            throw new InventoryRuleException(
                string.IsNullOrWhiteSpace(key)
                    ? "Choose an icon for the type."
                    : $"'{NameRules.FormatForMessage(key)}' is not a known type icon.");
        }

        return key;
    }
}
