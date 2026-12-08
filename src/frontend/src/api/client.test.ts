import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "./ApiError";
import { createApiClient } from "./client";

describe("API klijent", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("šalje token i pretvara ProblemDetails uključujući proširenja u ApiError", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(
        JSON.stringify({
          title: "Zahtjev nije valjan",
          detail: "Nedostaje dodjela.",
          unassignedTableNumbers: [4, 7],
        }),
        { status: 409, headers: { "Content-Type": "application/problem+json" } },
      ),
    );
    vi.stubGlobal("fetch", fetchMock);
    const client = createApiClient({
      getAccessToken: () => "token-123",
      onUnauthorized: vi.fn(),
    });

    await expect(client.request("/manager/schedule/lock")).rejects.toMatchObject({
      status: 409,
      title: "Zahtjev nije valjan",
      detail: "Nedostaje dodjela.",
      extensions: { unassignedTableNumbers: [4, 7] },
    });
    const requestInit = fetchMock.mock.calls[0]?.[1] as RequestInit;
    expect(new Headers(requestInit.headers).get("Authorization")).toBe("Bearer token-123");
  });

  it("poziva odjavu samo kad zahtjev s tokenom dobije 401", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        new Response(JSON.stringify({ title: "Unauthorized" }), { status: 401 }),
      ),
    );
    const onUnauthorized = vi.fn();
    const client = createApiClient({ getAccessToken: () => "token-123", onUnauthorized });

    await expect(client.request("/auth/me")).rejects.toBeInstanceOf(ApiError);
    expect(onUnauthorized).toHaveBeenCalledOnce();
  });

  it("ne poziva odjavu za 401 na zahtjevu bez tokena", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(new Response(JSON.stringify({ title: "Unauthorized" }), { status: 401 })),
    );
    const onUnauthorized = vi.fn();
    const client = createApiClient({ getAccessToken: () => null, onUnauthorized });

    await expect(client.request("/auth/login")).rejects.toBeInstanceOf(ApiError);
    expect(onUnauthorized).not.toHaveBeenCalled();
  });
});
