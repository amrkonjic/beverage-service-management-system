export interface ManagerTable {
  tableId: string;
  number: number;
  assignedWaiterId: string | null;
  assignedWaiterDisplayName: string | null;
  activeSessionId: string | null;
  sessionOpenedAt: string | null;
  undeliveredOrderCount: number;
  pendingInterventionCount: number;
}

export interface ManagerTables {
  lastScheduleLock: { lockedAt: string; lockedByDisplayName: string | null } | null;
  tables: ManagerTable[];
}

export interface ManagerWaiter {
  id: string;
  displayName: string;
  assignedTableCount: number;
  assignedTableNumbers: number[];
}

export interface ManagerInterventionItem {
  name: string;
  quantity: number;
}

export interface ManagerIntervention {
  orderId: string;
  tableNumber: number;
  deliveredAt: string | null;
  waiterId: string | null;
  waiterDisplayName: string | null;
  items: ManagerInterventionItem[];
}

export interface ManagerTableAssignment {
  tableId: string;
  number: number;
  assignedWaiterId: string;
  assignedWaiterDisplayName: string;
  transferredOrderCount: number;
}

export interface ManagerScheduleLock {
  scheduleLockId: string;
  lockedAt: string;
  lockedByManagerId: string;
}

export interface ManagerInterventionAction {
  orderId: string;
  interventionStatus: string;
  resolvedByManagerId: string | null;
  resolvedAt: string | null;
  resolutionNote: string | null;
}

export interface CloseSessionResult {
  sessionId: string;
  status: string;
  closedByEmployeeId: string;
  closedAt: string;
}