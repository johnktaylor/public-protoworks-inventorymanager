import type { NodeSummaryDto } from "../../api/types";
import { formatQuantity } from "../../components/format";
import {
  canDeleteNode,
  canDuplicateNode,
  canMoveNode,
  formatCount,
} from "../../components/nodeActions";

export interface ContainerListProps {
  containers: readonly NodeSummaryDto[];
  /** The type catalog is needed by the editor; edit is unavailable until it loads. */
  typesReady: boolean;
  duplicatingNodeId?: string | null;
  onOpen: (containerId: string) => void;
  onEdit: (node: NodeSummaryDto) => void;
  onDuplicate: (node: NodeSummaryDto) => void;
  onMove: (node: NodeSummaryDto) => void;
  onDelete: (node: NodeSummaryDto) => void;
}

export function ContainerList({
  containers,
  typesReady,
  duplicatingNodeId = null,
  onOpen,
  onEdit,
  onDuplicate,
  onMove,
  onDelete,
}: ContainerListProps) {
  const isAnyDuplicating = duplicatingNodeId !== null;

  return (
    <section className="panel" aria-labelledby="containers-heading">
      <h2 id="containers-heading">Containers</h2>
      <ul className="node-list">
        {containers.map((node) => {
          const isDuplicating = duplicatingNodeId === node.id;

          return (
            <li key={node.id} className="node-row">
              <button
                type="button"
                className="node-open"
                onClick={() => {
                  onOpen(node.id);
                }}
              >
                <span className="node-name">{node.name}</span>
                <span className="node-meta">
                  {node.typeName}
                  {" · "}
                  {node.childCount === 0
                    ? "empty"
                    : `${formatCount(node.childCount, "child", "children")} inside`}
                  {(node.totalItemCount ?? 0) > 0 &&
                    ` · ${formatCount(node.totalItemCount ?? 0, "item")} (×${formatQuantity(node.totalItemQuantity ?? 0)} total)`}
                </span>
              </button>
              <div className="node-actions">
                {node.canEdit && (
                  <button
                    type="button"
                    className="btn btn-small"
                    aria-label={`Edit ${node.name}`}
                    disabled={!typesReady}
                    onClick={() => {
                      onEdit(node);
                    }}
                  >
                    Edit
                  </button>
                )}
                {canDuplicateNode(node) && (
                  <button
                    type="button"
                    className="btn btn-small"
                    aria-label={`Duplicate ${node.name}`}
                    aria-busy={isDuplicating || undefined}
                    disabled={isAnyDuplicating}
                    onClick={() => {
                      onDuplicate(node);
                    }}
                  >
                    {isDuplicating ? "Duplicating…" : "Duplicate"}
                  </button>
                )}
                {canMoveNode(node) && (
                  <button
                    type="button"
                    className="btn btn-small"
                    aria-label={`Move ${node.name}`}
                    onClick={() => {
                      onMove(node);
                    }}
                  >
                    Move
                  </button>
                )}
                {canDeleteNode(node) && (
                  <button
                    type="button"
                    className="btn btn-small btn-danger"
                    aria-label={`Delete ${node.name}`}
                    onClick={() => {
                      onDelete(node);
                    }}
                  >
                    Delete
                  </button>
                )}
              </div>
            </li>
          );
        })}
      </ul>
    </section>
  );
}
