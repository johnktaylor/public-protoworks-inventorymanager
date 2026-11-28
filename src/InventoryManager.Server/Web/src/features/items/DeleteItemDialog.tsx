import { useState } from "react";
import { toApiError } from "../../api/client";
import { deleteItem } from "../../api/nodesApi";
import type { NodeSummaryDto } from "../../api/types";
import { ConfirmDialog } from "../../components/ConfirmDialog";

export interface DeleteItemDialogProps {
  node: NodeSummaryDto;
  onCancel: () => void;
  onDeleted: (message: string) => void;
  /** Where focus returns when the dialog closes; the row itself is removed. */
  getReturnFocus?: () => HTMLElement | null;
}

export function DeleteItemDialog({
  node,
  onCancel,
  onDeleted,
  getReturnFocus,
}: DeleteItemDialogProps) {
  const [isDeleting, setIsDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(): Promise<void> {
    setError(null);
    setIsDeleting(true);
    try {
      await deleteItem(node.id);
      onDeleted(`Deleted "${node.name}".`);
    } catch (deleteError) {
      setError(toApiError(deleteError).message);
    } finally {
      setIsDeleting(false);
    }
  }

  return (
    <ConfirmDialog
      title={`Delete "${node.name}"`}
      message={`This ${node.typeName} item is deleted permanently, together with its content and field values.`}
      confirmLabel="Delete item"
      destructive
      busy={isDeleting}
      error={error}
      getReturnFocus={getReturnFocus}
      onConfirm={() => {
        void submit();
      }}
      onCancel={onCancel}
    />
  );
}
