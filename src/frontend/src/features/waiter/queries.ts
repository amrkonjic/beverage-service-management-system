import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError } from "../../api/ApiError";
import { useApi } from "../../api/useApi";
import type { CloseSessionResult } from "../manager/types";
import type {
  DeliveryOutcome,
  WaiterOrderAction,
  WaiterOrders,
  WaiterTable,
} from "./types";

export const waiterKeys = {
  all: ["waiter"] as const,
  orders: ["waiter", "orders"] as const,
  tables: ["waiter", "tables"] as const,
};

export function useWaiterOrders() {
  const api = useApi();
  return useQuery({
    queryKey: waiterKeys.orders,
    queryFn: () => api.get<WaiterOrders>("/waiter/orders"),
  });
}

export function useWaiterTables() {
  const api = useApi();
  return useQuery({
    queryKey: waiterKeys.tables,
    queryFn: () => api.get<WaiterTable[]>("/waiter/tables"),
  });
}

export function useTakeOrder() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (orderId: string) =>
      api.post<WaiterOrderAction>(`/waiter/orders/${orderId}/take`, undefined),
    onSettled: () => queryClient.invalidateQueries({ queryKey: waiterKeys.all }),
  });
}

export function useDeliverOrder() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (variables: { orderId: string; outcome: DeliveryOutcome }) =>
      api.post<WaiterOrderAction>(`/waiter/orders/${variables.orderId}/deliver`, {
        outcome: variables.outcome,
      }),
    onSettled: () => queryClient.invalidateQueries({ queryKey: waiterKeys.all }),
  });
}

export function useCloseSession() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (sessionId: string) =>
      api.post<CloseSessionResult>(`/sessions/${sessionId}/close`, undefined),
    onSettled: () => queryClient.invalidateQueries({ queryKey: waiterKeys.all }),
  });
}

export function waiterErrorMessage(
  error: unknown,
  action: "take" | "deliver" | "close",
): string {
  const status = error instanceof ApiError ? error.status : 0;
  switch (status) {
    case 400:
      return "Neispravan zahtjev.";
    case 403:
      if (action === "take") return "Ovaj stol nije dodijeljen tebi.";
      if (action === "close") {
        return "Sesiju može zatvoriti samo konobar kojem je stol dodijeljen.";
      }
      return "Narudžbu može isporučiti samo konobar koji ju je preuzeo.";
    case 404:
      return action === "close" ? "Sesija više ne postoji." : "Narudžba više ne postoji.";
    case 409:
      return action === "close"
        ? "Sesiju trenutačno nije moguće zatvoriti. Provjeri neisporučene narudžbe i neriješene intervencije, pa pokušaj ponovno."
        : "Narudžba se u međuvremenu promijenila. Popis je osvježen, pokušaj ponovno.";
    case 0:
      return "Nema veze s poslužiteljem.";
    default:
      return "Radnja nije uspjela. Pokušaj ponovno.";
  }
}