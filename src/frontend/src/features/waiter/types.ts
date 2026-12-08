export interface WaiterOrderItem {
  name: string;
  quantity: number;
}

export interface WaiterOrder {
  orderId: string;
  tableNumber: number;
  createdAt: string;
  takenAt: string | null;
  status: string;
  items: WaiterOrderItem[];
}

export interface WaiterOrders {
  incoming: WaiterOrder[];
  inProgress: WaiterOrder[];
}

export interface WaiterTable {
  tableId: string;
  number: number;
  activeSessionId: string | null;
  sessionOpenedAt: string | null;
  undeliveredOrderCount: number;
  pendingInterventionCount: number;
}

export interface WaiterOrderAction {
  orderId: string;
  status: string;
  takenByEmployeeId: string | null;
  takenAt: string | null;
  outcome: string | null;
}

// "ok" = točnica, "issue" = X (isporučeno uz potrebnu intervenciju, nije odbijanje)
export type DeliveryOutcome = "ok" | "issue";