import type { FieldDefinitionDto, FieldValueDto, FieldValueViewDto } from "../../api/types";

/** Raw form text per field definition id; converted to typed values on save. */
export type FieldDraftValues = Record<string, string>;

export type FieldErrors = Record<string, string>;

export function draftValuesFromDetails(
  definitions: readonly FieldDefinitionDto[],
  values: readonly FieldValueViewDto[],
): FieldDraftValues {
  const drafts: FieldDraftValues = {};
  const valuesByDefinitionId = new Map(values.map((value) => [value.fieldDefinitionId, value]));

  for (const definition of definitions) {
    const stored = valuesByDefinitionId.get(definition.id);
    if (stored === undefined) {
      drafts[definition.id] = "";
      continue;
    }
    drafts[definition.id] =
      definition.fieldType === "Number"
        ? (stored.numberValue ?? "").toString()
        : (stored.textValue ?? "");
  }

  return drafts;
}

/**
 * Counts stored values the selected type cannot represent. The server deletes
 * those values when the record is saved, so the editor must ask first.
 */
export function countUnrepresentableValues(
  definitions: readonly FieldDefinitionDto[],
  storedValues: readonly FieldValueViewDto[],
): number {
  const definitionIds = new Set(definitions.map((definition) => definition.id));
  return storedValues.filter((value) => !definitionIds.has(value.fieldDefinitionId)).length;
}

export function validateFieldDrafts(
  definitions: readonly FieldDefinitionDto[],
  drafts: FieldDraftValues,
): FieldErrors {
  const errors: FieldErrors = {};

  for (const definition of definitions) {
    const rawValue = (drafts[definition.id] ?? "").trim();
    if (rawValue === "") {
      if (definition.isRequired) {
        errors[definition.id] = "This field is required.";
      }
      continue;
    }
    if (definition.fieldType === "Number" && !Number.isFinite(Number(rawValue))) {
      errors[definition.id] = "Enter a number.";
    }
  }

  return errors;
}

/**
 * Sends one entry per field definition of the selected type. Drafts for fields
 * of other types are ignored, so switching type and back keeps the values that
 * belong to the type being saved. An empty draft is sent as an explicit null so
 * clearing a stored value is not read as "keep it".
 */
export function toFieldValueDtos(
  definitions: readonly FieldDefinitionDto[],
  drafts: FieldDraftValues,
): FieldValueDto[] {
  return definitions.map((definition) => {
    const rawValue = (drafts[definition.id] ?? "").trim();
    if (definition.fieldType === "Number") {
      return {
        fieldDefinitionId: definition.id,
        numberValue: rawValue === "" ? null : Number(rawValue),
      };
    }
    return {
      fieldDefinitionId: definition.id,
      textValue: rawValue === "" ? null : rawValue,
    };
  });
}
