import { ConfirmButton, InlineError } from "../manager/ui";
import { formatTime } from "./format";
import { useCloseSession, useWaiterTables, waiterErrorMessage } from "./queries";
import type { WaiterTable } from "./types";

type TableState = "free" | "occupied" | "intervention";

function stateOf(table: WaiterTable): TableState {
  if (table.pendingInterventionCount > 0) return "intervention";
  return table.activeSessionId ? "occupied" : "free";
}

const styles: Record<TableState, { box: string; label: string }> = {
  free: { box: "border-emerald-600 bg-emerald-50", label: "Slobodan" },
  occupied: { box: "border-amber-500 bg-amber-50", label: "Zauzet" },
  intervention: { box: "border-red-600 bg-red-50", label: "Zauzet · intervencija" },
};

function TableCard({ table }: { table: WaiterTable }) {
  const close = useCloseSession();
  const state = stateOf(table);
  const sessionId = table.activeSessionId;

  return (
    <li className={`rounded-xl border-2 p-4 ${styles[state].box}`}>
      <p className="text-3xl font-bold text-slate-900">{table.number}</p>
      <p className="mt-1 text-sm font-semibold text-slate-900">{styles[state].label}</p>
      {sessionId && table.sessionOpenedAt && (
        <p className="mt-1 text-sm text-slate-700">Od {formatTime(table.sessionOpenedAt)}</p>
      )}
      {table.undeliveredOrderCount > 0 && (
        <p className="text-sm text-slate-700">Neisporučeno: {table.undeliveredOrderCount}</p>
      )}
      {table.pendingInterventionCount > 0 && (
        <p className="text-sm text-slate-700">Intervencije: {table.pendingInterventionCount}</p>
      )}
      {sessionId && (
        <div className="mt-3">
          <ConfirmButton
            label="Zatvori sesiju"
            confirmLabel="Potvrdi zatvaranje"
            pendingLabel="Zatvaram…"
            isPending={close.isPending}
            onConfirm={() => close.mutate(sessionId)}
          />
        </div>
      )}
      {close.isError && <InlineError>{waiterErrorMessage(close.error, "close")}</InlineError>}
    </li>
  );
}

export function TablesPage() {
  const tables = useWaiterTables();

  if (tables.isPending) return <p className="text-slate-600">Učitavanje…</p>;
  if (tables.isError) {
    return (
      <div role="alert" className="rounded-xl border border-slate-300 bg-white p-4">
        <p className="font-semibold text-slate-900">Greška: stolovi se nisu učitali.</p>
        <button
          type="button"
          onClick={() => void tables.refetch()}
          className="mt-3 min-h-11 rounded-lg bg-indigo-700 px-4 font-semibold text-white active:bg-indigo-800"
        >
          Pokušaj ponovno
        </button>
      </div>
    );
  }

  if (tables.data.length === 0) {
    return <p className="text-slate-600">Nemaš dodijeljenih stolova.</p>;
  }

  return (
    <div>
      <h2 className="text-lg font-semibold text-slate-900">Moji stolovi</h2>
      <ul className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-3 md:grid-cols-4">
        {tables.data.map((table) => (
          <TableCard key={table.tableId} table={table} />
        ))}
      </ul>
    </div>
  );
}