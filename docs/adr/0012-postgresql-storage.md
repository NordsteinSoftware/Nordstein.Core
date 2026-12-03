# ADR 0012: PostgreSQL storage: what the foundation promises on any provider, and the package

- Status: accepted with the change that implements it (the owner accepted ADR 0008 decision 1 on
  2026-12-02 and approved the provider dependency of decision 6 below on 2026-12-03)
- Date: 2026-12-03
- Issue: [#106](https://github.com/NordsteinSoftware/Nordstein.Core/issues/106) (Phase 0,
  `Nordstein.Core.Storage.Postgres`)
- Settles: [ADR 0008](0008-core-as-the-platform-for-large-business-applications.md) decision 1,
  its open question (whether `Nordstein.Core.Storage.Postgres` takes the Npgsql EF Core provider
  as its one provider dependency), and the first two parts of the package it names: provider
  set-up and the migration runner

## Context

ADR 0008 decision 1 makes PostgreSQL the one production database and asks for
`Nordstein.Core.Storage.Postgres`. Until now every product wired PostgreSQL itself, and each
solved the same four things on its own:

- **The provider.** `UseNpgsql`, a connection string, the migrations assembly. A deployment of
  several tenants (ADR 0010) needs one connection pool per tenant, with the tenant's lifetime.
- **Migrations at startup.** Each product has its own `ISchemaMigrator` around
  `Database.MigrateAsync`, and none says what happens when two nodes start at once.
- **The duplicate key.** A unique index refuses a write with a provider exception. Each product
  catches `PostgresException` 23505 in its own place and turns it into its "already exists"
  answer. A place that forgets it answers with an internal error.
- **Tests.** The storage foundation was tested on the in-memory provider only, which has no
  unique index, no migration, no lock and no column precision. Nothing ran the generic
  repositories on the database every product runs on.

Running the foundation's tests on a real PostgreSQL for the first time found a defect: a
PostgreSQL `timestamptz` keeps microseconds, .NET counts in steps of 100 ns, so the entity a
write returned differed from the entity a later read returned by up to 900 ns. An equality
check, a cache entry or a "changed since" comparison across the two was wrong on the production
database and right in every in-memory test.

## Decision

1. **What can be said without naming a provider stays in `Nordstein.Core.Storage`.** Decisions
   2 to 4 are provider-neutral and hold for every product, with or without the new package. The
   package (decisions 5 to 7) holds only what needs the provider.
2. **A unique violation of a save is `EntityAlreadyExistsException`.** `NordsteinDbContext`
   overrides `SaveChanges` and `SaveChangesAsync`: a `DbUpdateException` whose inner exception
   is a `DbException` with SQLSTATE 23505 is rethrown as
   `EntityAlreadyExistsException(Type, inner)` with the `DbUpdateException` inside. SQLSTATE is
   the SQL standard's code and `DbException.SqlState` the BCL's place for it, so the check
   names no provider. The exception names the domain type of the first row of the refused
   statement, the row's own type where it has no domain type. Every other failure passes
   through unchanged. The repositories keep their look for the id before an insert: it gives
   the exception with the id for the plain mistake; the database decides the race.
3. **`IStorageDatabase` is the database as a whole, for the host.** The foundation registers
   it. `MigrateAsync` applies the migrations that are not applied yet and creates a missing
   database; `CanConnectAsync` reports whether the database answers and throws only when it is
   cancelled. Every call works on a context of its own, so the service is resolved at startup
   and in a health probe, outside every unit of work, and in a tenant scope it is that tenant's
   database.
   - **Every node migrates when it starts; none is appointed.** EF Core's PostgreSQL provider
     takes a lock on the migration history for the whole run, so one node migrates and the
     others wait and find nothing to apply. That is the "migration runner one node runs at a
     time" of ADR 0008, without a lock of Core's own. It is tested with eight nodes on one
     empty database.
   - **A relational model with tables and no migration is refused** before the database is
     touched. EF Core would create the history table and nothing else. Views and tables the
     model excludes from migrations do not count.
   - **On a provider without migrations the schema is created from the model**, so a host's
     startup code runs unchanged on the in-memory provider of its tests.
4. **A save stores every `DateTimeOffset` at microsecond precision and writes the stored value
   back into the saved instance.** `NordsteinDbContext` truncates the ticks below one
   microsecond (never rounds: a stored instant is never later than the one the clock gave) in
   what the save writes: every value of an added row, the changed values of a changed row. It
   does so on every provider. What a caller holds after a write is what a later read returns,
   and an in-memory test sees the values production stores. The offset is kept. A value the
   save does not write is not touched: aligning an unchanged property would send it. A property
   with a value converter is left alone (the model says how it is stored), and so are the
   properties of a complex type.
5. **`Nordstein.Core.Storage.Postgres` is the PostgreSQL set-up**, an opt-in provider package
   under ADR 0007 decision 1. `PostgresStorageModule<TContext>` registers the
   `DbContextOptions<TContext>` the foundation reads, on the Npgsql provider and one connection
   pool (`NpgsqlDataSource`). The product registers a `PostgresStorageOptions` with the
   connection string.
   - **The pool and the options are `InstancePerTenant`** (ADR 0010). A deployment of several
     tenants registers the options in each tenant scope; a tenant's pool is built from them and
     its connections are closed when the scope ends. Outside every tenant scope there are no
     options then, and a context is refused instead of reaching a default database.
   - **`PostgresStorageOptions` prints no connection string.**
   - **The container's `ILoggerFactory`, where it has one, receives the driver's and EF Core's
     log.** Values of parameters are not logged.
   - **Three callbacks** (`ConfigureDataSource`, `ConfigureProvider`, `ConfigureContext`) carry
     what the connection string cannot say. They are init-only properties, so a later one is
     added without breaking a product that sets none.
   - **The pool is not a service of the container.** It is registered under a key only the
     module knows. A product's own statements run on the unit of work's context; a product's
     pool for another database is left alone.
6. **The package takes `Npgsql.EntityFrameworkCore.PostgreSQL` as its one provider
   dependency.** Checked against the package bar of [`../dependencies.md`](../dependencies.md):
   1. *A need the BCL cannot meet:* the EF Core provider of Core's one production database.
      Every product on PostgreSQL references it today. It brings the Npgsql driver;
      `Microsoft.EntityFrameworkCore.Relational` is a dependency of `Nordstein.Core.Storage`
      already.
   2. *Provider coupling:* allowed as the one provider dependency of an opt-in package. No
      provider-neutral Core package references this one.
   3. *Licence:* the PostgreSQL Licence, permissive and OSI-approved.
   4. *Maintainer:* the Npgsql project, with several active maintainers, more than 1,000 GitHub
      stars and the EF Core team's cooperation.
   5. *Release:* 10.0.3, stable, for .NET 10, the version Core's test projects pin already.
   6. *The owner's approval:* given on 2026-12-03.
7. **The foundation and the package are tested on a real PostgreSQL** (ADR 0007 decision 6): the
   `Postgres/` folder of `Nordstein.Core.Storage.Tests` and
   `Nordstein.Core.Storage.Postgres.Tests`, on the harness and the pinned image the other
   PostgreSQL-backed tests use, inconclusive without a container runtime and required in CI.
   What needs no server is tested without one.

Open, each settled by the change that needs it:

- **A lock across nodes** (an advisory lock behind a provider-neutral contract with an
  in-process implementation for tests): with the item "several nodes" of #106, which brings its
  first users (jobs that run on one node, cache invalidation).
- **Sequences** (a number allocated inside the business transaction): with number ranges.
- **Helpers for partitioned tables:** with the first table that is partitioned (the audit
  trail).
- **A retry of a unit of work** that failed on a serialization failure or a deadlock. EF Core's
  retrying execution strategy does not fit: the transaction seam begins its own transactions.
  The retry belongs around `ITransaction.InvokeAsync` and needs its own design.
- **Other refusals of the database as domain exceptions** (a foreign key, a check constraint).
  Only the unique violation has a domain exception today.
- **`TimeSpan` and `TimeOnly`** have the same microsecond limit and are not truncated yet; the
  properties of a complex type are not either. No stored entity of Core has one.
- **A time-out for migrations** apart from the command time-out of ordinary statements, for a
  migration that rebuilds a large table.
- **A design-time factory** for `dotnet ef migrations add`; each product writes its own.

## Alternatives rejected

- **Translate the unique violation in the repositories.** Rejected: a product's own repository
  method, a join row and a save outside a repository would each need the same catch. The
  context is the one place every save passes.
- **Translate it in the PostgreSQL package only, by `PostgresException`.** Rejected: SQLSTATE is
  standard and the BCL carries it, so the neutral package can do it and a product that does not
  take the package gets it too.
- **Drop the repositories' look for the id before an insert.** Rejected: it would change the
  exception a caller gets for an id clash (the id would be missing from it), and on the
  in-memory provider, which has no unique index beyond the key, tests would stop seeing it.
- **Round timestamps instead of truncating.** Rejected: a rounded instant can be later than the
  clock's, so a record could be stamped in the future by half a microsecond.
- **Truncate in the clock.** Rejected: timestamps also arrive from callers and from other
  systems; the save is the one place every stored value passes.
- **Compare timestamps with a tolerance.** Rejected: every comparison in every product would
  have to know about it.
- **Normalise the offset to UTC on a save.** Rejected for the neutral package: the offset is
  the caller's data, and a provider that stores it would lose it.
- **A lock of Core's own around the migrations.** Rejected: the provider locks already, and a
  second lock could only disagree with it.
- **One node appointed to migrate (a job, a flag).** Rejected: it is an operations rule that a
  deployment can get wrong; every node migrating is correct without one.
- **Let the product keep calling `UseNpgsql`; ship no package.** Rejected: the pool per tenant
  and its lifetime would be written by every product, and the PostgreSQL implementations of
  later contracts (locks, sequences) need a home that may reference the provider.
- **The package without the provider, plain ADO.NET as in `Nordstein.Core.Search.Postgres`.**
  Rejected: setting up the provider is the package's purpose.
- **Register the pool as `NpgsqlDataSource` for everyone.** Rejected for now: it would become a
  contract, and it would collide with a product's pool for a second database. Opening it later
  is an addition.
- **Refuse `EnableRetryOnFailure` in the module.** Rejected: EF Core refuses the first
  transaction itself, with a clear message, and a test pins that.
- **Build locks, sequences and partition helpers now.** Rejected: an interface without its
  first user is designed blind, and Core's public surface cannot be taken back.

## Consequences

- **Behaviour changes for consumers**, each named in the change that brings this record:
  - A save a unique index refuses throws `EntityAlreadyExistsException` instead of
    `DbUpdateException`. A product that catches the provider exception for 23505 around a save
    of a `NordsteinDbContext` no longer sees it there: it catches
    `EntityAlreadyExistsException` (the provider exception is two levels inside) and can drop
    its own translation.
  - A stored `DateTimeOffset` loses its ticks below one microsecond on a save, also on the
    in-memory provider, and the saved instance shows the stored value. On PostgreSQL the stored
    value is unchanged; what changes is the instance a caller holds. A test that compared a
    written value with a 100 ns clock reading compares microseconds now.
  - A save runs change detection once more than before.
- **A refused save ends the unit of work.** The refused rows stay tracked by the context of the
  ambient transaction; the exception leaves `ITransaction.InvokeAsync`, which rolls back.
- **A product on PostgreSQL can drop** its provider registration, its schema migrator and its
  duplicate-key catch for the package, `IStorageDatabase` and the exception.
- **The storage tests need a container runtime for the PostgreSQL part.** Without one they are
  inconclusive; CI requires them.
- **`Nordstein.Core.Storage` stays provider-neutral.** Its tests reference the Npgsql provider,
  the shipped package does not.
