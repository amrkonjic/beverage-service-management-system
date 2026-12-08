import { useState } from "react";
import { formatTime } from "../waiter/format";
import {
  managerErrorMessage,
  useManagerInterventions,
  useResolveIntervention,
} from "./queries";
import type { ManagerIntervention } from "./types";
import { InlineError } from "./ui";

function InterventionCard({ intervention }: { intervention: ManagerIntervention }) {
  const resolve = useResolveIntervention();
  const [note, setNote] = useState("");
  const trimmed = note.trim();
  const fieldId = `note-${intervention.orderId}`;

  return (
    <li className="rounded-xl border-2 border-red-600 bg-white p-4">
      <p className="text-lg font-bold text-slate-900">Stol {intervention.tableNumber}</p>
      <p className="text-sm font-semibold text-slate-900">Neriješena intervencija</p>
      <p className="mt-1 text-sm text-slate-700">
        Konobar: {intervention.waiterDisplayName ?? "nepoznat"}
      </p>
      {intervention.deliveredAt && (
        <p className="text-sm text-slate-700">Isporučeno u {formatTime(intervention.deliveredAt)}</p>
      )}
      <ul className="mt-3 divide-y divide-slate-100">
        {intervention.items.map((item) => (
          <li key={item.name} className="flex justify-between gap-3 py-2 text-slate-900">
            <span>{item.name}</span>
            <span className="font-semibold tabular-nums">× {item.quantity}</span>
          </li>
        ))}
      </ul>
      <label htmlFor={fieldId} className="mt-3 block text-sm font-medium text-slate-900">
        Napomena o rješenju (obavezno)
      </label>
      <textarea
        id={fieldId}
        rows={3}
        value={note}
        onChange={(event) => setNote(event.target.value)}
        className="mt-1 min-h-24 w-full rounded-lg border border-slate-300 bg-white p-3 text-base text-slate-900"
      />
      <button
        type="button"
        disabled={trimmed.length === 0 || resolve.isPending}
        onClick={() => resolve.mutate({ orderId: intervention.orderId, note: trimmed })}
        className="mt-3 min-h-12 w-full rounded-lg bg-indigo-700 px-5 font-semibold text-white active:bg-indigo-800 disabled:opacity-50 focus-visible:outline-2 focus-visible:outline-indigo-700 sm:w-auto"
      >
        {resolve.isPending ? "Spremam…" : "Označi riješenim"}
      </button>
      {resolve.isError && (
        <InlineError>{managerErrorMessage(resolve.error, "resolve")}</InlineError>
      )}
    </li>
  );
}

export function InterventionsPage() {
  const interventions = useManagerInterventions();

  if (interventions.isPending) return <p className="text-slate-600">Učitavanje…</p>;
  if (interventions.isError) {
    return (
      <div role="alert" className="rounded-xl border border-slate-300 bg-white p-4">
        <p className="font-semibold text-slate-900">Greška: intervencije se nisu učitale.</p>
        <button
          type="button"
          onClick={() => void interventions.refetch()}
          className="mt-3 min-h-11 rounded-lg bg-indigo-700 px-4 font-semibold text-white active:bg-indigo-800"
        >
          Pokušaj ponovno
        </button>
      </div>
    );
  }

  return (
    <div>
      <h2 className="text-lg font-semibold text-slate-900">
        Intervencije ({interventions.data.length})
      </h2>
      {interventions.data.length === 0 ? (
        <p className="mt-3 text-slate-600">Nema neriješenih intervencija.</p>
      ) : (
        <ul className="mt-3 grid gap-3 md:grid-cols-2">
          {interventions.data.map((intervention) => (
            <InterventionCard key={intervention.orderId} intervention={intervention} />
          ))}
        </ul>
      )}
    </div>
  );
}