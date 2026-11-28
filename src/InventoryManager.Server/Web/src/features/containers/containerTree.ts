import type { ContainerChoiceDto } from "../../api/types";

/** Orders containers the way the tree reads: parents before their children. */
export function sortContainersByPath(
  containers: readonly ContainerChoiceDto[],
): ContainerChoiceDto[] {
  return containers.toSorted((left, right) =>
    left.path.localeCompare(right.path, undefined, { sensitivity: "base" }),
  );
}

/**
 * Returns `rootId` plus every container below it, using the parent links in the
 * container list. Used to disable a container as its own move target.
 */
export function collectSubtreeIds(
  containers: readonly ContainerChoiceDto[],
  rootId: string,
): Set<string> {
  const childIdsByParent = new Map<string, string[]>();
  for (const container of containers) {
    if (container.parentContainerId === null) {
      continue;
    }
    const siblings = childIdsByParent.get(container.parentContainerId);
    if (siblings === undefined) {
      childIdsByParent.set(container.parentContainerId, [container.id]);
    } else {
      siblings.push(container.id);
    }
  }

  const subtreeIds = new Set<string>([rootId]);
  const pending = [rootId];
  while (pending.length > 0) {
    const currentId = pending.pop();
    if (currentId === undefined) {
      break;
    }
    for (const childId of childIdsByParent.get(currentId) ?? []) {
      if (!subtreeIds.has(childId)) {
        subtreeIds.add(childId);
        pending.push(childId);
      }
    }
  }

  return subtreeIds;
}

export function findContainer(
  containers: readonly ContainerChoiceDto[],
  containerId: string,
): ContainerChoiceDto | null {
  return containers.find((container) => container.id === containerId) ?? null;
}

/**
 * The first container in path order, used when nothing is selected yet. Home
 * sorts before Unallocated, so the organised inventory is the natural start.
 */
export function defaultContainerId(containers: readonly ContainerChoiceDto[]): string | null {
  return sortContainersByPath(containers)[0]?.id ?? null;
}
