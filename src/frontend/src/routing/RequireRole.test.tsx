import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, describe, expect, it } from "vitest";
import { AuthProvider, AUTH_STORAGE_KEY } from "../auth/AuthProvider";
import { LoginPage } from "../auth/LoginPage";
import { RequireRole } from "./RequireRole";

function renderRoutes(path: string) {
  const queryClient = new QueryClient();
  return render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route element={<LoginPage />} path="/login" />
            <Route element={<p>Waiter početna</p>} path="/waiter" />
            <Route element={<RequireRole requiredRole="Manager" />}>
              <Route element={<p>Manager sadržaj</p>} path="/manager" />
            </Route>
          </Routes>
        </MemoryRouter>
      </AuthProvider>
    </QueryClientProvider>,
  );
}

afterEach(() => localStorage.clear());

describe("RequireRole", () => {
  it("preusmjerava neprijavljenog korisnika na prijavu", async () => {
    renderRoutes("/manager");
    expect(await screen.findByRole("heading", { name: "Prijava zaposlenika" })).toBeInTheDocument();
  });

  it("preusmjerava konobara s voditeljske rute na početnu konobara", async () => {
    localStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({
        accessToken: "waiter-token",
        expiresAt: new Date(Date.now() + 60_000).toISOString(),
        user: { id: "waiter-id", displayName: "Ana", roles: ["Waiter"] },
      }),
    );
    renderRoutes("/manager");

    expect(await screen.findByText("Waiter početna")).toBeInTheDocument();
  });
});
