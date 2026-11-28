import { useId, useState } from "react";
import { toApiError } from "../../api/client";
import { deleteContainer } from "../../api/nodesApi";
import type { DeleteContainerMode, DeleteContainerResultDto, NodeSummaryDto } from "../../api/types";
import { ErrorNotice } from "../../components/ErrorNotice";
import { Modal } from "../../components/Modal";
import { formatCount } from "../../components/nodeActions";

export interface ContainerDeleteDialogProps {
  node: NodeSummaryDto;
  onCancel: () => void;
  onDeleted: (message: string) => void;
  /** Where focus returns when the dialog closes; the row itself is removed. */
  getReturnFocus?: () => HTMLElement | null;
}

export function ContainerDeleteDialog({
  node,
  onCancel,
  onDeleted,
  getReturnFocus,
}: ContainerDeleteDialogProps) {
  const modeGroupName = useId();
  const [mode, setMode] = useState<DeleteContainerMode>("reparent");
  const [isDeleting, setIsDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(): Promise<void> {
    setError(null);
    setIsDeleting(true);
    try {
      const result = await deleteContainer(node.id, mode);
      onDeleted(describeResult(node.name, mode, result));
    } catch (deleteError) {
      setError(toApiError(deleteError).message);
    } finally {
      setIsDeleting(false);
    }
  }

  return (
    <Modal
      title={`Delete "${node.name}"`}
      onClose={onCancel}
      busy={isDeleting}
      getReturnFocus={getReturnFocus}
      footer={
        <>
          <button type="button" className="btn" onClick={onCancel} disabled={isDeleting}>
            Cancel
          </button>
          <button
            type="button"
            className="btn btn-danger"
            disabled={isDeleting}
            onClick={() => {
              void submit();
            }}
          >
            {isDeleting ? "Deleting…" : "Delete container"}
          </button>
        </>
      }
    >
      <p>
        This container holds {formatCount(node.childCount, "direct child", "direct children")}.
        Choose what happens to them; this cannot be undone.
      </p>

      <fieldset className="radio-group">
        <legend>What should happen to the contents?</legend>
        <label>
          <input
            type="radio"
            name={modeGroupName}
            value="reparent"
            checked={mode === "reparent"}
            disabled={isDeleting}
            onChange={() => {
              setMode("reparent");
            }}
          />
          <span>
            Keep the contents
            <span className="field-hint">
              Direct children move to Unallocated so nothing is lost.
            </span>
          </span>
        </label>
        <label>
          <input
            type="radio"
            name={modeGroupName}
            value="cascade"
            checked={mode === "cascade"}
            disabled={isDeleting}
            onChange={() => {
              setMode("cascade");
            }}
          />
          <span>
            Delete the contents
            <span className="field-hint">
              Every container and item inside is deleted with it.
            </span>
          </span>
        </label>
      </fieldset>

      {error !== null && <ErrorNotice message={error} />}
    </Modal>
  );
}

function describeResult(
  name: string,
  mode: DeleteContainerMode,
  result: DeleteContainerResultDto,
): string {
  const removed = joinCounts(
    result.deletedContainers,
    result.deletedItems,
    "container",
    "item",
  );

  if (mode === "cascade") {
    return `Deleted "${name}"${removed === "" ? "." : ` with ${removed}.`}`;
  }

  const moved = joinCounts(
    result.reparentedContainers,
    result.reparentedItems,
    "container",
    "item",
  );
  return `Deleted "${name}". ${
    moved === "" ? "It had no direct children to move." : `${moved} moved to Unallocated.`
  }`;
}

function joinCounts(
  containerCount: number,
  itemCount: number,
  containerLabel: string,
  itemLabel: string,
): string {
  const parts: string[] = [];
  if (containerCount > 0) {
    parts.push(formatCount(containerCount, containerLabel));
  }
  if (itemCount > 0) {
    parts.push(formatCount(itemCount, itemLabel));
  }
  return parts.join(" and ");
}
