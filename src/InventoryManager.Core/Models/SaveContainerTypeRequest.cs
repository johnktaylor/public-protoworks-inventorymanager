namespace InventoryManager.Core.Models;

/// <summary>
/// Creates or replaces a container type and its field definitions.
/// </summary>
/// <param name="ExpectedRemovedFieldIds">
/// Optional. When supplied, the field definitions this save actually removes
/// must be exactly this set, or the save is refused and nothing is written.
/// Null means "no expectation"; see <see cref="SaveItemTypeRequest"/> for why a
/// caller that confirmed a removal supplies the ids it enumerated.
/// </param>
public sealed record SaveContainerTypeRequest(
    Guid? Id,
    string Name,
    IReadOnlyList<FieldDefinitionRequest> Fields,
    bool ConfirmRemoveFields = false,
    string? IconKey = null,
    bool UseAutomaticIcon = false,
    IReadOnlyList<Guid>? ExpectedRemovedFieldIds = null);
