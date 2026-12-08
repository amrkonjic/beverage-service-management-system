import { useEffect, useState } from "react";
import { Link, NavLink, Outlet } from "react-router-dom";
import { useAuth } from "../auth/useAuth";
import { useWaiterOrders, useWaiterTables } from "../features/waiter/queries";
import { useStaffRealtime } from "../realtime/useStaffRealtime";
import { ConnectionIndicator } from "./ConnectionIndicator";

const tabs = [
  { label: "Narudžbe", to: "/waiter", icon: "M4 6h16M4 12h16M4 18h16", badgeLabel: "novih" },
  { label: "Stolovi", to: "/waiter/tables", icon: "M3 10h18M5 10V6h14v4M5 10v8m14-8v8M3 18h18", badgeLabel: "s intervencijom" },
  { label: "Povijest", to: "/waiter/history", icon: "M3 12a9 9 0 1 0 2.64-6.36M3 4v5h5m4-1v4l3 2", badgeLabel: "" },
];

export function WaiterLayout() {
  const { auth, logout } = useAuth();
  const { state, subscribe } = useStaffRealtime();
  const orders = useWaiterOrders();
  const tables = useWaiterTables();
  const [alertAt, setAlertAt] = useState<number | null>(null);

  const badgeCounts: Record<string, number> = {
    "/waiter": orders.data?.incoming.length ?? 0,
    "/waiter/tables": tables.data?.filter((t) => t.pendingInterventionCount > 0).length ?? 0,
  };

  useEffect(() => subscribe("orderSubmitted", () => setAlertAt(Date.now())), [subscribe]);

  useEffect(() => {
    if (alertAt === null) return;
    const timer = window.setTimeout(() => setAlertAt(null), 10000);
    return () => window.clearTimeout(timer);
  }, [alertAt]);

  return (
    <div className="min-h-dvh bg-slate-50 pb-24">
      <header className="flex min-h-16 items-center justify-between border-b border-slate-200 bg-white px-4 sm:px-6">
        <span className="truncate pr-3 font-semibold text-slate-900">{auth?.user.displayName}</span>
        <div className="flex shrink-0 items-center gap-4">
          <ConnectionIndicator state={state} />
          <button
            className="min-h-11 rounded-lg px-2 text-sm font-medium text-slate-700 focus-visible:outline-2 focus-visible:outline-indigo-700"
            onClick={logout}
            type="button"
          >
            Odjava
          </button>
        </div>
      </header>
      {alertAt !== null && (
        <div
          role="status"
          className="flex items-center justify-between gap-3 border-b border-indigo-200 bg-indigo-50 px-4 py-1 sm:px-6"
        >
          <p className="text-sm font-semibold text-slate-900">Stigla je nova narudžba.</p>
          <div className="flex shrink-0">
            <Link
              to="/waiter"
              onClick={() => setAlertAt(null)}
              className="flex min-h-11 items-center px-3 text-sm font-semibold text-indigo-700 underline"
            >
              Prikaži
            </Link>
            <button
              type="button"
              onClick={() => setAlertAt(null)}
              className="min-h-11 px-3 text-sm font-medium text-slate-700"
            >
              Zatvori
            </button>
          </div>
        </div>
      )}
      {state !== "connected" && state !== "connecting" && (
        <p className="px-4 pt-3 text-sm text-slate-600" role="status">
          Veza prekinuta, ponovno se spajam…
        </p>
      )}
      <main className="mx-auto max-w-5xl px-4 py-6 sm:px-6">
        <Outlet />
      </main>
      <nav
        aria-label="Glavna navigacija"
        className="fixed inset-x-0 bottom-0 border-t border-slate-200 bg-white pb-[env(safe-area-inset-bottom)]"
      >
        <div className="mx-auto grid min-h-16 max-w-5xl grid-cols-3">
          {tabs.map((tab) => {
            const count = badgeCounts[tab.to] ?? 0;
            return (
              <NavLink
                key={tab.to}
                end={tab.to === "/waiter"}
                to={tab.to}
                className={({ isActive }) =>
                  `flex min-h-16 flex-col items-center justify-center gap-1 px-2 text-xs font-medium ${
                    isActive ? "text-indigo-700" : "text-slate-600"
                  }`
                }
              >
                {({ isActive }) => (
                  <>
                    <span className="relative">
                      <svg
                        aria-hidden="true"
                        className="h-5 w-5"
                        fill="none"
                        stroke="currentColor"
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        strokeWidth="1.8"
                        viewBox="0 0 24 24"
                      >
                        <path d={tab.icon} />
                      </svg>
                      {count > 0 && (
                        <span className="absolute -right-3 -top-2 min-w-5 rounded-full bg-indigo-700 px-1.5 text-center text-xs font-semibold text-white">
                          {count}
                          <span className="sr-only"> {tab.badgeLabel}</span>
                        </span>
                      )}
                    </span>
                    <span>{tab.label}</span>
                    {isActive && <span className="sr-only">, odabrano</span>}
                  </>
                )}
              </NavLink>
            );
          })}
        </div>
      </nav>
    </div>
  );
}