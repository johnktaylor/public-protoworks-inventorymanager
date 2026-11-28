using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.Core.Validation;

/// <summary>
/// Pure validation of configurable field values against the field definitions
/// of the owner's type. Database-facing checks (does the definition belong to
/// the owner's type?) are the service's job; this only enforces shape.
/// </summary>
public static class FieldValueValidator
{
    public sealed record FieldDefinitionSpec(Guid Id, string Name, FieldType FieldType, bool IsRequired);

    /// <summary>
    /// Returns the values worth storing: unknown fields, duplicates, and empty
    /// optional values are rejected or dropped, and required fields are checked.
    /// </summary>
    public static IReadOnlyList<FieldValueInput> Normalize(
        IReadOnlyList<FieldValueInput>? inputs,
        IReadOnlyCollection<FieldDefinitionSpec> definitions)
    {
        Dictionary<Guid, FieldDefinitionSpec> byId = definitions.ToDictionary(definition => definition.Id);
        List<FieldValueInput> normalized = [];
        List<string> errors = [];
        HashSet<Guid> seen = [];

        foreach (FieldValueInput input in inputs ?? [])
        {
            if (!byId.TryGetValue(input.FieldDefinitionId, out FieldDefinitionSpec? definition))
            {
                errors.Add($"Field '{input.FieldDefinitionId}' does not belong to the selected type.");
                continue;
            }

            if (!seen.Add(input.FieldDefinitionId))
            {
                errors.Add($"Field '{definition.Name}' was supplied more than once.");
                continue;
            }

            switch (definition.FieldType)
            {
                case FieldType.Number:
                    if (input.TextValue is not null)
                    {
                        errors.Add($"Field '{definition.Name}' expects a number.");
                        continue;
                    }

                    if (input.NumberValue is null)
                    {
                        continue;
                    }

                    if (!NumericRules.IsPlausibleNumber(input.NumberValue.Value))
                    {
                        errors.Add(
                            $"Field '{definition.Name}' must be a finite number between " +
                            $"-{NumericRules.MaxMagnitude:0} and {NumericRules.MaxMagnitude:0}.");
                        continue;
                    }

                    normalized.Add(input);
                    break;

                case FieldType.String:
                case FieldType.Text:
                    if (input.NumberValue is not null)
                    {
                        errors.Add($"Field '{definition.Name}' expects text.");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(input.TextValue))
                    {
                        continue;
                    }

                    string text = definition.FieldType == FieldType.String
                        ? input.TextValue.Trim()
                        : input.TextValue;

                    int maxLength = definition.FieldType == FieldType.String
                        ? FieldValueRules.MaxStringValueLength
                        : FieldValueRules.MaxTextValueLength;

                    if (text.Length > maxLength)
                    {
                        errors.Add($"Field '{definition.Name}' must be {maxLength} characters or fewer.");
                        continue;
                    }

                    normalized.Add(new FieldValueInput(input.FieldDefinitionId, null, text));
                    break;

                default:
                    errors.Add($"Field '{definition.Name}' has an unsupported field type.");
                    break;
            }
        }

        foreach (FieldDefinitionSpec definition in definitions)
        {
            if (!definition.IsRequired)
            {
                continue;
            }

            bool present = normalized.Any(value => value.FieldDefinitionId == definition.Id);
            if (!present)
            {
                errors.Add($"Field '{definition.Name}' is required.");
            }
        }

        if (errors.Count > 0)
        {
            throw new InventoryRuleException(string.Join(" ", errors));
        }

        return normalized;
    }
}
