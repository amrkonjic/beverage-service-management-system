import { useEffect, useState } from "react";
import { formatTime } from "./format";
import { useDeliverOrder, useTakeOrder, waiterErrorMessage } from "./queries";
import type { DeliveryOutcome, WaiterOrder } from "./types";

type Step = "idle" | "confirmOk" | "confirmIssue";

const focus = "focus-visible:outline-2 focus-visible:outline-indigo-700";
const iconButton = `flex h-12 w-12 items-center justify-center rounded-lg border border-slate-300 bg-white text-slate-900 active:bg-slate-200 disabled:opacity-50 ${focus}`;
const primaryButton = `min-h-12 rounded-lg bg-indigo-700 px-5 font-semibold text-white active:bg-indigo-800 disabled:opacity-50 ${focus}`;
const secondaryButton = `min-h-12 rounded-lg border border-slate-300 bg-white px-5 font-semibold text-slate-900 active:bg-slate-200 disabled:opacity-50 ${focus}`;

export function OrderCard({
  order,
  kind,
}: {
  order: WaiterOrder;
  kind: "incoming" | "inProgress";
}) {
  const take = useTakeOrder();
  const deliver = useDeliverOrder();
  const [step, setStep] = useState<Step>("idle");
  const busy = take.isPending || deliver.isPending;
  const itemCount = order.items.reduce((sum, item) => sum + item.quantity, 0);

  useEffect(() => {
    if (step !== "confirmOk") return;
    const timer = window.setTimeout(() => setStep("idle"), 3000);
    return () => window.clearTimeout(timer);
  }, [step]);

  const confirmDeliver = (outcome: DeliveryOutcome) => {
    deliver.mutate(
      { orderId: order.orderId, outcome },
      { onError: () => setStep("idle") },
    );
  };

  const errorText = take.isError
    ? waiterErrorMessage(take.error, "take")
    : deliver.isError
      ? waiterErrorMessage(deliver.error, "deliver")
      : null;

  return (
    <li className="rounded-xl border border-slate-200 bg-white p-4">
      <div className="flex items-start justify-between gap-3">
        <div>
          <p className="text-lg font-bold text-slate-900">Stol {order.tableNumber}</p>
          <p className="text-sm text-slate-600">Poslano u {formatTime(order.createdAt)}</p>
          {kind === "inProgress" && order.takenAt && (
            <p className="text-sm text-slate-600">Preuzeto u {formatTime(order.takenAt)}</p>
          )}
        </div>

        {kind === "incoming" && (
          <button
            type="button"
            className={primaryButton}
            disabled={busy}
            onClick={() => take.mutate(order.orderId)}
          >
            {take.isPending ? "Preuzimam…" : "Preuzmi"}
          </button>
        )}

        {kind === "inProgress" && step === "idle" && (
          <div className="flex gap-2">
            <button
              type="button"
              aria-label="Isporučeno"
              className={iconButton}
              disabled={busy}
              onClick={() => setStep("confirmOk")}
            >
              <svg aria-hidden="true" viewBox="0 0 24 24" className="h-6 w-6" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
                <path d="M5 13l4 4L19 7" />
              </svg>
            </button>
            <button
              type="button"
              aria-label="Isporučeno uz problem"
              className={iconButton}
              disabled={busy}
              onClick={() => setStep("confirmIssue")}
            >
              <svg aria-hidden="true" viewBox="0 0 24 24" className="h-6 w-6" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
                <path d="M6 6l12 12M18 6L6 18" />
              </svg>
            </button>
          </div>
        )}

        {kind === "inProgress" && step === "confirmOk" && (
          <button
            type="button"
            aria-label="Potvrdi isporuku"
            className={primaryButton}
            disabled={busy}
            onClick={() => confirmDeliver("ok")}
          >
            {deliver.isPending ? "Šaljem…" : "Potvrdi"}
          </button>
        )}
      </div>

      <details className="mt-3">
        <summary className={`flex min-h-11 cursor-pointer items-center text-sm font-medium text-slate-700 ${focus}`}>
          Stavke ({itemCount})
        </summary>
        <ul className="divide-y divide-slate-100">
          {order.items.map((item) => (
            <li key={item.name} className="flex justify-between gap-3 py-2 text-slate-900">
              <span>{item.name}</span>
              <span className="font-semibold tabular-nums">× {item.quantity}</span>
            </li>
          ))}
        </ul>
      </details>

      {kind === "inProgress" && step === "confirmIssue" && (
        <div className="mt-3 rounded-lg border border-slate-300 bg-slate-50 p-3">
          <p className="text-sm text-slate-900">
            <span className="font-semibold">Isporučeno uz problem.</span> Voditelj će riješiti
            intervenciju prije naplate. Ovo nije otkazivanje narudžbe.
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            <button
              type="button"
              className={primaryButton}
              disabled={busy}
              onClick={() => confirmDeliver("issue")}
            >
              {deliver.isPending ? "Šaljem…" : "Potvrdi problem"}
            </button>
            <button
              type="button"
              className={secondaryButton}
              disabled={busy}
              onClick={() => setStep("idle")}
            >
              Odustani
            </button>
          </div>
        </div>
      )}

      {errorText && (
        <p role="alert" className="mt-3 rounded-lg border border-slate-300 bg-slate-50 p-3 text-sm text-slate-900">
          <span className="font-semibold">Greška: </span>
          {errorText}
        </p>
      )}
    </li>
  );
}