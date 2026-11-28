using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// Creates or replaces an item type and its field definitions. Removing a
/// field deletes its values, so the caller must set
/// <paramref name="ConfirmRemoveFields"/> explicitly.
/// </summary>
/// <param name="ExpectedRemovedFieldIds">
/// Optional. When supplied, the field definitions this save actually removes
/// must be exactly this set, or the save is refused and nothing is written. A
/// caller that told the user which fields would be deleted passes the ids it
/// enumerated, so a field another writer added in the meantime cannot be
/// deleted on that approval. Null means "no expectation".
/// </param>
public sealed record SaveItemTypeRequest(
    Guid? Id,
    string Name,
    ItemKind Kind,
    IReadOnlyList<FieldDefinitionRequest> Fields,
    bool ConfirmRemoveFields = false,
    string? IconKey = null,
    bool UseAutomaticIcon = false,
    IReadOnlyList<Guid>? ExpectedRemovedFieldIds = null);
