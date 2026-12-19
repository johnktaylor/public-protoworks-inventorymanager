import type { NodeSummaryDto } from "../api/types";

/**
 * System containers (Root, the main container, and Unallocated) are never moved
 * or deleted, whatever the server flags happen to say. The server re-validates
 * this; the interface simply never offers the action.
 */
export function canMoveNode(node: NodeSummaryDto): boolean {
  return node.canMove && !node.isSystem;
}

export function canDeleteNode(node: NodeSummaryDto): boolean {
  return node.canDelete && !node.isSystem;
}

export function canDuplicateNode(node: NodeSummaryDto): boolean {
  return (node.canDuplicate ?? node.canDelete) && !node.isSystem;
}

export function formatCount(count: number, singular: string, plural = `${singular}s`): string {
  return `${count} ${count === 1 ? singular : plural}`;
}
