import { requestJson } from "./client";
import type {
  DatabaseItemSortDto,
  DatabaseProfileDto,
  DatabaseVirtualGroupingDto,
  ItemSortField,
  SortDirection,
  TypeCatalogDto,
  UpdateDefaultProfileDto,
  UpdateItemSortDto,
  UpdateVirtualGroupingDto,
} from "./types";

export async function getTypes(signal?: AbortSignal): Promise<TypeCatalogDto> {
  return requestJson<TypeCatalogDto>("/api/types", { signal });
}

export async function updateDefaultProfile(
  profileKey: string,
  signal?: AbortSignal,
): Promise<DatabaseProfileDto> {
  const body: UpdateDefaultProfileDto = { profileKey };
  return requestJson<DatabaseProfileDto>("/api/database/profile", {
    method: "PUT",
    body,
    signal,
  });
}

export async function updateVirtualGrouping(
  enabled: boolean,
  signal?: AbortSignal,
): Promise<DatabaseVirtualGroupingDto> {
  const body: UpdateVirtualGroupingDto = { enabled };
  return requestJson<DatabaseVirtualGroupingDto>("/api/database/virtual-grouping", {
    method: "PUT",
    body,
    signal,
  });
}

export async function updateGlobalItemSort(
  field: ItemSortField,
  direction: SortDirection,
  signal?: AbortSignal,
): Promise<DatabaseItemSortDto> {
  const body: UpdateItemSortDto = { field, direction };
  return requestJson<DatabaseItemSortDto>("/api/database/item-sort", {
    method: "PUT",
    body,
    signal,
  });
}
