import { Outlet } from "react-router-dom";
import { useAuth } from "../auth/useAuth";
import { useStaffRealtime } from "../realtime/useStaffRealtime";
import { ConnectionIndicator } from "./ConnectionIndicator";

export function ManagerLayout() {
  const { auth, logout } = useAuth();
  const { state } = useStaffRealtime();

  return (
    <div className="min-h-dvh bg-slate-50">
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
    </div>
  );
}
