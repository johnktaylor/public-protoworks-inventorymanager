import { ApiError, requestJson, requestNoContent } from "./client";
import type { ChangePasswordRequest, CurrentUserDto, LoginRequest } from "./types";

export async function login(userName: string, password: string): Promise<void> {
  const body: LoginRequest = { userName, password };
  // A rejected login is not an expired session, so it must not fire the
  // session-expired signal that returns the app to the login screen.
  await requestNoContent("/api/auth/login", {
    method: "POST",
    body,
    notifySessionExpiry: false,
  });
}

export async function logout(): Promise<void> {
  await requestNoContent("/api/auth/logout", { method: "POST" });
}

export async function getCurrentUser(signal?: AbortSignal): Promise<CurrentUserDto> {
  return requestJson<CurrentUserDto>("/api/auth/me", { signal });
}

export async function changePassword(currentPassword: string, newPassword: string): Promise<void> {
  const body: ChangePasswordRequest = { currentPassword, newPassword };
  try {
    await requestNoContent("/api/auth/change-password", {
      method: "POST",
      body,
      notifySessionExpiry: false,
    });
  } catch (error) {
    if (error instanceof ApiError && error.isUnauthorized) {
      // The endpoint also answers 401 for a wrong current password. Re-check the
      // session so a genuinely ended session still returns to the login screen;
      // a 401 there raises the session-expired signal.
      await getCurrentUser().catch(() => null);
    }
    throw error;
  }
}
