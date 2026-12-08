import {
  createContext,
  useCallback,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import { useQueryClient } from "@tanstack/react-query";
import { createApiClient } from "../api/client";
import type { EmployeeLoginRequest, EmployeeLoginResponse } from "../api/types";

const AUTH_STORAGE_KEY = "bsms.auth";

export interface AuthState {
  accessToken: string;
  expiresAt: string;
  user: EmployeeLoginResponse["user"];
}

interface AuthContextValue {
  auth: AuthState | null;
  login: (credentials: EmployeeLoginRequest) => Promise<AuthState>;
  logout: () => void;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

function isAuthState(value: unknown): value is AuthState {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const candidate = value as Partial<AuthState>;
  return (
    typeof candidate.accessToken === "string" &&
    candidate.accessToken.length > 0 &&
    typeof candidate.expiresAt === "string" &&
    Number.isFinite(Date.parse(candidate.expiresAt)) &&
    Date.parse(candidate.expiresAt) > Date.now() &&
    typeof candidate.user === "object" &&
    candidate.user !== null &&
    typeof candidate.user.id === "string" &&
    candidate.user.id.length > 0 &&
    typeof candidate.user.displayName === "string" &&
    candidate.user.displayName.length > 0 &&
    Array.isArray(candidate.user.roles) &&
    candidate.user.roles.every((role: unknown) => typeof role === "string")
  );
}

function readStoredAuth(): AuthState | null {
  const stored = localStorage.getItem(AUTH_STORAGE_KEY);
  if (!stored) {
    return null;
  }

  try {
    const parsed: unknown = JSON.parse(stored);
    if (isAuthState(parsed)) {
      return parsed;
    }
  } catch {
    // Neispravan zapis tretira se kao odjava.
  }

  localStorage.removeItem(AUTH_STORAGE_KEY);
  return null;
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [auth, setAuth] = useState<AuthState | null>(readStoredAuth);

  const logout = useCallback(() => {
    localStorage.removeItem(AUTH_STORAGE_KEY);
    setAuth(null);
    queryClient.clear();
  }, [queryClient]);

  const api = useMemo(
    () => createApiClient({ getAccessToken: () => auth?.accessToken ?? null, onUnauthorized: logout }),
    [auth, logout],
  );

  const login = useCallback(
    async (credentials: EmployeeLoginRequest) => {
      const result = await api.post<EmployeeLoginResponse>("/auth/login", credentials, false);
      const nextAuth: AuthState = {
        accessToken: result.accessToken,
        expiresAt: result.expiresAt,
        user: result.user,
      };
      localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(nextAuth));
      setAuth(nextAuth);
      return nextAuth;
    },
    [api],
  );

  useEffect(() => {
    if (!auth) {
      return;
    }

    const delay = Date.parse(auth.expiresAt) - Date.now();
    const timer = window.setTimeout(logout, delay);
    return () => window.clearTimeout(timer);
  }, [auth, logout]);

  const value = useMemo(() => ({ auth, login, logout }), [auth, login, logout]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export { AUTH_STORAGE_KEY };
