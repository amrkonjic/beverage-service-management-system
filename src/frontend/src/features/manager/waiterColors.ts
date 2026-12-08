export interface WaiterColor {
  border: string;
  tint: string;
  swatch: string;
}

// Klase su ispisane doslovno da ih Tailwind pronađe pri buildu.
export const WAITER_COLORS: WaiterColor[] = [
  { border: "border-violet-600", tint: "bg-violet-100", swatch: "bg-violet-600" },
  { border: "border-blue-600", tint: "bg-blue-100", swatch: "bg-blue-600" },
  { border: "border-sky-400", tint: "bg-sky-100", swatch: "bg-sky-400" },
  { border: "border-pink-500", tint: "bg-pink-100", swatch: "bg-pink-500" },
  { border: "border-teal-600", tint: "bg-teal-100", swatch: "bg-teal-600" },
  { border: "border-lime-600", tint: "bg-lime-100", swatch: "bg-lime-600" },
  { border: "border-fuchsia-600", tint: "bg-fuchsia-100", swatch: "bg-fuchsia-600" },
];

export function buildWaiterColorMap(waiterIds: string[]): Map<string, WaiterColor> {
  const sorted = [...new Set(waiterIds)].sort();
  return new Map(sorted.map((id, index) => [id, WAITER_COLORS[index % WAITER_COLORS.length]]));
}