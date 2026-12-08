import { useMemo } from "react";
import { useAuth } from "../auth/useAuth";
import { createApiClient } from "./client";

export function useApi() {
  const { auth, logout } = useAuth();
  const token = auth?.accessToken ?? null;
  return useMemo(
    () => createApiClient({ getAccessToken: () => token, onUnauthorized: logout }),
    [token, logout],
  );
}