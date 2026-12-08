import { useState } from "react";
import { formatTime } from "../waiter/format";
import { formatDateTime } from "./format";
import {
  managerErrorMessage,
  useAssignTables,
  useCloseSession,
  useLockSchedule,
  useManagerTables,
  useManagerWaiters,
} from "./queries";
import type { ManagerTable } from "./types";
import { ConfirmButton, InlineError, InlineStatus } from "./ui";
import { buildWaiterColorMap, type WaiterColor } from "./waiterColors";

type TableState = "free" | "occupied" | "intervention";

const stateLabels: Record<TableState, string> = {
  free: "Slobodan",
  occupied: "Zauzet",
  intervention: "Zauzet · intervencija",
};

function stateOf(table: ManagerTable): TableState {
  if (table.pendingInterventionCount > 0) return "intervention";
  return table.activeSessionId ? "occupied" : "free";
}

function cardClasses(table: ManagerTable, color: WaiterColor | null): string {
  if (table.pendingInterventionCount > 0) return "border-red-600 bg-red-50";
  const occupied = table.activeSessionId !== null;
  if (!color) return occupied ? "border-slate-400 bg-slate-100" : "border-slate-300 bg-white";
  return `${color.border} ${occupied ? color.tint : "bg-white"}`;
}

function TableCard({
  table,
  color,
  selected,
  onToggle,
}: {
  table: ManagerTable;
  color: WaiterColor | null;
  selected: boolean;
  onToggle: () => void;
}) {
  const close = useCloseSession();
  const sessionId = table.activeSessionId;

  return (
    <li className={`rounded-xl border-2 p-4 ${cardClasses(table, color)}`}>
      <div className="flex items-start justify-between gap-2">
        <div>
          <p className="text-3xl font-bold text-slate-900">{table.number}</p>
          <p className="mt-1 text-sm font-semibold text-slate-900">{stateLabels[stateOf(table)]}</p>
        </div>
        <label className="flex min-h-11 items-center gap-2 text-sm font-medium text-slate-900">
          <input
            type="checkbox"
            checked={selected}
            onChange={onToggle}
            className="h-5 w-5 accent-indigo-700"
          />
          <span>
            Odaberi<span className="sr-only"> stol {table.number}</span>
          </span>
        </label>
      </div>
      <p className="mt-2 text-sm text-slate-700">
        {table.assignedWaiterDisplayName
          ? `Konobar: ${table.assignedWaiterDisplayName}`
          : "Nije dodijeljen konobar"}
      </p>
      {sessionId && table.sessionOpenedAt && (
        <p className="text-sm text-slate-700">Sesija od {formatTime(table.sessionOpenedAt)}</p>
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
      {close.isError && <InlineError>{managerErrorMessage(close.error, "close")}</InlineError>}
    </li>
  );
}

function LegendItem({ swatch, label }: { swatch: string; label: string }) {
  return (
    <li className="flex items-center gap-2">
      <span aria-hidden="true" className={`h-3 w-3 rounded-full ${swatch}`} />
      {label}
    </li>
  );
}

export function ManagerTablesPage() {
  const tables = useManagerTables();
  const waiters = useManagerWaiters();
  const assign = useAssignTables();
  const lock = useLockSchedule();
  const [selected, setSelected] = useState<string[]>([]);
  const [waiterId, setWaiterId] = useState("");
  const [assignNotice, setAssignNotice] = useState<string | null>(null);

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

  const { lastScheduleLock, tables: tableList } = tables.data;
  const selectedIds = tableList.filter((t) => selected.includes(t.tableId)).map((t) => t.tableId);
  const colors = buildWaiterColorMap([
    ...(waiters.data?.map((w) => w.id) ?? []),
    ...tableList.flatMap((t) => (t.assignedWaiterId ? [t.assignedWaiterId] : [])),
  ]);

  const toggle = (tableId: string) =>
    setSelected((prev) =>
      prev.includes(tableId) ? prev.filter((id) => id !== tableId) : [...prev, tableId],
    );

  const handleAssign = () => {
    setAssignNotice(null);
    assign.mutate(
      { waiterId, tableIds: selectedIds },
      {
        onSuccess: (result) => {
          setSelected([]);
          const transferred = result.reduce((sum, r) => sum + r.transferredOrderCount, 0);
          setAssignNotice(
            `Konobaru ${result[0]?.assignedWaiterDisplayName ?? ""} dodijeljeni stolovi: ${result
              .map((r) => r.number)
              .join(", ")}.${transferred > 0 ? ` Prebačeno narudžbi u tijeku: ${transferred}.` : ""}`,
          );
        },
      },
    );
  };

  return (
    <div className="space-y-4">
      <section className="rounded-xl border border-slate-200 bg-white p-4">
        <h2 className="text-lg font-semibold text-slate-900">Raspored</h2>
        <p className="mt-1 text-sm text-slate-600">
          {lastScheduleLock
            ? `Zadnje zaključavanje: ${formatDateTime(lastScheduleLock.lockedAt)}${
                lastScheduleLock.lockedByDisplayName ? `, ${lastScheduleLock.lockedByDisplayName}` : ""
              }`
            : "Raspored još nije zaključavan."}
        </p>
        <div className="mt-3">
          <ConfirmButton
            label="Zaključaj raspored"
            confirmLabel="Potvrdi zaključavanje"
            pendingLabel="Zaključavam…"
            isPending={lock.isPending}
            onConfirm={() => lock.mutate()}
          />
        </div>
        {lock.isError && <InlineError>{managerErrorMessage(lock.error, "lock")}</InlineError>}
        {lock.isSuccess && <InlineStatus>Raspored je zaključan.</InlineStatus>}
      </section>

      <section className="rounded-xl border border-slate-200 bg-white p-4">
        <h2 className="text-lg font-semibold text-slate-900">Dodjela konobara</h2>
        <p className="mt-1 text-sm text-slate-600">
          Odaberi stolove kvačicama, zatim konobara.
        </p>
        <label htmlFor="waiter-select" className="mt-3 block text-sm font-medium text-slate-900">
          Konobar
        </label>
        <select
          id="waiter-select"
          value={waiterId}
          onChange={(event) => setWaiterId(event.target.value)}
          className="mt-1 min-h-12 w-full rounded-lg border border-slate-300 bg-white px-3 text-base text-slate-900"
        >
          <option value="">Odaberi konobara</option>
          {waiters.data?.map((waiter) => (
            <option key={waiter.id} value={waiter.id}>
              {waiter.displayName} · stolova: {waiter.assignedTableCount}
            </option>
          ))}
        </select>
        {waiters.isError && <InlineError>Popis konobara se nije učitao.</InlineError>}
        <p className="mt-3 text-sm text-slate-700">Odabrano stolova: {selectedIds.length}</p>
        <button
          type="button"
          disabled={!waiterId || selectedIds.length === 0 || assign.isPending}
          onClick={handleAssign}
          className="mt-2 min-h-12 w-full rounded-lg bg-indigo-700 px-5 font-semibold text-white active:bg-indigo-800 disabled:opacity-50 focus-visible:outline-2 focus-visible:outline-indigo-700 sm:w-auto"
        >
          {assign.isPending ? "Dodjeljujem…" : "Dodijeli odabrane stolove"}
        </button>
        {assign.isError && <InlineError>{managerErrorMessage(assign.error, "assign")}</InlineError>}
        {assignNotice && !assign.isError && <InlineStatus>{assignNotice}</InlineStatus>}
      </section>

      {tableList.length === 0 ? (
        <p className="text-slate-600">Nema stolova.</p>
      ) : (
        <>
          <ul
            aria-label="Legenda boja"
            className="flex flex-wrap gap-x-4 gap-y-2 text-sm text-slate-900"
          >
            {waiters.data?.map((waiter) => (
              <LegendItem
                key={waiter.id}
                swatch={colors.get(waiter.id)?.swatch ?? "bg-slate-400"}
                label={waiter.displayName}
              />
            ))}
            <LegendItem swatch="bg-slate-400" label="Bez konobara" />
            <LegendItem swatch="bg-red-600" label="Intervencija" />
          </ul>
          <ul className="grid grid-cols-1 gap-3 sm:grid-cols-2 md:grid-cols-3">
            {tableList.map((table) => (
              <TableCard
                key={table.tableId}
                table={table}
                color={table.assignedWaiterId ? (colors.get(table.assignedWaiterId) ?? null) : null}
                selected={selected.includes(table.tableId)}
                onToggle={() => toggle(table.tableId)}
              />
            ))}
          </ul>
        </>
      )}
    </div>
  );
}