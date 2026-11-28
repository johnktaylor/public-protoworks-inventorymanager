import type { NodeSummaryDto } from "../../api/types";
import { formatQuantity } from "../../components/format";
import { canDeleteNode, canMoveNode } from "../../components/nodeActions";
import { isContentItemKind } from "./itemKind";

export interface ItemListProps {
  items: readonly NodeSummaryDto[];
  /** The type catalog is needed by the editor; edit is unavailable until it loads. */
  typesReady: boolean;
  onEdit: (node: NodeSummaryDto) => void;
  onMove: (node: NodeSummaryDto) => void;
  onDelete: (node: NodeSummaryDto) => void;
}

export function ItemList({ items, typesReady, onEdit, onMove, onDelete }: ItemListProps) {
  return (
    <section className="panel" aria-labelledby="items-heading">
      <h2 id="items-heading">Items</h2>
      <ul className="node-list">
        {items.map((node) => {
          // Attachment items only expose their metadata in the browser.
          const openLabel = node.itemKind === "Attachment" ? "Details" : "Edit";

          return (
            <li key={node.id} className="node-row">
              <button
                type="button"
                className="node-open"
                disabled={!typesReady}
                onClick={() => {
                  onEdit(node);
                }}
              >
                <span className="node-name">{node.name}</span>
                <span className="node-meta">{describeItem(node)}</span>
              </button>
              <div className="node-actions">
                {node.canEdit && (
                  <button
                    type="button"
                    className="btn btn-small"
                    aria-label={`${openLabel} ${node.name}`}
                    disabled={!typesReady}
                    onClick={() => {
                      onEdit(node);
                    }}
                  >
                    {openLabel}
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

function describeItem(node: NodeSummaryDto): string {
  const parts = [node.typeName];

  if (!isContentItemKind(node.itemKind)) {
    if (node.quantity !== null && node.quantity !== undefined) {
      parts.push(`Quantity ${formatQuantity(node.quantity)}`);
    }
    if (node.expiryDate !== null && node.expiryDate !== undefined) {
      parts.push(`Expires ${node.expiryDate}`);
    }
    if (node.maintenanceDate !== null && node.maintenanceDate !== undefined) {
      parts.push(`Maintenance ${node.maintenanceDate}`);
    }
  }

  return parts.join(" · ");
}
