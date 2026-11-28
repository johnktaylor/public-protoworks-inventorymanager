import type { ContainerTypeDto, ItemTypeDto, ProfileDto } from "../../api/types";
import { isContentItemKind } from "../items/itemKind";

export const ALL_PROFILES_VALUE = "";

type ProfiledType = ItemTypeDto | ContainerTypeDto;

function isCustomType(type: ProfiledType): boolean {
  return !type.isBuiltIn && (type.profileKeys === undefined || type.profileKeys.length === 0);
}

export function matchesProfileFilter(type: ProfiledType, profileKey: string): boolean {
  if (profileKey === ALL_PROFILES_VALUE) {
    return true;
  }

  if ("kind" in type && isContentItemKind(type.kind)) {
    return true;
  }

  if (isCustomType(type)) {
    return true;
  }

  return type.profileKeys?.includes(profileKey) ?? false;
}

export function resolveInitialProfileKey(
  profiles: readonly ProfileDto[],
  defaultProfileKey: string | null | undefined,
  initialType: ProfiledType | null,
): string {
  if (profiles.length === 0) {
    return ALL_PROFILES_VALUE;
  }

  const normalizedDefault =
    defaultProfileKey !== null &&
    defaultProfileKey !== undefined &&
    profiles.some((profile) => profile.key === defaultProfileKey)
      ? defaultProfileKey
      : ALL_PROFILES_VALUE;

  if (initialType === null) {
    return normalizedDefault;
  }

  if (("kind" in initialType && isContentItemKind(initialType.kind)) || isCustomType(initialType)) {
    return normalizedDefault;
  }

  if (
    normalizedDefault !== ALL_PROFILES_VALUE &&
    matchesProfileFilter(initialType, normalizedDefault)
  ) {
    return normalizedDefault;
  }

  const keys = initialType.profileKeys ?? [];
  for (const key of keys) {
    if (profiles.some((profile) => profile.key === key)) {
      return key;
    }
  }

  return ALL_PROFILES_VALUE;
}
