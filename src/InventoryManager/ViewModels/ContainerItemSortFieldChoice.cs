using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>
/// One option in the per-container item sort field picker.
/// </summary>
public sealed record ContainerItemSortFieldChoice(ContainerItemSortField Field, string Label)
{
    public static IReadOnlyList<ContainerItemSortFieldChoice> BuildChoices(ItemSortField globalField) =>
    [
        new(
            ContainerItemSortField.Inherit,
            $"Inherit global ({GlobalItemSortFieldChoice.FormatLabel(globalField)})"),
        new(ContainerItemSortField.Name, "Name"),
        new(ContainerItemSortField.ExpiryDate, "Expiry date"),
        new(ContainerItemSortField.MaintenanceDate, "Maintenance date"),
    ];

    public static string FormatLabel(ContainerItemSortField field) => field switch
    {
        ContainerItemSortField.Inherit => "Inherit",
        ContainerItemSortField.ExpiryDate => "Expiry date",
        ContainerItemSortField.MaintenanceDate => "Maintenance date",
        _ => "Name",
    };

    public override string ToString() => Label;
}
