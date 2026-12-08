import { describe, expect, it } from "vitest";
import { ApiError } from "../api/ApiError";
import { createAppQueryClient } from "./queryClient";

describe("TanStack Query klijent", () => {
  it("ne ponavlja 4xx odgovore, a osvježava podatke pri povratku fokusa", () => {
    const queryClient = createAppQueryClient();
    const options = queryClient.getDefaultOptions().queries;
    const retry = options?.retry;

    expect(typeof retry).toBe("function");
    if (typeof retry !== "function") {
      throw new TypeError("TanStack Query retry mora biti funkcija.");
    }

    expect(retry(0, new ApiError(401, "Unauthorized", null, {}))).toBe(false);
    expect(retry(0, new ApiError(409, "Conflict", null, {}))).toBe(false);
    expect(retry(0, new ApiError(500, "Internal Server Error", null, {}))).toBe(true);
    expect(options?.refetchOnWindowFocus).toBe(true);
  });
});
