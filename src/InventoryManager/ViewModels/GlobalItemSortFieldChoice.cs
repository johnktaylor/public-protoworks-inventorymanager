using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>
/// One option in the database-wide item sort field picker.
/// </summary>
public sealed record GlobalItemSortFieldChoice(ItemSortField Field, string Label)
{
    public static IReadOnlyList<GlobalItemSortFieldChoice> All { get; } =
    [
        new(ItemSortField.Name, FormatLabel(ItemSortField.Name)),
        new(ItemSortField.ExpiryDate, FormatLabel(ItemSortField.ExpiryDate)),
        new(ItemSortField.MaintenanceDate, FormatLabel(ItemSortField.MaintenanceDate)),
    ];

    public static GlobalItemSortFieldChoice For(ItemSortField field) =>
        All.FirstOrDefault(choice => choice.Field == field) ?? All[0];

    public static string FormatLabel(ItemSortField field) => field switch
    {
        ItemSortField.ExpiryDate => "Expiry date",
        ItemSortField.MaintenanceDate => "Maintenance date",
        _ => "Name",
    };

    public override string ToString() => Label;
}
