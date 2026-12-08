import { useEffect, useState, type ReactNode } from "react";

const focus = "focus-visible:outline-2 focus-visible:outline-indigo-700";

export function ConfirmButton({
  label,
  confirmLabel,
  pendingLabel,
  isPending,
  disabled,
  onConfirm,
}: {
  label: string;
  confirmLabel: string;
  pendingLabel: string;
  isPending: boolean;
  disabled?: boolean;
  onConfirm: () => void;
}) {
  const [armed, setArmed] = useState(false);

  useEffect(() => {
    if (!armed) return;
    const timer = window.setTimeout(() => setArmed(false), 3000);
    return () => window.clearTimeout(timer);
  }, [armed]);

  return (
    <button
      type="button"
      disabled={disabled || isPending}
      onClick={() => {
        if (!armed) {
          setArmed(true);
          return;
        }
        setArmed(false);
        onConfirm();
      }}
      className={`min-h-12 rounded-lg px-5 font-semibold disabled:opacity-50 ${focus} ${
        armed
          ? "bg-indigo-700 text-white active:bg-indigo-800"
          : "border border-slate-300 bg-white text-slate-900 active:bg-slate-200"
      }`}
    >
      {isPending ? pendingLabel : armed ? confirmLabel : label}
    </button>
  );
}

export function InlineError({ children }: { children: ReactNode }) {
  return (
    <p role="alert" className="mt-3 rounded-lg border border-slate-300 bg-slate-50 p-3 text-sm text-slate-900">
      <span className="font-semibold">Greška: </span>
      {children}
    </p>
  );
}

export function InlineStatus({ children }: { children: ReactNode }) {
  return (
    <p role="status" className="mt-3 rounded-lg border border-slate-300 bg-slate-50 p-3 text-sm text-slate-900">
      <span className="font-semibold">Gotovo: </span>
      {children}
    </p>
  );
}