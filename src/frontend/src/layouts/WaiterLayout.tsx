import { NavLink, Outlet } from "react-router";
import { useAuth } from "../auth/useAuth";
import { useStaffRealtime } from "../realtime/useStaffRealtime";
import { ConnectionIndicator } from "./ConnectionIndicator";

const tabs = [
  { label: "Narudžbe", to: "/waiter", icon: "M4 6h16M4 12h16M4 18h16" },
  { label: "Stolovi", to: "/waiter/tables", icon: "M3 10h18M5 10V6h14v4M5 10v8m14-8v8M3 18h18" },
  { label: "Povijest", to: "/waiter/history", icon: "M3 12a9 9 0 1 0 2.64-6.36M3 4v5h5m4-1v4l3 2" },
];

export function WaiterLayout() {
  const { auth, logout } = useAuth();
  const { state } = useStaffRealtime();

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
          {tabs.map((tab) => (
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
                  <span>{tab.label}</span>
                  {isActive && <span className="sr-only">, odabrano</span>}
                </>
              )}
            </NavLink>
          ))}
        </div>
      </nav>
    </div>
  );
}
