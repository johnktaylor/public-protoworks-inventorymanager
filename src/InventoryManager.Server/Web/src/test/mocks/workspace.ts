import { HttpResponse, http } from "msw";
import type { HttpHandler } from "msw";
import type {
  ContainerChildrenViewDto,
  ContainerChoiceDto,
  ContainerItemSortField,
  ContainerPathNodeDto,
  ContainerSortDirection,
  CurrentUserDto,
  DuplicateNodeDto,
  FieldValueViewDto,
  ItemSortField,
  MoveVirtualGroupDto,
  NodeSummaryDto,
  SortDirection,
  TypeCatalogDto,
  UpdateContainerItemSortDto,
  UpdateContainerVirtualGroupingDto,
  UpdateItemSortDto,
  UpdateVirtualGroupingDto,
  VirtualGroupingMode,
  VirtualItemGroupDto,
} from "../../api/types";
import { compareItemEntries } from "../../features/items/itemSort";
import { problem } from "./http";
import { server } from "./server";
import {
  currentUser,
  defaultContainers,
  defaultPaths,
  nodeSummary,
  typeCatalog,
  ids,
} from "./fixtures";

export interface WorkspaceOptions {
  user?: CurrentUserDto;
  types?: TypeCatalogDto;
  containers?: ContainerChoiceDto[];
  /** Children keyed by container id; a missing container is empty. */
  children?: Record<string, NodeSummaryDto[]>;
  /** Custom field values keyed by item id, used when computing virtual item groups. */
  itemFields?: Record<string, FieldValueViewDto[]>;
  /** Breadcrumb chains keyed by container id. */
  paths?: Record<string, ContainerPathNodeDto[]>;
  /** Extra handlers, registered after the defaults so they take precedence. */
  handlers?: HttpHandler[];
  /** Receives `"<METHOD> <pathname>"` for every request the app makes. */
  log?: string[];
}

/**
 * Installs the workspace endpoints a signed-in workspace needs (reads plus
 * default stateful duplicate handlers). Tests that care about one endpoint can
 * add a later handler through `handlers` or `server.use(...)`; MSW checks the
 * most recently registered handler first.
 */
export function installWorkspace(options: WorkspaceOptions = {}): void {
  const user = options.user ?? currentUser();
  const types = options.types ?? typeCatalog();
  const containers = [...(options.containers ?? defaultContainers())];
  const rawChildren = options.children ?? { [ids.home]: [nodeSummary()] };
  const children: Record<string, NodeSummaryDto[]> = {};
  for (const [parentId, items] of Object.entries(rawChildren)) {
    children[parentId] = [...items];
  }
  const paths = { ...(options.paths ?? defaultPaths()) };
  const itemFields: Record<string, FieldValueViewDto[]> = { ...(options.itemFields ?? {}) };
  const log = options.log;
  let globalVirtualGroupingEnabled = types.virtualGroupingEnabled ?? false;
  let globalItemSortField: ItemSortField = types.itemSortField ?? "Name";
  let globalItemSortDirection: SortDirection = types.itemSortDirection ?? "Ascending";
  const containerModes = new Map<string, VirtualGroupingMode>(
    containers.map((container) => [container.id, container.virtualGroupingMode ?? "Inherit"]),
  );
  const containerSortFields = new Map<string, ContainerItemSortField>(
    containers.map((container) => [container.id, container.itemSortField ?? "Inherit"]),
  );
  const containerSortDirections = new Map<string, ContainerSortDirection>(
    containers.map((container) => [container.id, container.itemSortDirection ?? "Inherit"]),
  );
  let copyCounter = 0;

  function sortItems(
    list: readonly NodeSummaryDto[],
    field: ItemSortField,
    direction: SortDirection,
  ): NodeSummaryDto[] {
    return list.toSorted((left, right) =>
      compareItemEntries(
        {
          kind: "item",
          name: left.name,
          typeName: left.typeName,
          id: left.id,
          expiryDate: left.expiryDate ?? null,
          maintenanceDate: left.maintenanceDate ?? null,
        },
        {
          kind: "item",
          name: right.name,
          typeName: right.typeName,
          id: right.id,
          expiryDate: right.expiryDate ?? null,
          maintenanceDate: right.maintenanceDate ?? null,
        },
        field,
        direction,
      ),
    );
  }

  function sortGroups(
    list: readonly VirtualItemGroupDto[],
    field: ItemSortField,
    direction: SortDirection,
  ): VirtualItemGroupDto[] {
    return list.toSorted((left, right) =>
      compareItemEntries(
        {
          kind: "group",
          name: left.name,
          typeName: left.typeName,
          id: left.groupKey,
          expiryDate: left.expiryDate ?? null,
          maintenanceDate: left.maintenanceDate ?? null,
        },
        {
          kind: "group",
          name: right.name,
          typeName: right.typeName,
          id: right.groupKey,
          expiryDate: right.expiryDate ?? null,
          maintenanceDate: right.maintenanceDate ?? null,
        },
        field,
        direction,
      ),
    );
  }

  function isOrdinaryItem(node: NodeSummaryDto): boolean {
    return (
      node.kind === "Item" &&
      node.itemKind !== "Note" &&
      node.itemKind !== "List" &&
      node.itemKind !== "Attachment"
    );
  }

  function computeSubtreeTotals(
    targetId: string,
    explicitFallback?: { count: number; quantity: number },
    visited = new Set<string>(),
  ): { totalItemCount: number; totalItemQuantity: number } {
    if (visited.has(targetId)) {
      return { totalItemCount: 0, totalItemQuantity: 0 };
    }
    visited.add(targetId);

    const direct = children[targetId] ?? [];
    if (direct.length === 0 && explicitFallback !== undefined) {
      const normalized = explicitFallback.quantity === 0 ? 0 : explicitFallback.quantity;
      return {
        totalItemCount: explicitFallback.count,
        totalItemQuantity: normalized,
      };
    }

    let totalItemCount = 0;
    let totalItemQuantity = 0;

    for (const node of direct) {
      if (isOrdinaryItem(node)) {
        totalItemCount += 1;
        totalItemQuantity += node.quantity ?? 0;
      } else if (node.kind === "Container") {
        const sub = computeSubtreeTotals(
          node.id,
          node.totalItemCount !== undefined || node.totalItemQuantity !== undefined
            ? { count: node.totalItemCount ?? 0, quantity: node.totalItemQuantity ?? 0 }
            : undefined,
          visited,
        );
        totalItemCount += sub.totalItemCount;
        totalItemQuantity += sub.totalItemQuantity;
      }
    }

    return {
      totalItemCount,
      totalItemQuantity: totalItemQuantity === 0 ? 0 : totalItemQuantity,
    };
  }

  function buildChildrenView(containerId: string): ContainerChildrenViewDto {
    const allChildren = children[containerId] ?? [];
    const childContainers = allChildren
      .filter((node) => node.kind === "Container")
      .map((container) => {
        const totals = computeSubtreeTotals(
          container.id,
          container.totalItemCount !== undefined || container.totalItemQuantity !== undefined
            ? {
                count: container.totalItemCount ?? 0,
                quantity: container.totalItemQuantity ?? 0,
              }
            : undefined,
        );
        return {
          ...container,
          totalItemCount: totals.totalItemCount,
          totalItemQuantity: totals.totalItemQuantity,
        };
      });
    const parentTotals = computeSubtreeTotals(containerId);
    const childItems = allChildren.filter((node) => node.kind === "Item");
    const containerMode = containerModes.get(containerId) ?? "Inherit";
    const containerSortField = containerSortFields.get(containerId) ?? "Inherit";
    const containerSortDirection = containerSortDirections.get(containerId) ?? "Inherit";
    const effectiveSortField: ItemSortField =
      containerSortField === "Inherit" ? globalItemSortField : containerSortField;
    const effectiveSortDirection: SortDirection =
      containerSortDirection === "Inherit" ? globalItemSortDirection : containerSortDirection;
    const effectiveEnabled =
      containerMode === "Enabled"
        ? true
        : containerMode === "Disabled"
          ? false
          : globalVirtualGroupingEnabled;

    if (!effectiveEnabled) {
      const sortedItems = sortItems(childItems, effectiveSortField, effectiveSortDirection);
      return {
        containerId,
        globalVirtualGroupingEnabled,
        containerVirtualGroupingMode: containerMode,
        effectiveVirtualGroupingEnabled: false,
        globalItemSortField,
        globalItemSortDirection,
        containerItemSortField: containerSortField,
        containerItemSortDirection: containerSortDirection,
        effectiveItemSortField: effectiveSortField,
        effectiveItemSortDirection: effectiveSortDirection,
        containers: childContainers,
        items: sortedItems,
        ungroupedItems: sortedItems,
        virtualGroups: [],
        totalItemCount: parentTotals.totalItemCount,
        totalItemQuantity: parentTotals.totalItemQuantity,
      };
    }

    const ungroupedItems: NodeSummaryDto[] = [];
    const buckets = new Map<string, NodeSummaryDto[]>();

    for (const item of childItems) {
      if (
        item.itemKind === "Note" ||
        item.itemKind === "List" ||
        item.itemKind === "Attachment"
      ) {
        ungroupedItems.push(item);
        continue;
      }

      const fields = [...(itemFields[item.id] ?? [])]
        .toSorted((left, right) => left.fieldDefinitionId.localeCompare(right.fieldDefinitionId))
        .map((field) => [
          field.fieldDefinitionId,
          field.numberValue === 0 ? 0 : (field.numberValue ?? null),
          field.textValue ?? null,
        ]);
      const key = JSON.stringify([
        containerId,
        item.name,
        item.typeId,
        item.expiryDate ?? null,
        item.maintenanceDate ?? null,
        fields,
      ]);
      const existing = buckets.get(key);
      if (existing === undefined) {
        buckets.set(key, [item]);
      } else {
        existing.push(item);
      }
    }

    const virtualGroups: VirtualItemGroupDto[] = [];
    let groupIndex = 0;
    for (const [, members] of buckets) {
      const representative = members[0];
      if (representative === undefined) {
        continue;
      }
      if (members.length < 2) {
        ungroupedItems.push(representative);
        continue;
      }

      groupIndex += 1;
      const totalQuantity = members.reduce((sum, member) => sum + (member.quantity ?? 0), 0);
      virtualGroups.push({
        groupKey: `group-${groupIndex}-${representative.typeId}`,
        containerId,
        name: representative.name,
        itemTypeId: representative.typeId,
        typeName: representative.typeName,
        typeIconKey: representative.typeIconKey ?? null,
        itemKind: representative.itemKind ?? "Food",
        totalQuantity,
        minimumQuantity: 0,
        expiryDate: representative.expiryDate ?? null,
        maintenanceDate: representative.maintenanceDate ?? null,
        fieldValues: itemFields[representative.id] ?? [],
        members,
      });
    }

    return {
      containerId,
      globalVirtualGroupingEnabled,
      containerVirtualGroupingMode: containerMode,
      effectiveVirtualGroupingEnabled: true,
      globalItemSortField,
      globalItemSortDirection,
      containerItemSortField: containerSortField,
      containerItemSortDirection: containerSortDirection,
      effectiveItemSortField: effectiveSortField,
      effectiveItemSortDirection: effectiveSortDirection,
      containers: childContainers,
      items: sortItems(childItems, effectiveSortField, effectiveSortDirection),
      ungroupedItems: sortItems(ungroupedItems, effectiveSortField, effectiveSortDirection),
      virtualGroups: sortGroups(virtualGroups, effectiveSortField, effectiveSortDirection),
      totalItemCount: parentTotals.totalItemCount,
      totalItemQuantity: parentTotals.totalItemQuantity,
    };
  }

  function nextCopyId(): string {
    copyCounter += 1;
    const suffix = String(copyCounter).padStart(12, "0");
    return `cccccccc-cccc-4ccc-8ccc-${suffix}`;
  }

  async function readOptionalName(request: Request): Promise<string | null> {
    const raw = await request.text();
    if (raw.length === 0) {
      return null;
    }
    const parsed = JSON.parse(raw) as DuplicateNodeDto;
    return parsed.name?.trim() ? parsed.name.trim() : null;
  }

  server.use(
    http.get("/api/auth/me", ({ request }) => {
      record(log, request);
      return HttpResponse.json(user);
    }),
    http.get("/api/types", ({ request }) => {
      record(log, request);
      return HttpResponse.json({
        ...types,
        virtualGroupingEnabled: globalVirtualGroupingEnabled,
        itemSortField: globalItemSortField,
        itemSortDirection: globalItemSortDirection,
      });
    }),
    http.put("/api/database/virtual-grouping", async ({ request }) => {
      record(log, request);
      const body = (await request.json()) as Partial<UpdateVirtualGroupingDto>;
      if (typeof body.enabled !== "boolean") {
        return problem(400, "enabled is required.");
      }
      globalVirtualGroupingEnabled = body.enabled;
      return HttpResponse.json({ virtualGroupingEnabled: globalVirtualGroupingEnabled });
    }),
    http.put("/api/database/item-sort", async ({ request }) => {
      record(log, request);
      const body = (await request.json()) as Partial<UpdateItemSortDto>;
      if (
        body.field !== "Name" &&
        body.field !== "ExpiryDate" &&
        body.field !== "MaintenanceDate"
      ) {
        return problem(400, "field must be Name, ExpiryDate, or MaintenanceDate.");
      }
      if (body.direction !== "Ascending" && body.direction !== "Descending") {
        return problem(400, "direction must be Ascending or Descending.");
      }
      globalItemSortField = body.field;
      globalItemSortDirection = body.direction;
      return HttpResponse.json({
        itemSortField: globalItemSortField,
        itemSortDirection: globalItemSortDirection,
      });
    }),
    http.get("/api/containers", ({ request }) => {
      record(log, request);
      return HttpResponse.json(containers);
    }),
    http.get("/api/containers/:containerId/children", ({ request, params }) => {
      record(log, request);
      return HttpResponse.json(children[String(params.containerId)] ?? []);
    }),
    http.get("/api/containers/:containerId/children-view", ({ request, params }) => {
      record(log, request);
      return HttpResponse.json(buildChildrenView(String(params.containerId)));
    }),
    http.put("/api/containers/:containerId/virtual-grouping", async ({ request, params }) => {
      record(log, request);
      const containerId = String(params.containerId);
      const body = (await request.json()) as Partial<UpdateContainerVirtualGroupingDto>;
      if (
        body.mode !== "Inherit" &&
        body.mode !== "Enabled" &&
        body.mode !== "Disabled"
      ) {
        return problem(400, "mode must be Inherit, Enabled, or Disabled.");
      }
      containerModes.set(containerId, body.mode);
      const index = containers.findIndex((container) => container.id === containerId);
      const existingChoice = index >= 0 ? containers[index] : undefined;
      if (existingChoice !== undefined) {
        containers[index] = { ...existingChoice, virtualGroupingMode: body.mode };
      }
      return new HttpResponse(null, { status: 204 });
    }),
    http.put("/api/containers/:containerId/item-sort", async ({ request, params }) => {
      record(log, request);
      const containerId = String(params.containerId);
      const body = (await request.json()) as Partial<UpdateContainerItemSortDto>;
      if (
        body.field !== "Inherit" &&
        body.field !== "Name" &&
        body.field !== "ExpiryDate" &&
        body.field !== "MaintenanceDate"
      ) {
        return problem(400, "field must be Inherit, Name, ExpiryDate, or MaintenanceDate.");
      }
      if (
        body.direction !== "Inherit" &&
        body.direction !== "Ascending" &&
        body.direction !== "Descending"
      ) {
        return problem(400, "direction must be Inherit, Ascending, or Descending.");
      }
      containerSortFields.set(containerId, body.field);
      containerSortDirections.set(containerId, body.direction);
      const index = containers.findIndex((container) => container.id === containerId);
      const existingChoice = index >= 0 ? containers[index] : undefined;
      if (existingChoice !== undefined) {
        containers[index] = {
          ...existingChoice,
          itemSortField: body.field,
          itemSortDirection: body.direction,
        };
      }
      return new HttpResponse(null, { status: 204 });
    }),
    http.post("/api/containers/:containerId/virtual-groups/move", async ({ request, params }) => {
      record(log, request);
      const sourceId = String(params.containerId);
      const body = (await request.json()) as Partial<MoveVirtualGroupDto>;
      if (!body.containerId || body.containerId === ids.root) {
        return problem(400, "containerId is required.");
      }
      if (!body.groupKey) {
        return problem(400, "groupKey is required.");
      }
      const view = buildChildrenView(sourceId);
      if (!view.effectiveVirtualGroupingEnabled) {
        return problem(400, "Virtual grouping is not enabled for this container.");
      }
      const group = view.virtualGroups.find((candidate) => candidate.groupKey === body.groupKey);
      if (group === undefined) {
        return problem(404, "The virtual group was not found.");
      }
      if (sourceId === body.containerId) {
        return HttpResponse.json({
          movedItems: 0,
          firstMovedItemId: group.members[0]?.id ?? null,
          destinationGroupKey: group.groupKey,
        });
      }
      const memberIds = new Set(group.members.map((member) => member.id));
      const sourceChildren = children[sourceId] ?? [];
      const movedMembers = sourceChildren
        .filter((node) => memberIds.has(node.id))
        .map((node) => ({ ...node, parentContainerId: body.containerId }));
      children[sourceId] = sourceChildren.filter((node) => !memberIds.has(node.id));
      children[body.containerId] = [...(children[body.containerId] ?? []), ...movedMembers];
      const destinationView = buildChildrenView(body.containerId);
      const destinationGroup = destinationView.virtualGroups.find(
        (candidate) => candidate.name === group.name && candidate.itemTypeId === group.itemTypeId,
      );
      return HttpResponse.json({
        movedItems: movedMembers.length,
        firstMovedItemId: movedMembers[0]?.id ?? null,
        destinationGroupKey: destinationGroup?.groupKey ?? null,
      });
    }),
    http.get("/api/containers/:containerId/path", ({ request, params }) => {
      record(log, request);
      return HttpResponse.json(paths[String(params.containerId)] ?? []);
    }),
    http.post("/api/containers/:containerId/duplicate", async ({ request, params }) => {
      record(log, request);
      const sourceId = String(params.containerId);
      if (sourceId === ids.root || sourceId === ids.home || sourceId === ids.unallocated) {
        return problem(400, "Root, the main container, and Unallocated cannot be duplicated.");
      }

      const choiceIndex = containers.findIndex((c) => c.id === sourceId);
      let sourceSummary: NodeSummaryDto | undefined;
      let parentId: string | null = null;
      for (const [key, list] of Object.entries(children)) {
        const match = list.find((n) => n.id === sourceId && n.kind === "Container");
        if (match !== undefined) {
          sourceSummary = match;
          parentId = key;
          break;
        }
      }

      if (choiceIndex === -1 && sourceSummary === undefined) {
        return problem(404, "The container was not found.");
      }

      const sourceChoice = choiceIndex >= 0 ? containers[choiceIndex] : undefined;
      if (sourceChoice?.isSystem || sourceSummary?.isSystem) {
        return problem(400, "Root, the main container, and Unallocated cannot be duplicated.");
      }

      const customName = await readOptionalName(request);
      const sourceName = sourceSummary?.name ?? sourceChoice?.name ?? "Container";
      const copyName = customName ?? `${sourceName} (copy)`;
      const copyId = nextCopyId();
      const resolvedParentId = sourceSummary?.parentContainerId ?? sourceChoice?.parentContainerId ?? parentId;

      if (sourceChoice !== undefined) {
        const parentPath = sourceChoice.path.includes(" / ")
          ? `${sourceChoice.path.slice(0, sourceChoice.path.lastIndexOf(" / "))} / ${copyName}`
          : copyName;
        containers.push({
          ...sourceChoice,
          id: copyId,
          name: copyName,
          path: parentPath,
        });
      }

      if (resolvedParentId !== null) {
        const existingList = children[resolvedParentId] ?? [];
        const baseSummary =
          sourceSummary ??
          nodeSummary({
            id: sourceId,
            name: sourceName,
            typeName: sourceChoice?.typeName ?? "Box",
            parentContainerId: resolvedParentId,
          });
        children[resolvedParentId] = [
          ...existingList,
          {
            ...baseSummary,
            id: copyId,
            name: copyName,
            parentContainerId: resolvedParentId,
          },
        ];
      }

      return HttpResponse.json({ id: copyId }, { status: 201 });
    }),
    http.post("/api/items/:itemId/duplicate", async ({ request, params }) => {
      record(log, request);
      const sourceId = String(params.itemId);

      for (const [parentId, list] of Object.entries(children)) {
        const source = list.find((n) => n.id === sourceId && n.kind === "Item");
        if (source !== undefined) {
          const customName = await readOptionalName(request);
          const copyId = nextCopyId();
          const sourceFields = itemFields[source.id];
          if (sourceFields !== undefined) {
            itemFields[copyId] = [...sourceFields];
          }
          children[parentId] = [
            ...list,
            {
              ...source,
              id: copyId,
              name: customName ?? source.name,
            },
          ];
          return HttpResponse.json({ id: copyId }, { status: 201 });
        }
      }

      return problem(404, "The item was not found.");
    }),
  );

  // Registered separately so a test's handlers are prepended above the defaults.
  if (options.handlers !== undefined) {
    server.use(...options.handlers);
  }
}

export function record(log: string[] | undefined, request: Request): void {
  if (log === undefined) {
    return;
  }
  log.push(`${request.method} ${new URL(request.url).pathname}`);
}

export function countRequests(log: readonly string[], entry: string): number {
  return log.filter((candidate) => candidate === entry).length;
}
