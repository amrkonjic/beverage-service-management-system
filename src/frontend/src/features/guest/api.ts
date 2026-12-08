export const MAX_ITEM_QUANTITY = 20;

export interface GuestAccess {
  accessToken: string;
  expiresAt: string;
  tableNumber: number;
}

export interface MenuDrink {
  id: string;
  name: string;
  unitPrice: number;
}

export interface OrderItemRequest {
  drinkId: string;
  quantity: number;
}

export interface GuestOrderItem {
  drinkId: string;
  drinkName: string;
  unitPrice: number;
  quantity: number;
}

export interface GuestOrder {
  orderId: string;
  sessionId: string;
  status: string;
  items: GuestOrderItem[];
  sessionToken: string | null;
  sessionTokenExpiresAt: string | null;
}

export class ApiError extends Error {
  status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

// Token gosta živi samo u memoriji: pre-order token, a nakon prve narudžbe token sesije.
let guestToken: string | null = null;

export function setGuestToken(token: string | null): void {
  guestToken = token;
}

interface RequestOptions {
  method?: string;
  body?: unknown;
  headers?: Record<string, string>;
  auth?: boolean;
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const headers = new Headers({ Accept: 'application/json', ...options.headers });
  if (options.body !== undefined) headers.set('Content-Type', 'application/json');
  if (options.auth !== false && guestToken) {
    headers.set('Authorization', `Bearer ${guestToken}`);
  }

  let response: Response;
  try {
    response = await fetch(path, {
      method: options.method ?? 'GET',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
    });
  } catch {
    throw new ApiError(0, 'Network error');
  }

  if (!response.ok) throw new ApiError(response.status, response.statusText);
  return (await response.json()) as T;
}

export function accessTable(tableCode: string): Promise<GuestAccess> {
  return request<GuestAccess>('/api/guest/access', {
    method: 'POST',
    body: { tableCode },
    auth: false,
  });
}

export function fetchMenu(): Promise<MenuDrink[]> {
  return request<MenuDrink[]>('/api/guest/menu');
}

export function submitOrder(items: OrderItemRequest[], idempotencyKey: string): Promise<GuestOrder> {
  return request<GuestOrder>('/api/guest/orders', {
    method: 'POST',
    body: items,
    headers: { 'Idempotency-Key': idempotencyKey },
  });
}

export function newIdempotencyKey(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}