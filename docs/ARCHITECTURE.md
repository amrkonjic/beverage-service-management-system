# Persistence boundary

The backend keeps domain rules independent of database technology:

- `BeverageService.Domain` contains entities and business rules and has no EF Core or Npgsql dependency.
- `BeverageService.Infrastructure` references the domain and owns `BsmsDbContext`, PostgreSQL mappings, and EF Core migrations.
- The existing API host references infrastructure and registers `BsmsDbContext` using the externally supplied `ConnectionStrings__Bsms` configuration value. No connection string is stored in source.

Entity relationships use foreign keys without navigation properties. PostgreSQL is the source of truth; migrations version schema changes, and integration tests apply those migrations to a real PostgreSQL instance. PostgreSQL `xmin` is used as the optimistic concurrency token for orders, table sessions, and tables.