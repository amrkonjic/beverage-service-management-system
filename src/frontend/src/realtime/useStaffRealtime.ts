import { HubConnectionBuilder, type HubConnection } from "@microsoft/signalr";
import { useQueryClient } from "@tanstack/react-query";
import { useCallback, useEffect, useRef, useState } from "react";
import { useAuth } from "../auth/useAuth";

export type StaffConnectionState = "connecting" | "connected" | "reconnecting" | "disconnected";
export type StaffRealtimeEventType = "orderSubmitted";
type Listener = () => void;

export function useStaffRealtime() {
  const { auth } = useAuth();
  const queryClient = useQueryClient();
  const [connectionState, setConnectionState] = useState<StaffConnectionState>("connecting");
  const state = auth ? connectionState : "disconnected";
  const listeners = useRef(new Map<StaffRealtimeEventType, Set<Listener>>());

  const subscribe = useCallback((type: StaffRealtimeEventType, listener: Listener) => {
    const typeListeners = listeners.current.get(type) ?? new Set<Listener>();
    typeListeners.add(listener);
    listeners.current.set(type, typeListeners);
    return () => {
      typeListeners.delete(listener);
      if (typeListeners.size === 0) {
        listeners.current.delete(type);
      }
    };
  }, []);

  useEffect(() => {
    if (!auth) {
      return;
    }

    let cancelled = false;
    const connection: HubConnection = new HubConnectionBuilder()
      .withUrl("/hubs/staff", {
        accessTokenFactory: () => auth.accessToken,
      })
      .withAutomaticReconnect()
      .build();

    const invalidateQueries = () => {
      void queryClient.invalidateQueries().catch((error: unknown) => {
        console.warn("Nije moguće osvježiti podatke nakon SignalR obavijesti.", error);
      });
    };

    const changed = (message: { type?: unknown }) => {
      invalidateQueries();
      if (message?.type === "orderSubmitted") {
        for (const listener of listeners.current.get("orderSubmitted") ?? []) {
          listener();
        }
      }
    };

    connection.on("changed", changed);
    connection.onreconnecting(() => {
      if (!cancelled) {
        setConnectionState("reconnecting");
      }
    });
    connection.onreconnected(() => {
      if (!cancelled) {
        setConnectionState("connected");
        invalidateQueries();
      }
    });
    connection.onclose(() => {
      if (!cancelled) {
        setConnectionState("disconnected");
      }
    });

    void connection.start().then(
      () => {
        if (!cancelled) {
          setConnectionState("connected");
        }
      },
      (error: unknown) => {
        if (!cancelled) {
          setConnectionState("disconnected");
          console.warn("Nije moguće uspostaviti SignalR vezu.", error);
        }
      },
    );

    return () => {
      cancelled = true;
      connection.off("changed", changed);
      void connection.stop().catch((error: unknown) => {
        console.warn("Nije moguće uredno zaustaviti SignalR vezu.", error);
      });
    };
  }, [auth, queryClient]);

  return { state, subscribe };
}
