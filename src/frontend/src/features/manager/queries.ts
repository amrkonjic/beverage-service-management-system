import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError } from "../../api/ApiError";
import { useApi } from "../../api/useApi";
import type {
  CloseSessionResult,
  ManagerIntervention,
  ManagerInterventionAction,
  ManagerScheduleLock,
  ManagerTableAssignment,
  ManagerTables,
  ManagerWaiter,
} from "./types";

export const managerKeys = {
  all: ["manager"] as const,
  tables: ["manager", "tables"] as const,
  waiters: ["manager", "waiters"] as const,
  interventions: ["manager", "interventions"] as const,
};

export function useManagerTables() {
  const api = useApi();
  return useQuery({
    queryKey: managerKeys.tables,
    queryFn: () => api.get<ManagerTables>("/manager/tables"),
  });
}

export function useManagerWaiters() {
  const api = useApi();
  return useQuery({
    queryKey: managerKeys.waiters,
    queryFn: () => api.get<ManagerWaiter[]>("/manager/waiters"),
  });
}

export function useManagerInterventions() {
  const api = useApi();
  return useQuery({
    queryKey: managerKeys.interventions,
    queryFn: () => api.get<ManagerIntervention[]>("/manager/interventions"),
  });
}

export function useAssignTables() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (variables: { waiterId: string; tableIds: string[] }) =>
      api.post<ManagerTableAssignment[]>("/manager/table-assignments", variables),
    onSettled: () => queryClient.invalidateQueries({ queryKey: managerKeys.all }),
  });
}

export function useLockSchedule() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => api.post<ManagerScheduleLock>("/manager/schedule/lock", undefined),
    onSettled: () => queryClient.invalidateQueries({ queryKey: managerKeys.all }),
  });
}

export function useResolveIntervention() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (variables: { orderId: string; note: string }) =>
      api.post<ManagerInterventionAction>(
        `/manager/orders/${variables.orderId}/resolve-intervention`,
        { note: variables.note },
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: managerKeys.all }),
  });
}

export function useCloseSession() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (sessionId: string) =>
      api.post<CloseSessionResult>(`/sessions/${sessionId}/close`, undefined),
    onSettled: () => queryClient.invalidateQueries({ queryKey: managerKeys.all }),
  });
}

type ManagerAction = "assign" | "lock" | "resolve" | "close";

function numberList(value: unknown): number[] | null {
  return Array.isArray(value) && value.length > 0 && value.every((v) => typeof v === "number")
    ? (value as number[])
    : null;
}

export function managerErrorMessage(error: unknown, action: ManagerAction): string {
  const status = error instanceof ApiError ? error.status : 0;
  const extensions = error instanceof ApiError ? error.extensions : {};

  if (status === 0) return "Nema veze s poslužiteljem.";

  switch (action) {
    case "assign": {
      if (status === 400) return "Odaberi aktivnog konobara i barem jedan stol.";
      if (status === 404) return "Neki od odabranih stolova više ne postoji.";
      if (status === 409) {
        const already = numberList(extensions.alreadyAssignedTableNumbers);
        return already
          ? `Konobar je već dodijeljen stolu: ${already.join(", ")}.`
          : "Raspored se u međuvremenu promijenio. Prikaz je osvježen, pokušaj ponovno.";
      }
      break;
    }
    case "lock": {
      if (status === 409) {
        const unassigned = numberList(extensions.unassignedTableNumbers);
        return unassigned
          ? `Zaključavanje nije moguće. Stolovi bez konobara: ${unassigned.join(", ")}.`
          : "Raspored se u međuvremenu promijenio. Pokušaj ponovno.";
      }
      break;
    }
    case "resolve": {
      if (status === 400) return "Napomena je obavezna i ne smije biti predugačka.";
      if (status === 404) return "Narudžba više ne postoji.";
      if (status === 409) {
        return "Intervencija je već riješena ili se narudžba promijenila. Popis je osvježen.";
      }
      break;
    }
    case "close": {
      if (status === 403) return "Nemaš pravo zatvoriti ovu sesiju.";
      if (status === 404) return "Sesija više ne postoji.";
      if (status === 409) {
        return "Sesiju trenutačno nije moguće zatvoriti. Provjeri neisporučene narudžbe i neriješene intervencije, pa pokušaj ponovno.";
      }
      break;
    }
  }
  return "Radnja nije uspjela. Pokušaj ponovno.";
}