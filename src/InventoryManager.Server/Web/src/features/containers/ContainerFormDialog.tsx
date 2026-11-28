import { useCallback, useId, useMemo, useState } from "react";
import type { FormEvent } from "react";
import { createContainer, getNode, updateContainer } from "../../api/nodesApi";
import type {
  ContainerChoiceDto,
  ContainerTypeDto,
  CreateContainerDto,
  NodeDetailsDto,
  ProfileDto,
  UpdateContainerDto,
} from "../../api/types";
import { ContainerSelect } from "../../components/ContainerSelect";
import { ErrorNotice } from "../../components/ErrorNotice";
import { FormField } from "../../components/FormField";
import { LoadingState } from "../../components/LoadingState";
import { Modal } from "../../components/Modal";
import { useAsync } from "../../hooks/useAsync";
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
import { collectSubtreeIds } from "./containerTree";

export interface ContainerFormDialogProps {
  /** `null` creates a container; an id edits that container. */
  containerId: string | null;
  containers: readonly ContainerChoiceDto[];
  containerTypes: readonly ContainerTypeDto[];
  defaultParentId: string | null;
  profiles?: readonly ProfileDto[];
  defaultProfileKey?: string | null;
  onCancel: () => void;
  onSaved: (message: string) => void;
}

/**
 * The dialog owns dismissal, so it owns the saving flag: while a save is in
 * flight the modal cannot be closed by Escape, the header button, or an overlay
 * click. The form reports the save lifecycle back through `onSavingChange`.
 */
interface SavingState {
  isSaving: boolean;
  onSavingChange: (isSaving: boolean) => void;
}

export function ContainerFormDialog({
  containerId,
  containers,
  containerTypes,
  defaultParentId,
  profiles = [],
  defaultProfileKey = null,
  onCancel,
  onSaved,
}: ContainerFormDialogProps) {
  const [isSaving, setIsSaving] = useState(false);

  if (containerId === null) {
    return (
      <Modal title="New container" onClose={onCancel} busy={isSaving}>
        <ContainerForm
          details={null}
          containers={containers}
          containerTypes={containerTypes}
          defaultParentId={defaultParentId}
          profiles={profiles}
          defaultProfileKey={defaultProfileKey}
          isSaving={isSaving}
          onSavingChange={setIsSaving}
          onCancel={onCancel}
          onSaved={onSaved}
        />
      </Modal>
    );
  }

  return (
    <EditContainerDialog
      containerId={containerId}
      containers={containers}
      containerTypes={containerTypes}
      profiles={profiles}
      defaultProfileKey={defaultProfileKey}
      isSaving={isSaving}
      onSavingChange={setIsSaving}
      onCancel={onCancel}
      onSaved={onSaved}
    />
  );
}

interface EditContainerDialogProps extends SavingState {
  containerId: string;
  containers: readonly ContainerChoiceDto[];
  containerTypes: readonly ContainerTypeDto[];
  profiles: readonly ProfileDto[];
  defaultProfileKey: string | null;
  onCancel: () => void;
  onSaved: (message: string) => void;
}

function EditContainerDialog({
  containerId,
  containers,
  containerTypes,
  profiles,
  defaultProfileKey,
  isSaving,
  onSavingChange,
  onCancel,
  onSaved,
}: EditContainerDialogProps) {
  const loadDetails = useCallback(
    (signal: AbortSignal) => getNode(containerId, signal),
    [containerId],
  );
  const detailsState = useAsync(loadDetails);

  return (
    <Modal title="Edit container" onClose={onCancel} busy={isSaving}>
      {detailsState.data === null ? (
        detailsState.error === null ? (
          <LoadingState label="Loading container…" />
        ) : (
          <ErrorNotice message={detailsState.error.message} onRetry={detailsState.reload} />
        )
      ) : (
        <ContainerForm
          details={detailsState.data}
          containers={containers}
          containerTypes={containerTypes}
          defaultParentId={null}
          profiles={profiles}
          defaultProfileKey={defaultProfileKey}
          isSaving={isSaving}
          onSavingChange={onSavingChange}
          onCancel={onCancel}
          onSaved={onSaved}
        />
      )}
    </Modal>
  );
}

interface ContainerFormProps extends SavingState {
  details: NodeDetailsDto | null;
  containers: readonly ContainerChoiceDto[];
  containerTypes: readonly ContainerTypeDto[];
  defaultParentId: string | null;
  profiles: readonly ProfileDto[];
  defaultProfileKey: string | null;
  onCancel: () => void;
  onSaved: (message: string) => void;
}

function ContainerForm({
  details,
  containers,
  containerTypes,
  defaultParentId,
  profiles,
  defaultProfileKey,
  isSaving,
  onSavingChange,
  onCancel,
  onSaved,
}: ContainerFormProps) {
  const nameId = useId();
  const profileId = useId();
  const typeId = useId();
  const fieldIdPrefix = useId();

  const isEditing = details !== null;
  const existingType =
    details === null ? null : (containerTypes.find((type) => type.id === details.typeId) ?? null);

  const [selectedProfileKey, setSelectedProfileKey] = useState(() =>
    resolveInitialProfileKey(profiles, defaultProfileKey, existingType),
  );
  const [name, setName] = useState(details?.name ?? "");
  const [selectedTypeId, setSelectedTypeId] = useState(() => {
    if (details !== null) {
      return details.typeId;
    }
    const initialProfile = resolveInitialProfileKey(profiles, defaultProfileKey, null);
    const matching = containerTypes.filter((type) => matchesProfileFilter(type, initialProfile));
    return matching[0]?.id ?? "";
  });
  const [parentContainerId, setParentContainerId] = useState(
    details?.parentContainerId ?? defaultParentId ?? "",
  );
  const [drafts, setDrafts] = useState<FieldDraftValues>(() =>
    details === null
      ? {}
      : draftValuesFromDetails(
          containerTypes.find((type) => type.id === details.typeId)?.fields ?? [],
          details.fieldValues,
        ),
  );
  const [formErrors, setFormErrors] = useState<Record<string, string>>({});
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [typeChangeConfirmed, setTypeChangeConfirmed] = useState(false);
  const [expectedUpdatedAt, setExpectedUpdatedAt] = useState(details?.updatedAt ?? null);

  const selectedType = containerTypes.find((type) => type.id === selectedTypeId) ?? null;
  const definitions = selectedType?.fields ?? [];
  const typeChanged = details !== null && selectedTypeId !== details.typeId;
  // Values the server would delete on save: every stored value when the type
  // changed, plus any orphaned value whose definition is already gone.
  const droppedStoredValues =
    details === null ? 0 : countUnrepresentableValues(definitions, details.fieldValues);
  const requiresDiscardConfirmation = typeChanged || droppedStoredValues > 0;
  const canSave = !isSaving && !(requiresDiscardConfirmation && !typeChangeConfirmed);

  const blockedParents = useMemo(() => {
    const blocked = new Map<string, string>();
    if (details === null) {
      return blocked;
    }
    for (const blockedId of collectSubtreeIds(containers, details.id)) {
      blocked.set(blockedId, "cannot move here");
    }
    return blocked;
  }, [containers, details]);

  const showProfileFilter = profiles.length > 0;
  const selectableContainerTypes = showProfileFilter
    ? containerTypes.filter((type) => matchesProfileFilter(type, selectedProfileKey))
    : containerTypes;

  function handleProfileChange(nextProfileKey: string): void {
    setSelectedProfileKey(nextProfileKey);
    const nextTypes = containerTypes.filter((type) => matchesProfileFilter(type, nextProfileKey));
    if (!nextTypes.some((type) => type.id === selectedTypeId)) {
      setSelectedTypeId(nextTypes[0]?.id ?? "");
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
    if (
      selectedTypeId === "" ||
      !selectableContainerTypes.some((type) => type.id === selectedTypeId)
    ) {
      nextFormErrors.type = "Choose a container type.";
    }
    if (parentContainerId === "" && (details === null || details.canMove)) {
      nextFormErrors.parent = "Choose a parent container.";
    }

    const nextFieldErrors = validateFieldDrafts(definitions, drafts);
    setFormErrors(nextFormErrors);
    setFieldErrors(nextFieldErrors);

    if (Object.keys(nextFormErrors).length > 0 || Object.keys(nextFieldErrors).length > 0) {
      return;
    }

    const body: CreateContainerDto = {
      name: trimmedName,
      containerTypeId: selectedTypeId,
      parentContainerId,
      fieldValues: toFieldValueDtos(definitions, drafts),
    };

    setSubmitError(null);
    onSavingChange(true);
    try {
      if (details === null) {
        await createContainer(body);
        onSaved(`Container "${trimmedName}" created.`);
      } else {
        const update: UpdateContainerDto = {
          ...body,
          expectedUpdatedAt,
        };
        if (requiresDiscardConfirmation) {
          update.confirmTypeChange = true;
        }
        await updateContainer(details.id, update);
        onSaved(`Container "${trimmedName}" updated.`);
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
        label="Container type"
        required
        error={formErrors.type ?? null}
        hint={
          selectableContainerTypes.length === 0
            ? "No container types match this profile. Choose another profile."
            : null
        }
      >
        {(controlProps) => (
          <select
            {...controlProps}
            value={selectedTypeId}
            disabled={isSaving || selectableContainerTypes.length === 0}
            onChange={(event) => {
              handleTypeChange(event.target.value);
            }}
          >
            {selectableContainerTypes.length === 0 ? (
              <option value="">No matching container types</option>
            ) : (
              selectableContainerTypes.map((type) => (
                <option key={type.id} value={type.id}>
                  {type.name}
                </option>
              ))
            )}
          </select>
        )}
      </FormField>

      {details !== null && !details.canMove ? (
        <div className="field">
          <span className="field-label">Parent container</span>
          <p className="field-static">Root</p>
          <p className="field-hint">
            This system container sits directly under Root and cannot be moved.
          </p>
        </div>
      ) : (
        <ContainerSelect
          label="Parent container"
          containers={containers}
          value={parentContainerId}
          onChange={setParentContainerId}
          blocked={blockedParents}
          required
          error={formErrors.parent ?? null}
          disabled={isSaving}
          hint="Choose where this container lives."
        />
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

      {submitError !== null && <ErrorNotice message={submitError} />}

      <div className="form-actions">
        <button type="button" className="btn" onClick={onCancel} disabled={isSaving}>
          Cancel
        </button>
        <button type="submit" className="btn btn-primary" disabled={!canSave}>
          {isSaving ? "Saving…" : isEditing ? "Save changes" : "Create container"}
        </button>
      </div>
    </form>
  );
}
