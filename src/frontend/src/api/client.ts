import { ApiError } from "./ApiError";

const API_BASE_PATH = "/api";
const PROBLEM_FIELDS = new Set(["type", "title", "status", "detail", "instance", "extensions"]);

interface ApiClientOptions {
  getAccessToken: () => string | null;
  onUnauthorized: () => void;
}

interface RequestOptions extends RequestInit {
  authenticated?: boolean;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

async function toApiError(response: Response): Promise<ApiError> {
  let problem: Record<string, unknown> = {};
  try {
    const body: unknown = await response.json();
    if (isRecord(body)) {
      problem = body;
    }
  } catch {
    problem = {};
  }

  const nestedExtensions = isRecord(problem.extensions) ? problem.extensions : {};
  const extensions = Object.fromEntries(
    Object.entries(problem).filter(([key]) => !PROBLEM_FIELDS.has(key)),
  );

  return new ApiError(
    response.status,
    typeof problem.title === "string" ? problem.title : response.statusText || "Greška API-ja",
    typeof problem.detail === "string" ? problem.detail : null,
    { ...nestedExtensions, ...extensions },
  );
}

export function createApiClient({ getAccessToken, onUnauthorized }: ApiClientOptions) {
  async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
    const { authenticated = true, headers: requestHeaders, ...requestOptions } = options;
    const token = authenticated ? getAccessToken() : null;
    const headers = new Headers(requestHeaders);
    headers.set("Accept", "application/json");

    if (requestOptions.body !== undefined) {
      headers.set("Content-Type", "application/json");
    }
    if (token) {
      headers.set("Authorization", `Bearer ${token}`);
    }

    const response = await fetch(`${API_BASE_PATH}${path}`, {
      ...requestOptions,
      headers,
    });

    if (!response.ok) {
      const error = await toApiError(response);
      if (response.status === 401 && token) {
        onUnauthorized();
      }
      throw error;
    }

    if (response.status === 204) {
      return undefined as T;
    }
    return (await response.json()) as T;
  }

  return {
    request,
    get<T>(path: string) {
      return request<T>(path);
    },
    post<T>(path: string, body: unknown, authenticated = true) {
      return request<T>(path, {
        method: "POST",
        body: JSON.stringify(body),
        authenticated,
      });
    },
  };
}
