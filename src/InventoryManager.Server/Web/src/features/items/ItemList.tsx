import { useState } from "react";
import type {
  FieldValueViewDto,
  ItemSortField,
  NodeSummaryDto,
  SortDirection,
  VirtualItemGroupDto,
} from "../../api/types";
import { formatQuantity } from "../../components/format";
import { canDeleteNode, canDuplicateNode, canMoveNode } from "../../components/nodeActions";
import { isContentItemKind } from "./itemKind";
import { compareItemEntries } from "./itemSort";
import type { SortableItemEntry } from "./itemSort";

export interface ItemListProps {
  containerId?: string | null;
  items: readonly NodeSummaryDto[];
  virtualGroups?: readonly VirtualItemGroupDto[];
  sortField?: ItemSortField;
  sortDirection?: SortDirection;
  /** The type catalog is needed by the editor; edit is unavailable until it loads. */
  typesReady: boolean;
  duplicatingNodeId?: string | null;
  onEdit: (node: NodeSummaryDto) => void;
  onDuplicate: (node: NodeSummaryDto) => void;
  onMove: (node: NodeSummaryDto) => void;
  onMoveGroup?: (group: VirtualItemGroupDto) => void;
  onDelete: (node: NodeSummaryDto) => void;
}

type ItemRowEntry =
  | (SortableItemEntry & { kind: "item"; item: NodeSummaryDto })
  | (SortableItemEntry & { kind: "group"; group: VirtualItemGroupDto });

export function ItemList({
  containerId = null,
  items,
  virtualGroups = [],
  sortField = "Name",
  sortDirection = "Ascending",
  typesReady,
  duplicatingNodeId = null,
  onEdit,
  onDuplicate,
  onMove,
  onMoveGroup,
  onDelete,
}: ItemListProps) {
  const [expandedState, setExpandedState] = useState<{
    containerId: string | null;
    keys: string[];
  }>({ containerId, keys: [] });

  const expandedKeys = expandedState.containerId === containerId ? expandedState.keys : [];
  const isAnyDuplicating = duplicatingNodeId !== null;

  function toggleGroup(groupKey: string): void {
    setExpandedState((current) => {
      const currentKeys = current.containerId === containerId ? current.keys : [];
      const nextKeys = currentKeys.includes(groupKey)
        ? currentKeys.filter((key) => key !== groupKey)
        : [...currentKeys, groupKey];
      return { containerId, keys: nextKeys };
    });
  }

  const entries: ItemRowEntry[] = [
    ...items.map(
      (item): ItemRowEntry => ({
        kind: "item",
        name: item.name,
        typeName: item.typeName,
        id: item.id,
        expiryDate: item.expiryDate ?? null,
        maintenanceDate: item.maintenanceDate ?? null,
        item,
      }),
    ),
    ...virtualGroups.map(
      (group): ItemRowEntry => ({
        kind: "group",
        name: group.name,
        typeName: group.typeName,
        id: group.groupKey,
        expiryDate: group.expiryDate ?? null,
        maintenanceDate: group.maintenanceDate ?? null,
        group,
      }),
    ),
  ].toSorted((left, right) => compareItemEntries(left, right, sortField, sortDirection));

  function renderItemRow(node: NodeSummaryDto): React.JSX.Element {
    // Attachment items only expose their metadata in the browser.
    const openLabel = node.itemKind === "Attachment" ? "Details" : "Edit";
    const isDuplicating = duplicatingNodeId === node.id;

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
  }

  return (
    <section className="panel" aria-labelledby="items-heading">
      <h2 id="items-heading">Items</h2>
      <ul className="node-list">
        {entries.map((entry) => {
          if (entry.kind === "item") {
            return renderItemRow(entry.item);
          }

          const { group } = entry;
          const isExpanded = expandedKeys.includes(group.groupKey);

          return (
            <li key={`group:${group.groupKey}`} className="node-row node-group">
              <div className="node-group-header">
                <button
                  type="button"
                  className="node-open"
                  aria-expanded={isExpanded}
                  onClick={() => {
                    toggleGroup(group.groupKey);
                  }}
                >
                  <span className="node-name">
                    {group.name}{" "}
                    <span className="badge">{group.members.length} items</span>
                  </span>
                  <span className="node-meta">{describeGroup(group)}</span>
                </button>
                {onMoveGroup !== undefined && (
                  <div className="node-actions">
                    <button
                      type="button"
                      className="btn btn-small"
                      aria-label={`Move ${group.name} group`}
                      onClick={() => {
                        onMoveGroup(group);
                      }}
                    >
                      Move
                    </button>
                  </div>
                )}
              </div>

              {isExpanded && (
                <div className="node-group-body">
                  {group.fieldValues.length > 0 && (
                    <dl className="group-fields">
                      {group.fieldValues.map((field) => (
                        <div key={field.fieldDefinitionId} className="group-field">
                          <dt>{field.name}</dt>
                          <dd>{formatFieldValue(field)}</dd>
                        </div>
                      ))}
                    </dl>
                  )}
                  <ul className="node-list node-group-members">
                    {group.members.map((member) => renderItemRow(member))}
                  </ul>
                </div>
              )}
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

function describeGroup(group: VirtualItemGroupDto): string {
  const parts = [
    group.typeName,
    `Total ${formatQuantity(group.totalQuantity)}`,
  ];

  if (group.minimumQuantity > 0) {
    parts.push(`Minimum ${formatQuantity(group.minimumQuantity)}`);
  }
  if (group.expiryDate !== null && group.expiryDate !== undefined) {
    parts.push(`Expires ${group.expiryDate}`);
  }
  if (group.maintenanceDate !== null && group.maintenanceDate !== undefined) {
    parts.push(`Maintenance ${group.maintenanceDate}`);
  }

  return parts.join(" · ");
}

function formatFieldValue(field: FieldValueViewDto): string {
  if (field.fieldType === "Number") {
    return field.numberValue !== null && field.numberValue !== undefined
      ? formatQuantity(field.numberValue)
      : "—";
  }

  return field.textValue ?? "—";
}
