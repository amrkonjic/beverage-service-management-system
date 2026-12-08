import { QueryClient } from "@tanstack/react-query";
import { ApiError } from "../api/ApiError";

export function createAppQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        refetchOnWindowFocus: true,
        retry: (failureCount, error) =>
          !(error instanceof ApiError && error.status >= 400 && error.status <= 499) &&
          failureCount < 3,
      },
    },
  });
}
