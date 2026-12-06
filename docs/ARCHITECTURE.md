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