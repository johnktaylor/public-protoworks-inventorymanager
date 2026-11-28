import { requestJson } from "./client";
import type { DatabaseProfileDto, TypeCatalogDto, UpdateDefaultProfileDto } from "./types";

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
