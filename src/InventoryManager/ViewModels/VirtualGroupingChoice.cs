using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>
/// One option in the container virtual-grouping mode picker.
/// </summary>
public sealed record VirtualGroupingChoice(VirtualGroupingMode Mode, string Label)
{
    public static IReadOnlyList<VirtualGroupingChoice> BuildChoices(bool globalEnabled) =>
    [
        new(
            VirtualGroupingMode.Inherit,
            globalEnabled ? "Inherit global (On)" : "Inherit global (Off)"),
        new(VirtualGroupingMode.Enabled, "Always group identical items"),
        new(VirtualGroupingMode.Disabled, "Never group items"),
    ];

    public override string ToString() => Label;
}
