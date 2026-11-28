import { requestJson, requestNoContent } from "./client";
import type {
  ContainerChoiceDto,
  ContainerPathNodeDto,
  CreateContainerDto,
  CreateItemDto,
  CreatedIdDto,
  DeleteContainerMode,
  DeleteContainerResultDto,
  NodeDetailsDto,
  NodeSummaryDto,
  UpdateContainerDto,
  UpdateItemDto,
} from "./types";

function containerPath(containerId: string): string {
  return `/api/containers/${encodeURIComponent(containerId)}`;
}

function nodePath(nodeId: string): string {
  return `/api/nodes/${encodeURIComponent(nodeId)}`;
}

export async function getContainers(signal?: AbortSignal): Promise<ContainerChoiceDto[]> {
  return requestJson<ContainerChoiceDto[]>("/api/containers", { signal });
}

export async function getContainerChildren(
  containerId: string,
  signal?: AbortSignal,
): Promise<NodeSummaryDto[]> {
  return requestJson<NodeSummaryDto[]>(`${containerPath(containerId)}/children`, { signal });
}

export async function getContainerPath(
  containerId: string,
  signal?: AbortSignal,
): Promise<ContainerPathNodeDto[]> {
  return requestJson<ContainerPathNodeDto[]>(`${containerPath(containerId)}/path`, { signal });
}

export async function getNode(nodeId: string, signal?: AbortSignal): Promise<NodeDetailsDto> {
  return requestJson<NodeDetailsDto>(nodePath(nodeId), { signal });
}

export async function createContainer(body: CreateContainerDto): Promise<CreatedIdDto> {
  return requestJson<CreatedIdDto>("/api/containers", { method: "POST", body });
}

export async function updateContainer(
  containerId: string,
  body: UpdateContainerDto,
): Promise<void> {
  await requestNoContent(containerPath(containerId), { method: "PUT", body });
}

export async function deleteContainer(
  containerId: string,
  mode: DeleteContainerMode,
): Promise<DeleteContainerResultDto> {
  const query = new URLSearchParams({ mode });
  return requestJson<DeleteContainerResultDto>(
    `${containerPath(containerId)}?${query.toString()}`,
    { method: "DELETE" },
  );
}

export async function moveContainer(containerId: string, targetContainerId: string): Promise<void> {
  await requestNoContent(`${containerPath(containerId)}/move`, {
    method: "POST",
    body: { containerId: targetContainerId },
  });
}

export async function createItem(body: CreateItemDto): Promise<CreatedIdDto> {
  return requestJson<CreatedIdDto>("/api/items", { method: "POST", body });
}

export async function updateItem(itemId: string, body: UpdateItemDto): Promise<void> {
  await requestNoContent(`/api/items/${encodeURIComponent(itemId)}`, { method: "PUT", body });
}

export async function deleteItem(itemId: string): Promise<void> {
  await requestNoContent(`/api/items/${encodeURIComponent(itemId)}`, { method: "DELETE" });
}

export async function moveItem(itemId: string, targetContainerId: string): Promise<void> {
  await requestNoContent(`/api/items/${encodeURIComponent(itemId)}/move`, {
    method: "POST",
    body: { containerId: targetContainerId },
  });
}
