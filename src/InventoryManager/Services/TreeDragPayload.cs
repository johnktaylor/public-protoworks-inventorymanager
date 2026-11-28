using Avalonia.Input;
using InventoryManager.ViewModels;

namespace InventoryManager.Services;

/// <summary>
/// The small in-process payload shared by the tree drag source and drop target.
/// The node id is the only data the target needs; the view resolves it through
/// the active view model and re-validates the move there.
/// </summary>
public static class TreeDragPayload
{
    private static readonly DataFormat<string> NodeIdFormat =
        DataFormat.CreateStringApplicationFormat("inventory-node-id");

    public static DataTransfer Create(InventoryNodeViewModel source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Create(source.Id);
    }

    public static DataTransfer Create(Guid sourceId)
    {
        DataTransfer data = new();
        data.Add(DataTransferItem.Create(NodeIdFormat, sourceId.ToString("D")));
        return data;
    }

    public static bool TryGetSourceId(IDataTransfer? data, out Guid sourceId)
    {
        sourceId = default;

        return data is not null &&
               Guid.TryParse(data.TryGetValue(NodeIdFormat), out sourceId);
    }

    public static bool Matches(IDataTransfer? data, InventoryNodeViewModel source) =>
        TryGetSourceId(data, out Guid sourceId) && sourceId == source.Id;
}
