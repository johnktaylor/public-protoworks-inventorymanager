namespace InventoryManager.Core.Models;

public sealed record DeleteContainerResult(
    int DeletedContainers,
    int DeletedItems,
    int ReparentedContainers,
    int ReparentedItems);
