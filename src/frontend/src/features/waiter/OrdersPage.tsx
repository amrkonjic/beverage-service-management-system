import { OrderCard } from "./OrderCard";
import { useWaiterOrders } from "./queries";
import type { WaiterOrder } from "./types";

function Section({
  title,
  orders,
  kind,
  emptyText,
}: {
  title: string;
  orders: WaiterOrder[];
  kind: "incoming" | "inProgress";
  emptyText: string;
}) {
  return (
    <section>
      <h2 className="text-lg font-semibold text-slate-900">
        {title} ({orders.length})
      </h2>
      {orders.length === 0 ? (
        <p className="mt-3 text-slate-600">{emptyText}</p>
      ) : (
        <ul className="mt-3 grid gap-3 sm:grid-cols-2">
          {orders.map((order) => (
            <OrderCard key={order.orderId} order={order} kind={kind} />
          ))}
        </ul>
      )}
    </section>
  );
}

export function OrdersPage() {
  const orders = useWaiterOrders();

  if (orders.isPending) return <p className="text-slate-600">Učitavanje…</p>;
  if (orders.isError) {
    return (
      <div role="alert" className="rounded-xl border border-slate-300 bg-white p-4">
        <p className="font-semibold text-slate-900">Greška: narudžbe se nisu učitale.</p>
        <button
          type="button"
          onClick={() => void orders.refetch()}
          className="mt-3 min-h-11 rounded-lg bg-indigo-700 px-4 font-semibold text-white active:bg-indigo-800"
        >
          Pokušaj ponovno
        </button>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      <Section
        title="U tijeku"
        orders={orders.data.inProgress}
        kind="inProgress"
        emptyText="Nema preuzetih narudžbi."
      />
      <hr className="border-slate-300" />
      <Section
        title="Nove"
        orders={orders.data.incoming}
        kind="incoming"
        emptyText="Nema novih narudžbi."
      />
    </div>
  );
}