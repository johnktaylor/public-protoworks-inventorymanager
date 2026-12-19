import { useMemo, useState } from "react";
import { toApiError } from "../../api/client";
import { moveContainer, moveItem, moveVirtualGroup } from "../../api/nodesApi";
import type {
  ContainerChoiceDto,
  NodeSummaryDto,
  VirtualItemGroupDto,
} from "../../api/types";
import { ContainerSelect } from "../../components/ContainerSelect";
import { ErrorNotice } from "../../components/ErrorNotice";
import { Modal } from "../../components/Modal";
import { canMoveNode } from "../../components/nodeActions";
import { collectSubtreeIds } from "./containerTree";

export interface MoveNodeDialogProps {
  node?: NodeSummaryDto;
  virtualGroup?: VirtualItemGroupDto;
  containers: readonly ContainerChoiceDto[];
  onCancel: () => void;
  onMoved: (message: string) => void;
  /** Where focus returns when the dialog closes; the row itself moves away. */
  getReturnFocus?: () => HTMLElement | null;
}

export function MoveNodeDialog({
  node,
  virtualGroup,
  containers,
  onCancel,
  onMoved,
  getReturnFocus,
}: MoveNodeDialogProps) {
  // Starts empty: the current parent is not a destination, and Move must not be
  // enabled until the user has actually chosen a different container.
  const [targetContainerId, setTargetContainerId] = useState("");
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const blockedTargets = useMemo(() => {
    const blocked = new Map<string, string>();

    if (virtualGroup !== undefined) {
      blocked.set(virtualGroup.containerId, "current location");
      return blocked;
    }

    if (node === undefined) {
      return blocked;
    }

    if (node.parentContainerId !== null && node.parentContainerId !== undefined) {
      blocked.set(node.parentContainerId, "current location");
    }

    if (node.kind === "Container") {
      // A container cannot become its own child, directly or deeper down.
      for (const descendantId of collectSubtreeIds(containers, node.id)) {
        blocked.set(descendantId, "cannot move here");
      }
    }

    return blocked;
  }, [containers, node, virtualGroup]);

  if (virtualGroup === undefined && node === undefined) {
    return null;
  }

  const isAllowed = virtualGroup !== undefined ? true : node !== undefined && canMoveNode(node);
  const canSave = !isSaving && isAllowed && targetContainerId !== "";

  const dialogTitle =
    virtualGroup !== undefined
      ? `Move "${virtualGroup.name}" group`
      : `Move "${node?.name ?? ""}"`;

  const hintText =
    virtualGroup !== undefined
      ? `All ${virtualGroup.members.length} ${virtualGroup.members.length === 1 ? "item" : "items"} in this virtual group will move to the chosen container.`
      : node?.kind === "Container"
        ? "The whole subtree moves with the container."
        : "The item keeps its type and field values.";

  async function submit(): Promise<void> {
    if (!isAllowed || targetContainerId === "") {
      return;
    }

    setError(null);
    setIsSaving(true);
    try {
      if (virtualGroup !== undefined) {
        const result = await moveVirtualGroup(
          virtualGroup.containerId,
          virtualGroup.groupKey,
          targetContainerId,
        );
        const countLabel = result.movedItems === 1 ? "1 item" : `${result.movedItems} items`;
        onMoved(`Moved ${countLabel} from "${virtualGroup.name}".`);
      } else if (node !== undefined) {
        if (node.kind === "Container") {
          await moveContainer(node.id, targetContainerId);
        } else {
          await moveItem(node.id, targetContainerId);
        }
        onMoved(`"${node.name}" moved.`);
      }
    } catch (moveError) {
      setError(toApiError(moveError).message);
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <Modal
      title={dialogTitle}
      onClose={onCancel}
      busy={isSaving}
      getReturnFocus={getReturnFocus}
      footer={
        <>
          <button type="button" className="btn" onClick={onCancel} disabled={isSaving}>
            Cancel
          </button>
          <button
            type="button"
            className="btn btn-primary"
            disabled={!canSave}
            onClick={() => {
              void submit();
            }}
          >
            {isSaving ? "Moving…" : "Move"}
          </button>
        </>
      }
    >
      {!isAllowed ? (
        <ErrorNotice message="This system container cannot be moved." />
      ) : (
        <ContainerSelect
          label="Destination container"
          containers={containers}
          value={targetContainerId}
          onChange={setTargetContainerId}
          blocked={blockedTargets}
          noneLabel="Choose a container…"
          required
          disabled={isSaving}
          hint={
            virtualGroup !== undefined
              ? null
              : "Containers that would create a loop are unavailable."
          }
        />
      )}
      <p className="field-hint">{hintText}</p>
      {error !== null && <ErrorNotice message={error} />}
    </Modal>
  );
}
