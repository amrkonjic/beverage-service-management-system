import type { StaffConnectionState } from "../realtime/useStaffRealtime";

const STATE_TEXT: Record<StaffConnectionState, string> = {
  connecting: "Povezivanje",
  connected: "Povezano",
  reconnecting: "Ponovno povezivanje",
  disconnected: "Prekinuta veza",
};

const STATE_COLOR: Record<StaffConnectionState, string> = {
  connecting: "bg-amber-500",
  connected: "bg-emerald-600",
  reconnecting: "bg-amber-500",
  disconnected: "bg-rose-600",
};

export function ConnectionIndicator({ state }: { state: StaffConnectionState }) {
  return (
    <span className="inline-flex items-center gap-2 text-sm text-slate-700">
      <span aria-hidden="true" className={`h-2.5 w-2.5 rounded-full ${STATE_COLOR[state]}`} />
      <span>{STATE_TEXT[state]}</span>
      <span className="sr-only">Status veze: {STATE_TEXT[state]}</span>
    </span>
  );
}
