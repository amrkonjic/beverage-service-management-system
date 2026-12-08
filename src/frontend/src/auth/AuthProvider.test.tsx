import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AuthProvider, AUTH_STORAGE_KEY } from "./AuthProvider";
import { LoginPage } from "./LoginPage";
import { useAuth } from "./useAuth";

vi.mock("../realtime/useStaffRealtime", () => ({
  useStaffRealtime: () => ({ state: "connected", subscribe: vi.fn() }),
}));

function Location() {
  const location = useLocation();
  return <p data-testid="location">{location.pathname}</p>;
}

function LogoutButton() {
  const { logout } = useAuth();
  return (
    <button onClick={logout} type="button">
      Odjava test
    </button>
  );
}

function renderLogin(path = "/login") {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route element={<LoginPage />} path="/login" />
            <Route element={<p>Početna</p>} path="/waiter" />
            <Route element={<p>Početna voditelja</p>} path="/manager" />
          </Routes>
          <Location />
          <LogoutButton />
        </MemoryRouter>
      </AuthProvider>
    </QueryClientProvider>,
  );
}

const waiterLogin = {
  accessToken: "waiter-token",
  expiresAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
  user: { id: "waiter-id", displayName: "Ana Konobar", roles: ["Waiter"] },
};

afterEach(() => {
  localStorage.clear();
  vi.unstubAllGlobals();
});

describe("AuthProvider i prijava", () => {
  it.each([
    ["Waiter", "/waiter"],
    ["Manager", "/manager"],
  ])("sprema prijavu i preusmjerava ulogu %s na %s", async (role, destination) => {
    const response = {
      ...waiterLogin,
      user: { ...waiterLogin.user, roles: [role] },
    };
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(new Response(JSON.stringify(response), { status: 200 })),
    );
    renderLogin();

    fireEvent.change(screen.getByLabelText("Korisničko ime"), { target: { value: "zaposlenik@bsms.local" } });
    fireEvent.change(screen.getByLabelText("Lozinka"), { target: { value: "lozinka" } });
    fireEvent.click(screen.getByRole("button", { name: "Prijava" }));

    await waitFor(() => expect(screen.getByTestId("location")).toHaveTextContent(destination));
    expect(JSON.parse(localStorage.getItem(AUTH_STORAGE_KEY) ?? "null")).toMatchObject({
      accessToken: response.accessToken,
      user: { roles: [role] },
    });
  });

  it("prikazuje hrvatsku poruku za 401 i ne sprema neuspjelu prijavu", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        new Response(
          JSON.stringify({ title: "Unauthorized", detail: "Neispravni podaci." }),
          { status: 401, headers: { "Content-Type": "application/problem+json" } },
        ),
      ),
    );
    renderLogin();

    fireEvent.change(screen.getByLabelText("Korisničko ime"), { target: { value: "krivo" } });
    fireEvent.change(screen.getByLabelText("Lozinka"), { target: { value: "krivo" } });
    fireEvent.click(screen.getByRole("button", { name: "Prijava" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Neispravno korisničko ime ili lozinka");
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull();
  });

  it.each([
    ["istekao", () => JSON.stringify({ ...waiterLogin, expiresAt: "2000-01-01T00:00:00Z" })],
    ["neispravan", () => "nije-json"],
  ])("tretira zapis %s iz localStoragea kao odjavljenog", async (_label, getStoredValue) => {
    localStorage.setItem(AUTH_STORAGE_KEY, getStoredValue());
    renderLogin();

    expect(await screen.findByRole("heading", { name: "Prijava zaposlenika" })).toBeInTheDocument();
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull();
  });
});
