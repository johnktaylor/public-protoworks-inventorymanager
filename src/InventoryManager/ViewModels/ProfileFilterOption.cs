using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// One option in a type selector's profile filter dropdown.
/// </summary>
public sealed record ProfileFilterOption(
    string? Key,
    string Name,
    bool IsCustomOnly = false)
{
    public static ProfileFilterOption AllProfiles { get; } = new(null, "All profiles");

    public static ProfileFilterOption CustomTypes { get; } = new(null, "Custom types", IsCustomOnly: true);

    public static ProfileFilterOption ForProfile(InventoryProfileSummary profile) =>
        new(profile.Key, profile.Name);

    public override string ToString() => Name;
}
