import { NavLink, Outlet } from "react-router-dom";
import { useAuth } from "../auth/useAuth";
import { useManagerInterventions } from "../features/manager/queries";
import { useStaffRealtime } from "../realtime/useStaffRealtime";
import { ConnectionIndicator } from "./ConnectionIndicator";

const tabs = [
  { label: "Stolovi", to: "/manager", icon: "M3 10h18M5 10V6h14v4M5 10v8m14-8v8M3 18h18" },
  {
    label: "Intervencije",
    to: "/manager/interventions",
    icon: "M12 9v4m0 4h.01M10.3 4.3L2.6 18a2 2 0 0 0 1.7 3h15.4a2 2 0 0 0 1.7-3L13.7 4.3a2 2 0 0 0-3.4 0z",
  },
];

export function ManagerLayout() {
  const { auth, logout } = useAuth();
  const { state } = useStaffRealtime();
  const interventions = useManagerInterventions();
  const pendingCount = interventions.data?.length ?? 0;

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
      <main className="mx-auto max-w-6xl px-4 py-6 sm:px-6">
        <Outlet />
      </main>
      <nav
        aria-label="Glavna navigacija"
        className="fixed inset-x-0 bottom-0 border-t border-slate-200 bg-white pb-[env(safe-area-inset-bottom)]"
      >
        <div className="mx-auto grid min-h-16 max-w-6xl grid-cols-2">
          {tabs.map((tab) => {
            const count = tab.to === "/manager/interventions" ? pendingCount : 0;
            return (
              <NavLink
                key={tab.to}
                end={tab.to === "/manager"}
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
                          <span className="sr-only"> neriješenih</span>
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