import { QueryClient, QueryClientProvider, useQueryClient } from "@tanstack/react-query";
import { act, fireEvent, render, waitFor } from "@testing-library/react";
import { StrictMode } from "react";
import process from "node:process";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthProvider, AUTH_STORAGE_KEY } from "../auth/AuthProvider";
import { useAuth } from "../auth/useAuth";
import { useStaffRealtime } from "./useStaffRealtime";

const signalr = vi.hoisted(() => {
  type Handler = (...args: unknown[]) => void;
  interface MockConnection {
    active: boolean;
    handlers: Map<string, Set<Handler>>;
    start: ReturnType<typeof vi.fn>;
    stop: ReturnType<typeof vi.fn>;
    on: ReturnType<typeof vi.fn>;
    off: ReturnType<typeof vi.fn>;
    onreconnecting: ReturnType<typeof vi.fn>;
    onreconnected: ReturnType<typeof vi.fn>;
    onclose: ReturnType<typeof vi.fn>;
  }

  const connections: MockConnection[] = [];
  const accessTokenFactories: Array<() => string> = [];
  const urls: string[] = [];
  let activeConnections = 0;
  let maximumActiveConnections = 0;

  class Builder {
    accessTokenFactory?: () => string;

    withUrl = vi.fn((_url: string, options: { accessTokenFactory: () => string }) => {
      this.accessTokenFactory = options.accessTokenFactory;
      urls.push(_url);
      accessTokenFactories.push(options.accessTokenFactory);
      return this;
    });
    withAutomaticReconnect = vi.fn(() => this);
    build = vi.fn(() => {
      const handlers = new Map<string, Set<Handler>>();
      let rejectStart: ((error: Error) => void) | undefined;
      const connection: MockConnection = {
        active: false,
        handlers,
        start: vi.fn(() => {
          connection.active = true;
          activeConnections += 1;
          maximumActiveConnections = Math.max(maximumActiveConnections, activeConnections);
          if (connections.length === 0) {
            return new Promise<void>((_resolve, reject) => {
              rejectStart = reject;
            });
          }
          return Promise.resolve();
        }),
        stop: vi.fn(() => {
          if (connection.active) {
            connection.active = false;
            activeConnections -= 1;
          }
          rejectStart?.(new Error("Pregovaranje je zaustavljeno."));
          return Promise.resolve();
        }),
        on: vi.fn((event: string, handler: Handler) => {
          const eventHandlers = handlers.get(event) ?? new Set<Handler>();
          eventHandlers.add(handler);
          handlers.set(event, eventHandlers);
        }),
        off: vi.fn((event: string, handler?: Handler) => {
          if (handler) {
            handlers.get(event)?.delete(handler);
          } else {
            handlers.delete(event);
          }
        }),
        onreconnecting: vi.fn((handler: Handler) => handlers.set("reconnecting", new Set([handler]))),
        onreconnected: vi.fn((handler: Handler) => handlers.set("reconnected", new Set([handler]))),
        onclose: vi.fn((handler: Handler) => handlers.set("close", new Set([handler]))),
      };
      connections.push(connection);
      return connection;
    });
  }

  return {
    Builder,
    connections,
    accessTokenFactories,
    urls,
    getActiveConnections: () => activeConnections,
    getMaximumActiveConnections: () => maximumActiveConnections,
    reset: () => {
      connections.length = 0;
      accessTokenFactories.length = 0;
      urls.length = 0;
      activeConnections = 0;
      maximumActiveConnections = 0;
    },
  };
});

vi.mock("@microsoft/signalr", () => ({
  HubConnectionBuilder: signalr.Builder,
}));

function TestHook({ onState }: { onState: (state: string) => void }) {
  const { state, subscribe } = useStaffRealtime();
  const queryClient = useQueryClient();
  const { logout } = useAuth();
  onState(state);
  return (
    <>
      <button onClick={() => logout()} type="button">
        Odjava
      </button>
      <button
        onClick={() =>
          subscribe("orderSubmitted", () => {
            queryClient.setQueryData(["observed"], "received");
          })
        }
        type="button"
      >
        Pretplati
      </button>
    </>
  );
}

function renderHookApp(onState = vi.fn()) {
  localStorage.setItem(
    AUTH_STORAGE_KEY,
    JSON.stringify({
      accessToken: "staff-token",
      expiresAt: new Date(Date.now() + 60_000).toISOString(),
      user: { id: "staff-id", displayName: "Zaposlenik", roles: ["Waiter"] },
    }),
  );
  const queryClient = new QueryClient();
  const result = render(
    <StrictMode>
      <QueryClientProvider client={queryClient}>
        <AuthProvider>
          <TestHook onState={onState} />
        </AuthProvider>
      </QueryClientProvider>
    </StrictMode>,
  );
  return { ...result, queryClient };
}

beforeEach(() => signalr.reset());
afterEach(() => {
  localStorage.clear();
  vi.restoreAllMocks();
});

describe("useStaffRealtime", () => {
  it("povezuje se s tokenom, invalidira upite za changed i nakon ponovnog spajanja", async () => {
    const invalidateQueries = vi.spyOn(QueryClient.prototype, "invalidateQueries");
    const { getByRole, queryClient } = renderHookApp();

    await waitFor(() => expect(signalr.getActiveConnections()).toBe(1));
    const connection = signalr.connections.at(-1);
    if (!connection) {
      throw new Error("SignalR veza nije stvorena.");
    }
    expect(signalr.urls.at(-1)).toBe("/hubs/staff");
    expect(signalr.accessTokenFactories.at(-1)?.()).toBe("staff-token");
    expect(connection.start).toHaveBeenCalledOnce();
    fireEvent.click(getByRole("button", { name: "Pretplati" }));

    await act(async () => {
      for (const handler of connection.handlers.get("changed") ?? []) {
        handler({ type: "orderSubmitted" });
      }
    });
    expect(invalidateQueries).toHaveBeenCalled();
    expect(queryClient.getQueryData(["observed"])).toBe("received");

    const previousCalls = invalidateQueries.mock.calls.length;
    await act(async () => {
      for (const handler of connection.handlers.get("reconnected") ?? []) {
        handler();
      }
    });
    expect(invalidateQueries.mock.calls.length).toBeGreaterThan(previousCalls);
    expect(queryClient).toBeDefined();
  });

  it("uklanja vezu i rukovatelje pri odjavi", async () => {
    const { getByRole } = renderHookApp();
    await waitFor(() => expect(signalr.getActiveConnections()).toBe(1));
    const connection = signalr.connections.at(-1);
    if (!connection) {
      throw new Error("SignalR veza nije stvorena.");
    }

    fireEvent.click(getByRole("button", { name: "Odjava" }));

    await waitFor(() => expect(connection.stop).toHaveBeenCalled());
    expect(connection.handlers.get("changed")?.size ?? 0).toBe(0);
    expect(signalr.getActiveConnections()).toBe(0);
  });

  it("StrictMode nakon montiranja i unmounta nema više od jedne aktivne veze ni zalutale veze", async () => {
    const unhandled: unknown[] = [];
    const listener = (reason: unknown) => unhandled.push(reason);
    process.on("unhandledRejection", listener);

    const view = renderHookApp();
    await waitFor(() => expect(signalr.getActiveConnections()).toBe(1));
    expect(signalr.getMaximumActiveConnections()).toBeLessThanOrEqual(1);
    view.unmount();
    await act(async () => {
      await Promise.resolve();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });

    process.off("unhandledRejection", listener);
    expect(signalr.getActiveConnections()).toBe(0);
    expect(
      signalr.connections.every((connection) => (connection.handlers.get("changed")?.size ?? 0) === 0),
    ).toBe(true);
    expect(unhandled).toEqual([]);
  });
});
