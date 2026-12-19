using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// A transient, read-only virtual grouping of two or more identical ordinary
/// items in the same container. Never stored as a database row.
/// </summary>
public sealed record VirtualItemGroup(
    string GroupKey,
    Guid ContainerId,
    string Name,
    Guid ItemTypeId,
    string TypeName,
    string? TypeIconKey,
    ItemKind ItemKind,
    double TotalQuantity,
    double MinimumQuantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    IReadOnlyList<FieldValueView> FieldValues,
    IReadOnlyList<NodeSummary> Members);
