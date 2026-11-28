import { useCallback, useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import {
  changePassword as changePasswordRequest,
  getCurrentUser,
  login as loginRequest,
  logout as logoutRequest,
} from "../api/authApi";
import { setSessionExpiredListener } from "../api/sessionExpiry";
import type { CurrentUserDto } from "../api/types";
import { AuthContext } from "./authContext";
import type { AuthContextValue, AuthStatus } from "./authContext";

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatus>("checking");
  const [user, setUser] = useState<CurrentUserDto | null>(null);

  // A 401 from any request means the cookie is gone or expired. Dropping to the
  // login screen here keeps every screen from having to handle that case.
  useEffect(() => {
    setSessionExpiredListener(() => {
      setUser(null);
      setStatus("anonymous");
    });
    return () => {
      setSessionExpiredListener(null);
    };
  }, []);

  useEffect(() => {
    const controller = new AbortController();

    getCurrentUser(controller.signal).then(
      (currentUser) => {
        if (controller.signal.aborted) {
          return;
        }
        setUser(currentUser);
        setStatus("authenticated");
      },
      () => {
        if (controller.signal.aborted) {
          return;
        }
        // Not signed in, or the server is unreachable: the login screen is the
        // right place to start either way, and the login attempt reports the
        // real problem if there is one.
        setUser(null);
        setStatus("anonymous");
      },
    );

    return () => controller.abort();
  }, []);

  const login = useCallback(async (userName: string, password: string) => {
    await loginRequest(userName, password);
    const currentUser = await getCurrentUser();
    setUser(currentUser);
    setStatus("authenticated");
  }, []);

  const logout = useCallback(async () => {
    try {
      await logoutRequest();
    } catch {
      // Sign-out is local-first. Even if the request fails, the browser must not
      // keep showing a signed-in session; the HttpOnly cookie expires on its own.
    } finally {
      setUser(null);
      setStatus("anonymous");
    }
  }, []);

  const changePassword = useCallback(async (currentPassword: string, newPassword: string) => {
    await changePasswordRequest(currentPassword, newPassword);
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({ status, user, login, logout, changePassword }),
    [status, user, login, logout, changePassword],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
