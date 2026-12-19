using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// Read-only member row shown in the details pane when a virtual item group
/// is selected.
/// </summary>
public sealed partial class VirtualGroupMemberViewModel
{
    private readonly Action<Guid> _selectMember;

    public VirtualGroupMemberViewModel(NodeSummary summary, Action<Guid> selectMember)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(selectMember);

        _selectMember = selectMember;
        Id = summary.Id;
        Name = summary.Name;
        QuantityText = summary.Quantity is double quantity
            ? $"×{quantity.ToString("0.#########", System.Globalization.CultureInfo.CurrentCulture)}"
            : "×0";
        ShortIdText = summary.Id.ToString("D")[..8];
    }

    public Guid Id { get; }

    public string Name { get; }

    public string QuantityText { get; }

    public string ShortIdText { get; }

    [RelayCommand]
    private void Select() => _selectMember(Id);
}
