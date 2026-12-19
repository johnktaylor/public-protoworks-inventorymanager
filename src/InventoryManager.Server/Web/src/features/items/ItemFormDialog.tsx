import { useCallback, useState } from "react";
import { getNode } from "../../api/nodesApi";
import type {
  ContainerChoiceDto,
  ItemTypeDto,
  NodeSummaryDto,
  ProfileDto,
} from "../../api/types";
import { ErrorNotice } from "../../components/ErrorNotice";
import { LoadingState } from "../../components/LoadingState";
import { Modal } from "../../components/Modal";
import { useAsync } from "../../hooks/useAsync";
import { AttachmentPanel } from "./AttachmentPanel";
import { ItemForm } from "./ItemForm";

export interface ItemFormDialogProps {
  /** `null` creates an item; an id edits that item. */
  itemId: string | null;
  itemTypes: readonly ItemTypeDto[];
  containers: readonly ContainerChoiceDto[];
  defaultContainerId: string | null;
  profiles?: readonly ProfileDto[];
  defaultProfileKey?: string | null;
  duplicatingNodeId?: string | null;
  onCancel: () => void;
  onSaved: (message: string) => void;
  onRequestDuplicate: (node: NodeSummaryDto) => void;
  onRequestMove: (node: NodeSummaryDto) => void;
  onRequestDelete: (node: NodeSummaryDto) => void;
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

export function ItemFormDialog({
  itemId,
  itemTypes,
  containers,
  defaultContainerId,
  profiles = [],
  defaultProfileKey = null,
  duplicatingNodeId = null,
  onCancel,
  onSaved,
  onRequestDuplicate,
  onRequestMove,
  onRequestDelete,
}: ItemFormDialogProps) {
  const [isSaving, setIsSaving] = useState(false);

  if (itemId === null) {
    return (
      <Modal title="New item" onClose={onCancel} wide busy={isSaving}>
        <ItemForm
          details={null}
          itemTypes={itemTypes}
          containers={containers}
          defaultContainerId={defaultContainerId}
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
    <EditItemDialog
      itemId={itemId}
      itemTypes={itemTypes}
      containers={containers}
      defaultContainerId={defaultContainerId}
      profiles={profiles}
      defaultProfileKey={defaultProfileKey}
      duplicatingNodeId={duplicatingNodeId}
      isSaving={isSaving}
      onSavingChange={setIsSaving}
      onCancel={onCancel}
      onSaved={onSaved}
      onRequestDuplicate={onRequestDuplicate}
      onRequestMove={onRequestMove}
      onRequestDelete={onRequestDelete}
    />
  );
}

interface EditItemDialogProps extends Omit<ItemFormDialogProps, "itemId">, SavingState {
  itemId: string;
}

function EditItemDialog({
  itemId,
  itemTypes,
  containers,
  defaultContainerId,
  profiles = [],
  defaultProfileKey = null,
  duplicatingNodeId = null,
  isSaving,
  onSavingChange,
  onCancel,
  onSaved,
  onRequestDuplicate,
  onRequestMove,
  onRequestDelete,
}: EditItemDialogProps) {
  const loadDetails = useCallback((signal: AbortSignal) => getNode(itemId, signal), [itemId]);
  const detailsState = useAsync(loadDetails);
  const details = detailsState.data;

  if (details === null) {
    return (
      <Modal title="Item" onClose={onCancel}>
        {detailsState.error === null ? (
          <LoadingState label="Loading item…" />
        ) : (
          <ErrorNotice message={detailsState.error.message} onRetry={detailsState.reload} />
        )}
      </Modal>
    );
  }

  if (details.itemKind === "Attachment") {
    return (
      <Modal title={`Attachment "${details.name}"`} onClose={onCancel}>
        <AttachmentPanel
          details={details}
          isDuplicating={duplicatingNodeId === details.id}
          isDuplicateDisabled={duplicatingNodeId !== null}
          onDuplicate={() => {
            onRequestDuplicate(details);
          }}
          onMove={() => {
            onRequestMove(details);
          }}
          onDelete={() => {
            onRequestDelete(details);
          }}
        />
      </Modal>
    );
  }

  return (
    <Modal title="Edit item" onClose={onCancel} wide busy={isSaving}>
      <ItemForm
        details={details}
        itemTypes={itemTypes}
        containers={containers}
        defaultContainerId={defaultContainerId}
        profiles={profiles}
        defaultProfileKey={defaultProfileKey}
        isSaving={isSaving}
        onSavingChange={onSavingChange}
        onCancel={onCancel}
        onSaved={onSaved}
      />
    </Modal>
  );
}
