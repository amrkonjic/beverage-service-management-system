import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach } from "vitest";
import { describe, expect, it, vi } from "vitest";
import { AuthProvider, AUTH_STORAGE_KEY } from "../auth/AuthProvider";
import { WaiterLayout } from "./WaiterLayout";

const realtime = vi.hoisted(() => ({ state: "connected" as "connected" | "disconnected" }));

afterEach(() => {
  localStorage.clear();
  realtime.state = "connected";
});

vi.mock("../realtime/useStaffRealtime", () => ({
  useStaffRealtime: () => ({ state: realtime.state, subscribe: vi.fn() }),
}));

describe("WaiterLayout", () => {
  it("prikazuje ime, kartice i stanje veze tekstom", () => {
    localStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({
        accessToken: "waiter-token",
        expiresAt: new Date(Date.now() + 60_000).toISOString(),
        user: { id: "waiter-id", displayName: "Ana Konobar", roles: ["Waiter"] },
      }),
    );
    const queryClient = new QueryClient();
    const view = render(
      <QueryClientProvider client={queryClient}>
        <AuthProvider>
          <MemoryRouter initialEntries={["/waiter"]}>
            <Routes>
              <Route element={<WaiterLayout />} path="/waiter/*">
                <Route element={<p>Uskoro</p>} path="*" />
              </Route>
            </Routes>
          </MemoryRouter>
        </AuthProvider>
      </QueryClientProvider>,
    );

    expect(screen.getByText("Ana Konobar")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Narudžbe/ })).toHaveAttribute("aria-current", "page");
    expect(screen.getByRole("link", { name: /Stolovi/ })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Povijest/ })).toBeInTheDocument();
    expect(screen.getByText("Povezano")).toBeInTheDocument();

    realtime.state = "disconnected";
    view.rerender(
      <QueryClientProvider client={queryClient}>
        <AuthProvider>
          <MemoryRouter initialEntries={["/waiter"]}>
            <Routes>
              <Route element={<WaiterLayout />} path="/waiter/*">
                <Route element={<p>Uskoro</p>} path="*" />
              </Route>
            </Routes>
          </MemoryRouter>
        </AuthProvider>
      </QueryClientProvider>,
    );
    expect(screen.getByText("Prekinuta veza")).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("Veza prekinuta, ponovno se spajam…");
  });
});
