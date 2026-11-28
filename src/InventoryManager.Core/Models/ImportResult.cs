namespace InventoryManager.Core.Models;

public sealed record ImportResult(
    int ContainerTypes,
    int ItemTypes,
    int FieldDefinitions,
    int Containers,
    int Items,
    int FieldValues);
