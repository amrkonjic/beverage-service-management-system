# Persistence boundary

The backend keeps domain rules independent of database technology:

- `BeverageService.Domain` contains entities and business rules and has no EF Core or Npgsql dependency.
- `BeverageService.Infrastructure` references the domain and owns `BsmsDbContext`, PostgreSQL mappings, and EF Core migrations.
- The existing API host references infrastructure and registers `BsmsDbContext` using the externally supplied `ConnectionStrings__Bsms` configuration value. No connection string is stored in source.

Entity relationships use foreign keys without navigation properties. PostgreSQL is the source of truth; migrations version schema changes, and integration tests apply those migrations to a real PostgreSQL instance. PostgreSQL `xmin` is used as the optimistic concurrency token for orders, table sessions, and tables.

## Row-locking protocol

State-changing requests that can race use an explicit PostgreSQL transaction at the default `READ COMMITTED` isolation level. At transaction start, `RowLocks` sets a configurable local `lock_timeout` (5 seconds by default). A lock timeout (`55P03`) is returned as HTTP 409 with a retry instruction.

The request locks the authoritative row before reading the state used for its decision, then clears and reloads any tracked entities:

- Taking an order obtains `FOR SHARE` on its table before reloading the table and order. Shared locks allow waiters to take different orders at the same table concurrently, while blocking a reassignment.
- Reassigning tables obtains `FOR UPDATE` on all requested table rows, in ascending ID order, before loading transferable orders. This serializes reassignment against takes and orders overlapping table sets consistently.
- Closing a session obtains `FOR UPDATE` on the session before loading its orders.
- A guest submitting into an existing session obtains `FOR SHARE` on that session and rechecks that it remains active. This also applies when retrying after a concurrent first-session insert.

Each operation locks only one row type: a table or a session. The lock order prevents the take/reassignment and guest-order/session-close races; ascending ID order avoids deadlocks when requests need multiple table locks. `xmin` remains an additional optimistic concurrency check when saving.

## Staff real-time notifications

The SignalR hub is available at `/hubs/staff` to authenticated employees only. It sends the `changed` event with one `{ type }` argument: `orderSubmitted` for a new guest order, and `changed` for other staff workflow changes. Notifications contain no order or table data. The API sends them only after the database save or transaction commit succeeds; SignalR is not persistent storage and the database remains the source of truth.

Managers join the `managers` group when they connect. Waiters are addressed by their employee ID, so each client must continue to use its existing authorized REST endpoints to reload state. Guest orders notify the waiter assigned to the table, if any, and managers; taking or delivering an order, resolving an intervention, and closing a session notify the assigned waiter and managers; table assignment or reassignment notifies the old and new waiters and managers; schedule locking notifies managers only.

After connecting or reconnecting, clients must fetch current state again because notifications can be missed while disconnected. A browser cannot set the `Authorization` header during a WebSocket handshake, so the employee JWT is accepted in the `access_token` query parameter only on `/hubs/staff`. URLs can appear in server logs; do not log query strings. An established connection is not revalidated when its JWT expires. This implementation supports one server instance; without a backplane, other instances will not receive its notifications.

## Frontend

The React and strict TypeScript application lives in `src/frontend`. Under
`src/`, `api/` contains the fetch client and API errors, `auth/` owns employee
authentication, `routing/` enforces roles, `layouts/` contains staff shells,
`realtime/` owns the SignalR client, and `app/` configures TanStack Query.
Its API client uses `fetch` with the same-origin `/api` path. Vite proxies `/api` and
`/hubs` to the backend address from `Properties/launchSettings.json`
(`http://localhost:5088` by default); `BSMS_API_URL` overrides that target, and
the `/hubs` proxy enables WebSocket forwarding. This keeps browser requests
same-origin during development and avoids adding a backend CORS configuration.

Employee auth state, including the JWT, is stored in `localStorage` under
`bsms.auth` so a refresh or a closed tab does not end a staff member's shift.
This is a known trade-off: JavaScript running through an XSS vulnerability
could read the token, which is valid for 12 hours and has no refresh-token or
immediate-revocation flow. Expired or malformed stored state is discarded.

TanStack Query owns server-data caching; the database and REST API remain the
source of truth. The SignalR client at `/hubs/staff` sends no business data to
the UI: `changed` events and reconnection invalidate cached queries so the
client fetches current authorized state again. Automatic focus refetch remains
enabled, and 4xx `ApiError` responses are not retried.