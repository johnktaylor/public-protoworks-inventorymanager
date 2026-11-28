import type { FieldDefinitionDto } from "../../api/types";
import { FormField } from "../../components/FormField";
import type { FieldDraftValues, FieldErrors } from "./fieldValues";

export interface DynamicFieldsProps {
  idPrefix: string;
  definitions: readonly FieldDefinitionDto[];
  values: FieldDraftValues;
  errors: FieldErrors;
  disabled?: boolean;
  onChange: (fieldDefinitionId: string, value: string) => void;
}

/**
 * Renders the extra fields of the selected type. The field type decides the
 * control: a numeric input, a single-line input, or a multi-line text area.
 */
export function DynamicFields({
  idPrefix,
  definitions,
  values,
  errors,
  disabled = false,
  onChange,
}: DynamicFieldsProps) {
  if (definitions.length === 0) {
    return null;
  }

  const orderedDefinitions = definitions.toSorted(
    (left, right) => left.displayOrder - right.displayOrder,
  );

  return (
    <div className="field-group">
      {orderedDefinitions.map((definition) => {
        const controlId = `${idPrefix}-field-${definition.id}`;
        const value = values[definition.id] ?? "";
        const error = errors[definition.id] ?? null;

        return (
          <FormField
            key={definition.id}
            id={controlId}
            label={definition.name}
            hint={definition.helpText}
            error={error}
            required={definition.isRequired}
          >
            {(controlProps) => {
              if (definition.fieldType === "Text") {
                return (
                  <textarea
                    {...controlProps}
                    rows={4}
                    value={value}
                    disabled={disabled}
                    onChange={(event) => {
                      onChange(definition.id, event.target.value);
                    }}
                  />
                );
              }

              return (
                <input
                  {...controlProps}
                  type={definition.fieldType === "Number" ? "number" : "text"}
                  inputMode={definition.fieldType === "Number" ? "decimal" : undefined}
                  step={definition.fieldType === "Number" ? "any" : undefined}
                  value={value}
                  disabled={disabled}
                  onChange={(event) => {
                    onChange(definition.id, event.target.value);
                  }}
                />
              );
            }}
          </FormField>
        );
      })}
    </div>
  );
}
