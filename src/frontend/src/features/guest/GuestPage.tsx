import { useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useParams } from 'react-router-dom'; // ako koristiš v7 paket: 'react-router'
import {
  ApiError,
  MAX_ITEM_QUANTITY,
  accessTable,
  fetchMenu,
  newIdempotencyKey,
  setGuestToken,
  submitOrder,
  type GuestOrder,
  type MenuDrink,
} from './api';

type View = 'home' | 'menu' | 'cart' | 'sent';

const eur = new Intl.NumberFormat('hr-HR', { style: 'currency', currency: 'EUR' });
const toCents = (price: number) => Math.round(price * 100);
const formatCents = (cents: number) => eur.format(cents / 100);

function statusOf(error: unknown): number {
  return error instanceof ApiError ? error.status : 0;
}

function submitErrorMessage(error: unknown): string {
  switch (statusOf(error)) {
    case 400:
      return 'Narudžba nije prihvaćena. Neko piće možda više nije dostupno – provjeri košaricu.';
    case 409:
      return 'Narudžba se istodobno obrađivala. Pokušaj ponovno.';
    case 0:
      return 'Nema veze s poslužiteljem. Pokušaj ponovno.';
    default:
      return 'Slanje nije uspjelo. Pokušaj ponovno.';
  }
}

function Shell({ children }: { children: React.ReactNode }) {
  return (
    <div className="min-h-dvh bg-slate-50 text-slate-900">
      <main className="mx-auto max-w-md px-4 pb-32 pt-6">{children}</main>
    </div>
  );
}

function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const status = statusOf(error);
  const rescan = status === 401 || status === 404;
  return (
    <Shell>
      <div role="alert" className="rounded-xl border border-slate-300 bg-white p-5">
        <p className="text-lg font-semibold">Greška</p>
        <p className="mt-2 text-slate-700">
          {rescan
            ? 'Pristup stolu nije valjan ili je istekao. Ponovno skeniraj QR kod na stolu.'
            : status === 0
              ? 'Nema veze s poslužiteljem.'
              : 'Nešto je pošlo po zlu.'}
        </p>
        {!rescan && onRetry && (
          <button
            type="button"
            onClick={onRetry}
            className="mt-4 min-h-11 w-full rounded-lg bg-teal-700 px-4 font-semibold text-white active:bg-teal-800"
          >
            Pokušaj ponovno
          </button>
        )}
      </div>
    </Shell>
  );
}

function Stepper({
  value,
  label,
  onChange,
}: {
  value: number;
  label: string;
  onChange: (value: number) => void;
}) {
  const btn =
    'h-11 w-11 rounded-lg border border-slate-300 bg-white text-xl font-semibold text-slate-900 active:bg-slate-200 disabled:opacity-40';
  return (
    <div className="flex items-center gap-1">
      <button
        type="button"
        aria-label={`Smanji količinu: ${label}`}
        className={btn}
        disabled={value === 0}
        onClick={() => onChange(value - 1)}
      >
        −
      </button>
      <span className="w-8 text-center text-base font-semibold tabular-nums" aria-live="polite">
        {value}
      </span>
      <button
        type="button"
        aria-label={`Povećaj količinu: ${label}`}
        className={btn}
        disabled={value >= MAX_ITEM_QUANTITY}
        onClick={() => onChange(value + 1)}
      >
        +
      </button>
    </div>
  );
}

export default function GuestPage() {
  const { tableCode = '' } = useParams();
  const queryClient = useQueryClient();
  const [view, setView] = useState<View>('home');
  const [cart, setCart] = useState<Record<string, number>>({});
  const [sent, setSent] = useState<GuestOrder | null>(null);
  const idempotencyKey = useRef<string | null>(null);

  const access = useQuery({
    queryKey: ['guest-access', tableCode],
    queryFn: async () => {
      const result = await accessTable(tableCode);
      setGuestToken(result.accessToken);
      return result;
    },
    enabled: tableCode !== '',
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  });

  const menu = useQuery({
    queryKey: ['guest-menu', tableCode],
    queryFn: fetchMenu,
    enabled: access.isSuccess && view !== 'home',
    retry: false,
});

  const submit = useMutation({
    mutationFn: (items: { drinkId: string; quantity: number }[]) => {
      idempotencyKey.current ??= newIdempotencyKey();
      return submitOrder(items, idempotencyKey.current);
    },
    onSuccess: (order) => {
      if (order.sessionToken) setGuestToken(order.sessionToken);
      idempotencyKey.current = null;
      setCart({});
      setSent(order);
      setView('sent');
    },
    onError: (error) => {
      if (statusOf(error) === 400) {
        idempotencyKey.current = null;
        void queryClient.invalidateQueries({ queryKey: ['guest-menu', tableCode] });
      }
    },
  });

  const setQty = (drinkId: string, quantity: number) => {
    idempotencyKey.current = null; // promijenjena košarica = nova narudžba = novi ključ
    setCart((prev) => {
      const next = { ...prev };
      if (quantity <= 0) delete next[drinkId];
      else next[drinkId] = Math.min(quantity, MAX_ITEM_QUANTITY);
      return next;
    });
  };

  if (tableCode === '') return <ErrorState error={new ApiError(404, 'No table code')} />;
  if (access.isPending) return <Shell><p className="text-slate-700">Učitavanje…</p></Shell>;
  if (access.isError) return <ErrorState error={access.error} onRetry={() => void access.refetch()} />;
  if (submit.isError && statusOf(submit.error) === 401) return <ErrorState error={submit.error} />;
  if (view === 'home') {
    return (
        <Shell>
        <h1 className="text-2xl font-bold">Stol {access.data.tableNumber}</h1>
        <p className="mt-1 text-slate-700">Što želite?</p>
        <div className="mt-6 space-y-4">
            <button
            type="button"
            onClick={() => setView('menu')}
            className="min-h-32 w-full rounded-2xl bg-teal-700 px-4 text-2xl font-bold text-white active:bg-teal-800"
            >
            Meni
            </button>
            <button
            type="button"
            disabled
            className="min-h-32 w-full rounded-2xl border border-slate-300 bg-white px-4 text-2xl font-bold text-slate-900 opacity-60"
            >
            Pozovi konobara
            <span className="mt-1 block text-base font-normal">Uskoro</span>
            </button>
        </div>
        </Shell>
    );
    }
  if (menu.isPending) return <Shell><p className="text-slate-700">Učitavanje menija…</p></Shell>;
  if (menu.isError) return <ErrorState error={menu.error} onRetry={() => void menu.refetch()} />;

  const lines: { drink: MenuDrink; quantity: number }[] = menu.data
    .filter((drink) => cart[drink.id])
    .map((drink) => ({ drink, quantity: cart[drink.id] }));
  const count = lines.reduce((sum, l) => sum + l.quantity, 0);
  const totalCents = lines.reduce((sum, l) => sum + toCents(l.drink.unitPrice) * l.quantity, 0);
  const tableNumber = access.data.tableNumber;

  const primary =
    'min-h-11 w-full rounded-lg bg-teal-700 px-4 font-semibold text-white active:bg-teal-800 disabled:opacity-50';
  const secondary =
    'min-h-11 w-full rounded-lg border border-slate-300 bg-white px-4 font-semibold text-slate-900 active:bg-slate-200';

  if (view === 'sent' && sent) {
    const sentCents = sent.items.reduce((sum, i) => sum + toCents(i.unitPrice) * i.quantity, 0);
    return (
      <Shell>
        <div className="flex items-center gap-3">
          <svg viewBox="0 0 24 24" className="h-8 w-8 text-teal-700" fill="none" stroke="currentColor" strokeWidth="2.5" aria-hidden="true">
            <path d="M5 13l4 4L19 7" strokeLinecap="round" strokeLinejoin="round" />
          </svg>
          <h1 className="text-2xl font-bold">Narudžba poslana</h1>
        </div>
        <p className="mt-2 text-slate-700">Stol {tableNumber}. Konobar će vam donijeti piće.</p>
        <ul className="mt-5 divide-y divide-slate-200 rounded-xl border border-slate-200 bg-white">
          {sent.items.map((item) => (
            <li key={item.drinkId} className="flex justify-between gap-3 px-4 py-3">
              <span>{item.quantity} × {item.drinkName}</span>
              <span className="tabular-nums">{formatCents(toCents(item.unitPrice) * item.quantity)}</span>
            </li>
          ))}
          <li className="flex justify-between px-4 py-3 font-semibold">
            <span>Ukupno</span>
            <span className="tabular-nums">{formatCents(sentCents)}</span>
          </li>
        </ul>
        <button
          type="button"
          className={`${primary} mt-5`}
          onClick={() => {
            setSent(null);
            setView('menu');
            submit.reset();
          }}
        >
          Naruči još
        </button>
      </Shell>
    );
  }

  if (view === 'cart') {
    return (
      <Shell>
        <h1 className="text-2xl font-bold">Košarica</h1>
        <p className="mt-1 text-slate-700">Stol {tableNumber}</p>
        {lines.length === 0 ? (
          <p className="mt-6 text-slate-700">Košarica je prazna.</p>
        ) : (
          <ul className="mt-5 divide-y divide-slate-200 rounded-xl border border-slate-200 bg-white">
            {lines.map(({ drink, quantity }) => (
              <li key={drink.id} className="flex items-center justify-between gap-3 px-4 py-3">
                <div className="min-w-0">
                  <p className="truncate font-medium">{drink.name}</p>
                  <p className="text-sm tabular-nums text-slate-600">
                    {formatCents(toCents(drink.unitPrice) * quantity)}
                  </p>
                </div>
                <Stepper value={quantity} label={drink.name} onChange={(q) => setQty(drink.id, q)} />
              </li>
            ))}
          </ul>
        )}
        {submit.isError && (
          <p role="alert" className="mt-4 rounded-lg border border-slate-300 bg-white p-3 text-slate-900">
            <span className="font-semibold">Greška: </span>
            {submitErrorMessage(submit.error)}
          </p>
        )}
        <div className="fixed inset-x-0 bottom-0 border-t border-slate-200 bg-white p-4">
          <div className="mx-auto max-w-md space-y-2">
            <div className="flex justify-between font-semibold">
              <span>Ukupno</span>
              <span className="tabular-nums">{formatCents(totalCents)}</span>
            </div>
            <button
              type="button"
              className={primary}
              disabled={lines.length === 0 || submit.isPending}
              onClick={() =>
                submit.mutate(lines.map((l) => ({ drinkId: l.drink.id, quantity: l.quantity })))
              }
            >
              {submit.isPending ? 'Šaljem…' : 'Pošalji narudžbu'}
            </button>
            <button type="button" className={secondary} disabled={submit.isPending} onClick={() => setView('menu')}>
              Natrag na meni
            </button>
          </div>
        </div>
      </Shell>
    );
  }

  return (
    <Shell>
      <h1 className="text-2xl font-bold">Stol {tableNumber}</h1>
      <button
        type="button"
        onClick={() => setView('home')}
        className="mb-3 min-h-11 text-slate-700 underline active:text-slate-900"
        >
        ← Natrag
        </button>
      <p className="mt-1 text-slate-700">Odaberi pića i pošalji narudžbu.</p>
      {menu.data.length === 0 ? (
        <p className="mt-6 text-slate-700">Meni trenutačno nije dostupan.</p>
      ) : (
        <ul className="mt-5 divide-y divide-slate-200 rounded-xl border border-slate-200 bg-white">
          {menu.data.map((drink) => (
            <li key={drink.id} className="flex items-center justify-between gap-3 px-4 py-3">
              <div className="min-w-0">
                <p className="truncate font-medium">{drink.name}</p>
                <p className="text-sm tabular-nums text-slate-600">{formatCents(toCents(drink.unitPrice))}</p>
              </div>
              <Stepper value={cart[drink.id] ?? 0} label={drink.name} onChange={(q) => setQty(drink.id, q)} />
            </li>
          ))}
        </ul>
      )}
      {count > 0 && (
        <div className="fixed inset-x-0 bottom-0 border-t border-slate-200 bg-white p-4">
          <div className="mx-auto max-w-md">
            <button type="button" className={primary} onClick={() => setView('cart')}>
              Košarica · {count} · {formatCents(totalCents)}
            </button>
          </div>
        </div>
      )}
    </Shell>
  );
}