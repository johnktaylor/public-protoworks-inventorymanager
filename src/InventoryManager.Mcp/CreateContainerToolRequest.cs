using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>
/// MCP input payload for creating a container. Container writes over MCP
/// specify name, type, parent, and field values only; virtual item grouping
/// remains a UI display setting.
/// </summary>
public sealed record CreateContainerToolRequest(
    string Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueInput> FieldValues);
