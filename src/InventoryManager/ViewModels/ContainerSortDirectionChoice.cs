using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>
/// One option in the per-container item sort direction picker.
/// </summary>
public sealed record ContainerSortDirectionChoice(ContainerSortDirection Direction, string Label)
{
    public static IReadOnlyList<ContainerSortDirectionChoice> BuildChoices(SortDirection globalDirection) =>
    [
        new(
            ContainerSortDirection.Inherit,
            $"Inherit global ({FormatGlobalLabel(globalDirection)})"),
        new(ContainerSortDirection.Ascending, "Ascending"),
        new(ContainerSortDirection.Descending, "Descending"),
    ];

    public static string FormatGlobalLabel(SortDirection direction) =>
        direction == SortDirection.Descending ? "Descending" : "Ascending";

    public static string FormatLabel(ContainerSortDirection direction) => direction switch
    {
        ContainerSortDirection.Inherit => "Inherit",
        ContainerSortDirection.Descending => "Descending",
        _ => "Ascending",
    };

    public override string ToString() => Label;
}
