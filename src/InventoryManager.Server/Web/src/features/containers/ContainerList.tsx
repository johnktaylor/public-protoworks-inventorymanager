import type { NodeSummaryDto } from "../../api/types";
import { canDeleteNode, canMoveNode, formatCount } from "../../components/nodeActions";

export interface ContainerListProps {
  containers: readonly NodeSummaryDto[];
  /** The type catalog is needed by the editor; edit is unavailable until it loads. */
  typesReady: boolean;
  onOpen: (containerId: string) => void;
  onEdit: (node: NodeSummaryDto) => void;
  onMove: (node: NodeSummaryDto) => void;
  onDelete: (node: NodeSummaryDto) => void;
}

export function ContainerList({
  containers,
  typesReady,
  onOpen,
  onEdit,
  onMove,
  onDelete,
}: ContainerListProps) {
  return (
    <section className="panel" aria-labelledby="containers-heading">
      <h2 id="containers-heading">Containers</h2>
      <ul className="node-list">
        {containers.map((node) => (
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
        ))}
      </ul>
    </section>
  );
}
