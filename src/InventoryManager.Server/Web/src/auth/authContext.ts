import { createContext } from "react";
import type { CurrentUserDto } from "../api/types";

export type AuthStatus = "checking" | "authenticated" | "anonymous";

export interface AuthContextValue {
  status: AuthStatus;
  user: CurrentUserDto | null;
  /** Signs in and throws an `ApiError` when the credentials are rejected. */
  login: (userName: string, password: string) => Promise<void>;
  /** Clears the local session even when the server call fails. Never rejects. */
  logout: () => Promise<void>;
  /** Throws an `ApiError` when the current password is wrong or the new one is refused. */
  changePassword: (currentPassword: string, newPassword: string) => Promise<void>;
}

export const AuthContext = createContext<AuthContextValue | null>(null);
