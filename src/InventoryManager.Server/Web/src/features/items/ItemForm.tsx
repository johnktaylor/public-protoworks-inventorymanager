import { useId, useRef, useState } from "react";
import type { FormEvent } from "react";
import { createItem, updateItem } from "../../api/nodesApi";
import type {
  ContainerChoiceDto,
  CreateItemDto,
  ItemListEntryDto,
  ItemTypeDto,
  NodeDetailsDto,
  ProfileDto,
  UpdateItemDto,
} from "../../api/types";
import { ContainerSelect } from "../../components/ContainerSelect";
import { ErrorNotice } from "../../components/ErrorNotice";
import { FormField } from "../../components/FormField";
import { describeSaveFailure } from "../nodes/saveConflict";
import { DynamicFields } from "../types/DynamicFields";
import {
  countUnrepresentableValues,
  draftValuesFromDetails,
  toFieldValueDtos,
  validateFieldDrafts,
} from "../types/fieldValues";
import type { FieldDraftValues, FieldErrors } from "../types/fieldValues";
import {
  ALL_PROFILES_VALUE,
  matchesProfileFilter,
  resolveInitialProfileKey,
} from "../types/profileFilter";
import { isContentItemKind } from "./itemKind";
import { MAX_NOTE_LENGTH } from "./itemContentLimits";
import type { ListEntryDraft } from "./itemContentLimits";
import { ListEntriesEditor } from "./ListEntriesEditor";

export interface ItemFormProps {
  details: NodeDetailsDto | null;
  itemTypes: readonly ItemTypeDto[];
  containers: readonly ContainerChoiceDto[];
  defaultContainerId: string | null;
  profiles?: readonly ProfileDto[];
  defaultProfileKey?: string | null;
  /** Owned by the dialog so it can keep the modal open while a save is in flight. */
  isSaving: boolean;
  onSavingChange: (isSaving: boolean) => void;
  onCancel: () => void;
  onSaved: (message: string) => void;
}

export function ItemForm({
  details,
  itemTypes,
  containers,
  defaultContainerId,
  profiles = [],
  defaultProfileKey = null,
  isSaving,
  onSavingChange,
  onCancel,
  onSaved,
}: ItemFormProps) {
  const nameId = useId();
  const profileId = useId();
  const typeId = useId();
  const quantityId = useId();
  const expiryId = useId();
  const maintenanceId = useId();
  const noteId = useId();
  const fieldIdPrefix = useId();
  const entryKeyRef = useRef(0);

  const isEditing = details !== null;
  const existingType =
    details === null ? null : (itemTypes.find((type) => type.id === details.typeId) ?? null);

  const [selectedProfileKey, setSelectedProfileKey] = useState(() =>
    resolveInitialProfileKey(profiles, defaultProfileKey, existingType),
  );
  const [name, setName] = useState(details?.name ?? "");
  const [selectedTypeId, setSelectedTypeId] = useState(() => {
    if (details !== null) {
      return details.typeId;
    }
    const initialProfile = resolveInitialProfileKey(profiles, defaultProfileKey, null);
    const eligible = itemTypes.filter((type) => type.kind !== "Attachment");
    const matching = eligible.filter((type) => matchesProfileFilter(type, initialProfile));
    return matching.find((type) => !isContentItemKind(type.kind))?.id ?? matching[0]?.id ?? "";
  });
  const [containerId, setContainerId] = useState(
    details?.parentContainerId ?? defaultContainerId ?? "",
  );
  const [quantity, setQuantity] = useState(() =>
    details?.quantity === null || details?.quantity === undefined
      ? "1"
      : String(details.quantity),
  );
  const [expiryDate, setExpiryDate] = useState(details?.expiryDate ?? "");
  const [maintenanceDate, setMaintenanceDate] = useState(details?.maintenanceDate ?? "");
  const [drafts, setDrafts] = useState<FieldDraftValues>(() =>
    details === null
      ? {}
      : draftValuesFromDetails(
          itemTypes.find((type) => type.id === details.typeId)?.fields ?? [],
          details.fieldValues,
        ),
  );
  const [noteText, setNoteText] = useState(details?.noteText ?? "");
  const [listEntries, setListEntries] = useState<ListEntryDraft[]>(() =>
    (details?.listEntries ?? []).map((entry, index) => toDraftEntry(entry, index)),
  );

  const [formErrors, setFormErrors] = useState<Record<string, string>>({});
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [entryErrors, setEntryErrors] = useState<Record<string, string>>({});
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [typeChangeConfirmed, setTypeChangeConfirmed] = useState(false);
  const [expectedUpdatedAt, setExpectedUpdatedAt] = useState(details?.updatedAt ?? null);

  const selectedType = itemTypes.find((type) => type.id === selectedTypeId) ?? null;
  const definitions = selectedType?.fields ?? [];
  const kind = selectedType?.kind ?? null;
  const showQuantity = kind === null || kind === "Food" || kind === "Equipment";
  const showExpiryDate = kind === "Food";
  const showMaintenanceDate = kind === "Equipment";
  const typeChanged = details !== null && selectedTypeId !== details.typeId;
  // Values the server would delete on save: every stored value when the type
  // changed, plus any orphaned value whose definition is already gone.
  const droppedStoredValues =
    details === null ? 0 : countUnrepresentableValues(definitions, details.fieldValues);
  const requiresDiscardConfirmation = typeChanged || droppedStoredValues > 0;
  const canSave = !isSaving && !(requiresDiscardConfirmation && !typeChangeConfirmed);

  // Note and List items can be created, and an existing item keeps its kind for
  // life. Attachment items are read-only here, so they are never offered.
  const kindEligibleTypes = itemTypes.filter((type) => {
    if (type.kind === "Attachment") {
      return details !== null && type.id === details.typeId;
    }
    if (isContentItemKind(type.kind)) {
      return details === null || type.id === details.typeId;
    }
    return details === null || !isContentItemKind(details.itemKind);
  });

  const showProfileFilter =
    profiles.length > 0 && (details === null || !isContentItemKind(details.itemKind));

  const selectableTypes = showProfileFilter
    ? kindEligibleTypes.filter((type) => matchesProfileFilter(type, selectedProfileKey))
    : kindEligibleTypes;

  function createEntry(): ListEntryDraft {
    entryKeyRef.current += 1;
    return { key: `new-${entryKeyRef.current}`, id: null, text: "", isChecked: false };
  }

  function handleProfileChange(nextProfileKey: string): void {
    setSelectedProfileKey(nextProfileKey);
    const nextTypes = kindEligibleTypes.filter((type) =>
      matchesProfileFilter(type, nextProfileKey),
    );
    if (!nextTypes.some((type) => type.id === selectedTypeId)) {
      const nextDefault =
        nextTypes.find((type) => !isContentItemKind(type.kind)) ?? nextTypes[0] ?? null;
      setSelectedTypeId(nextDefault?.id ?? "");
      setFieldErrors({});
      setTypeChangeConfirmed(false);
    }
  }

  function handleTypeChange(nextTypeId: string): void {
    // Drafts are kept, not pruned: switching type and back must not lose the
    // values that belong to the type being returned to. Only the final type's
    // definitions are sent, and using any of them requires the confirmation.
    setSelectedTypeId(nextTypeId);
    setFieldErrors({});
    setTypeChangeConfirmed(false);
  }

  async function submit(): Promise<void> {
    const trimmedName = name.trim();
    const nextFormErrors: Record<string, string> = {};
    if (trimmedName === "") {
      nextFormErrors.name = "Enter a name.";
    }
    if (selectedTypeId === "" || !selectableTypes.some((type) => type.id === selectedTypeId)) {
      nextFormErrors.type = "Choose an item type.";
    }
    if (containerId === "") {
      nextFormErrors.container = "Choose a container.";
    }
    if (showQuantity) {
      const parsedQuantity = Number(quantity);
      if (quantity.trim() === "" || !Number.isFinite(parsedQuantity)) {
        nextFormErrors.quantity = "Enter a quantity.";
      } else if (parsedQuantity < 0) {
        nextFormErrors.quantity = "Quantity cannot be negative.";
      }
    }

    const nextFieldErrors = validateFieldDrafts(definitions, drafts);

    const nextEntryErrors: Record<string, string> = {};
    if (kind === "List") {
      for (const entry of listEntries) {
        if (entry.text.trim() === "") {
          nextEntryErrors[entry.key] = "Entry text is required.";
        }
      }
    }

    setFormErrors(nextFormErrors);
    setFieldErrors(nextFieldErrors);
    setEntryErrors(nextEntryErrors);

    const hasErrors =
      Object.keys(nextFormErrors).length > 0 ||
      Object.keys(nextFieldErrors).length > 0 ||
      Object.keys(nextEntryErrors).length > 0;
    if (hasErrors) {
      return;
    }

    const body: CreateItemDto = {
      name: trimmedName,
      itemTypeId: selectedTypeId,
      containerId,
      quantity: showQuantity ? Number(quantity) : 0,
      // Both dates are always sent from their loaded/edited state. A field that
      // is hidden for this kind still carries its stored value, so switching
      // between Food and Equipment cannot delete the other date.
      expiryDate: expiryDate === "" ? null : expiryDate,
      maintenanceDate: maintenanceDate === "" ? null : maintenanceDate,
      fieldValues: toFieldValueDtos(definitions, drafts),
    };

    if (kind === "Note") {
      // An empty string clears the stored note; the server trims whitespace.
      body.noteText = noteText;
    }
    if (kind === "List") {
      body.listEntries = listEntries.map(toListEntryDto);
    }

    setSubmitError(null);
    onSavingChange(true);
    try {
      if (details === null) {
        await createItem(body);
        onSaved(`Item "${trimmedName}" created.`);
      } else {
        const update: UpdateItemDto = {
          name: body.name,
          itemTypeId: body.itemTypeId,
          containerId,
          quantity: body.quantity,
          expiryDate: body.expiryDate,
          maintenanceDate: body.maintenanceDate,
          fieldValues: body.fieldValues,
          expectedUpdatedAt,
        };
        if (body.noteText !== undefined) {
          update.noteText = body.noteText;
        }
        if (body.listEntries !== undefined) {
          update.listEntries = body.listEntries;
        }
        if (requiresDiscardConfirmation) {
          update.confirmTypeChange = true;
        }
        await updateItem(details.id, update);
        onSaved(`Item "${trimmedName}" updated.`);
      }
    } catch (error) {
      setSubmitError(await describeSaveFailure(error, details?.id ?? null, setExpectedUpdatedAt));
    } finally {
      onSavingChange(false);
    }
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  return (
    <form className="form" onSubmit={handleSubmit} noValidate>
      <FormField id={nameId} label="Name" required error={formErrors.name ?? null}>
        {(controlProps) => (
          <input
            {...controlProps}
            type="text"
            value={name}
            disabled={isSaving}
            maxLength={200}
            onChange={(event) => {
              setName(event.target.value);
            }}
          />
        )}
      </FormField>

      {showProfileFilter && (
        <FormField id={profileId} label="Profile">
          {(controlProps) => (
            <select
              {...controlProps}
              value={selectedProfileKey}
              disabled={isSaving}
              onChange={(event) => {
                handleProfileChange(event.target.value);
              }}
            >
              <option value={ALL_PROFILES_VALUE}>All profiles</option>
              {profiles.map((profile) => (
                <option key={profile.key} value={profile.key}>
                  {profile.name}
                </option>
              ))}
            </select>
          )}
        </FormField>
      )}

      <FormField
        id={typeId}
        label="Item type"
        required
        error={formErrors.type ?? null}
        hint={
          selectableTypes.length === 0
            ? "No item types match this profile. Choose another profile."
            : null
        }
      >
        {(controlProps) => (
          <select
            {...controlProps}
            value={selectedTypeId}
            disabled={isSaving || selectableTypes.length <= 1}
            onChange={(event) => {
              handleTypeChange(event.target.value);
            }}
          >
            {selectableTypes.length === 0 ? (
              <option value="">No matching item types</option>
            ) : (
              selectableTypes.map((type) => (
                <option key={type.id} value={type.id}>
                  {type.name}
                </option>
              ))
            )}
          </select>
        )}
      </FormField>

      <ContainerSelect
        label="Container"
        containers={containers}
        value={containerId}
        onChange={setContainerId}
        required
        disabled={isSaving}
        error={formErrors.container ?? null}
        hint="Where this item is stored."
      />

      {showQuantity && (
        <FormField
          id={quantityId}
          label="Quantity"
          required
          error={formErrors.quantity ?? null}
        >
          {(controlProps) => (
            <input
              {...controlProps}
              type="number"
              inputMode="decimal"
              step="any"
              min="0"
              value={quantity}
              disabled={isSaving}
              onChange={(event) => {
                setQuantity(event.target.value);
              }}
            />
          )}
        </FormField>
      )}

      {showExpiryDate && (
        <FormField id={expiryId} label="Expiry date" hint="Optional. Use yyyy-mm-dd.">
          {(controlProps) => (
            <input
              {...controlProps}
              type="date"
              value={expiryDate}
              disabled={isSaving}
              onChange={(event) => {
                setExpiryDate(event.target.value);
              }}
            />
          )}
        </FormField>
      )}

      {showMaintenanceDate && (
        <FormField id={maintenanceId} label="Maintenance date" hint="Optional. Use yyyy-mm-dd.">
          {(controlProps) => (
            <input
              {...controlProps}
              type="date"
              value={maintenanceDate}
              disabled={isSaving}
              onChange={(event) => {
                setMaintenanceDate(event.target.value);
              }}
            />
          )}
        </FormField>
      )}

      {requiresDiscardConfirmation && (
        <div className="notice notice-warning" role="status">
          <p>
            {typeChanged
              ? "The new type has different fields. Values that no longer apply are discarded when you save."
              : "Stored values that no longer exist on this type are discarded when you save."}
          </p>
          <label className="checkbox">
            <input
              type="checkbox"
              checked={typeChangeConfirmed}
              disabled={isSaving}
              onChange={(event) => {
                setTypeChangeConfirmed(event.target.checked);
              }}
            />
            Discard values that no longer apply
          </label>
        </div>
      )}

      <DynamicFields
        idPrefix={fieldIdPrefix}
        definitions={definitions}
        values={drafts}
        errors={fieldErrors}
        disabled={isSaving}
        onChange={(definitionId, value) => {
          setDrafts((current) => ({ ...current, [definitionId]: value }));
        }}
      />

      {kind === "Note" && (
        <FormField
          id={noteId}
          label="Note text"
          hint={`Up to ${MAX_NOTE_LENGTH.toLocaleString()} characters. Saving an empty note clears it.`}
        >
          {(controlProps) => (
            <textarea
              {...controlProps}
              rows={8}
              maxLength={MAX_NOTE_LENGTH}
              value={noteText}
              disabled={isSaving}
              onChange={(event) => {
                setNoteText(event.target.value);
              }}
            />
          )}
        </FormField>
      )}

      {kind === "List" && (
        <ListEntriesEditor
          entries={listEntries}
          errors={entryErrors}
          disabled={isSaving}
          onChange={setListEntries}
          createEntry={createEntry}
        />
      )}

      {submitError !== null && <ErrorNotice message={submitError} />}

      <div className="form-actions">
        <button type="button" className="btn" onClick={onCancel} disabled={isSaving}>
          Cancel
        </button>
        <button type="submit" className="btn btn-primary" disabled={!canSave}>
          {isSaving ? "Saving…" : isEditing ? "Save changes" : "Create item"}
        </button>
      </div>
    </form>
  );
}

function toDraftEntry(entry: ItemListEntryDto, index: number): ListEntryDraft {
  return {
    key: entry.id ?? `existing-${index}`,
    id: entry.id ?? null,
    text: entry.text,
    isChecked: entry.isChecked,
  };
}

function toListEntryDto(entry: ListEntryDraft): ItemListEntryDto {
  const text = entry.text.trim();
  if (entry.id === null) {
    return { text, isChecked: entry.isChecked };
  }
  return { id: entry.id, text, isChecked: entry.isChecked };
}
