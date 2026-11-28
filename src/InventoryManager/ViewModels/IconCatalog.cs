using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// The selectable icon catalogue in display order, backed dynamically by the
/// loaded profile icon definitions.
/// </summary>
public static class IconCatalog
{
    public static IconChoice Automatic { get; } = new(null, "Automatic (by type name)");

    public static IconChoice CreateUnavailable(string iconKey) =>
        new(iconKey, $"{iconKey} (unavailable)");

    public static IReadOnlyList<IconChoice> All { get; } =
        FromCatalog(InventoryProfileCatalog.BuiltIn);

    public static IReadOnlyList<IconChoice> FromCatalog(IInventoryProfileCatalog? catalog)
    {
        IInventoryProfileCatalog resolved = catalog ?? InventoryProfileCatalog.BuiltIn;
        List<IconChoice> choices = [Automatic];

        foreach (ProfileIconDefinition icon in resolved.Icons)
        {
            choices.Add(new IconChoice(icon.Key, FormatLabel(icon, resolved)));
        }

        return choices;
    }

    public static IconChoice For(string? key, IInventoryProfileCatalog? catalog = null)
    {
        if (string.IsNullOrEmpty(key))
        {
            return Automatic;
        }

        IReadOnlyList<IconChoice> choices = catalog is null
            ? All
            : FromCatalog(catalog);

        return For(key, choices);
    }

    public static IconChoice For(string? key, IReadOnlyList<IconChoice> choices)
    {
        if (string.IsNullOrEmpty(key))
        {
            return Automatic;
        }

        return choices.FirstOrDefault(choice => string.Equals(choice.Key, key, StringComparison.Ordinal))
            ?? Automatic;
    }

    private static string FormatLabel(ProfileIconDefinition icon, IInventoryProfileCatalog catalog)
    {
        if (icon.IsBuiltIn || string.IsNullOrWhiteSpace(icon.ProfileKey))
        {
            return icon.Label;
        }

        InventoryProfileSummary? profile = catalog.FindProfile(icon.ProfileKey);
        return profile is null
            ? icon.Label
            : $"{icon.Label} ({profile.Name})";
    }
}
