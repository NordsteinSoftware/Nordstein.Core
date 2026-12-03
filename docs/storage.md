# Nordstein.Core.Storage

The product-agnostic EF Core storage foundation. It provides the pieces every Nordstein product would
otherwise reimplement — a reusable `DbContext` base, generic repositories, the ambient-transaction
seam, a reference-data cache, and assembly-scoped Autofac discovery — while leaving everything
provider- and schema-specific in the consuming product.

The package depends only on `Microsoft.EntityFrameworkCore.Relational` (plus `Autofac` and
`Nordstein.Core.Domain`). **No provider** (Npgsql, in-memory, …) is referenced, so a product's unit
tests run it on the in-memory provider without a server. PostgreSQL is the one production database
([ADR 0008](adr/0008-core-as-the-platform-for-large-business-applications.md) decision 1); its set-up
is the opt-in package [`Nordstein.Core.Storage.Postgres`](#postgresql-nordsteincorestoragepostgres),
the only Core package that references the Npgsql provider.

## What's in the box

| Type | Role |
|------|------|
| `NordsteinDbContext` | Abstract `DbContext` base. Applies every registered `IModelConfiguration`, enforces the `RowVersion` optimistic-concurrency-token convention and, in a product with business modules, the schema per module and the ban on foreign keys across modules. A save reports a unique violation as `EntityAlreadyExistsException` and stores timestamps at the precision of the database. Each product derives a concrete context from it. |
| `Entity` | Base record for stored entities: `Id`, `CreatedAt`, `UpdatedAt` + validation (set and ordered; the not-in-the-future check needs a clock and lives on the domain entity), and the three members the repository stamps: `RowVersion`, `CreatedBy`, `UpdatedBy`. |
| `IEntity`, `IArchivableEntity`, `IEntityAdapter`, `StoredDomainEntityAttribute`, `EntityExtensions` | Stored-entity contracts and the stored↔domain association the discovery reads. |
| `IMapper<TDomain,TStored>` | Bidirectional map between a domain entity and its stored form. One per entity, product-supplied. |
| `AbstractRepository<TDomain,TStored>` | Generic CRUD, paging (ordered by `CreatedAt` descending, then `Id` descending — a total order, so offset pages never repeat or skip same-instant rows), upsert, `GetMany`, optimistic concurrency on `RowVersion`, the stamp of every write (`StampUpdate`), deferred change notifications, optional caching. |
| `ArchivableRepository<TDomain,TStored>` | Adds soft-delete (`ArchiveAsync`/`UnarchiveAsync`), excludes archived rows from list queries, and can refuse hard deletes. |
| `AmbientDbContext`, `ITransaction` (from Core.Domain) | The ambient-transaction seam: one shared context/connection per logical unit, with post-commit side effects. |
| `IEntityCache<T>`, `EntityCache<T>`, `EntityCacheVersions<T>`, `CacheableAttribute` | In-memory cache for slow-changing reference data, scope-local, with invalidation that reaches every scope of the tenant ([`tenancy.md`](tenancy.md)). |
| `AbstractEntityConfiguration<T>`, `IModelConfiguration` | The per-entity EF configuration seam applied by `NordsteinDbContext`. |
| `LikePattern`, `ArchivableQueryExtensions.ExcludeArchived` | Query helpers. |
| `IRequestTimingSource`, `RequestTimingOptionsExtensions.AddRequestTimings` | Opt-in command timing into the unit of work's `IRequestTimings` — see [Request timings](#request-timings). |
| `StorageFoundationModule<TContext>` | Autofac module that wires the seam above and discovers a product assembly's entities, configurations, repositories and caches. Without an assembly it wires the seam alone, for a product whose entities come from business modules. |
| `IStorageDatabase` | The database as a whole, for the host: `MigrateAsync` brings the schema to this build's version, `CanConnectAsync` says whether the database answers — see [The database as a whole](#the-database-as-a-whole). |
| `BusinessModuleStorageExtensions.UseStorage` | The storage part of a business module's declaration: discovers the module's storage assembly and puts its tables under the schema and boundary rules — see [`modules.md`](modules.md). |

## Architecture

```
        product assembly                         Nordstein.Core.Storage
  ┌────────────────────────────┐         ┌──────────────────────────────────────┐
  │ StorageDbContext           │──────▶  │ NordsteinDbContext (model + RowVersion │
  │   : NordsteinDbContext     │         │   concurrency-token convention)        │
  │ DbContextOptions<…> (Npgsql│         │                                        │
  │   / in-memory) — product    │        │ StorageFoundationModule<TContext>      │
  │ AgentEntity : Entity        │  scan  │   discovers entities/configs/repos/    │
  │ AgentConfig : Abstract…Conf │◀──────▶│   caches; registers AmbientDbContext,  │
  │ AgentRepository : Abstract… │        │   ITransaction, Func<DbContext>        │
  │ AgentMapper : IMapper<…>    │        │                                        │
  └────────────────────────────┘        │ AbstractRepository<,> / Archivable…    │
                                         │ EntityCache<> / EntityCacheVersions<>  │
                                         └──────────────────────────────────────┘
```

The repositories are threaded off `DbContext` (the base), not the product's concrete context, so the
foundation never names a product type. The concrete context exists only to key
`DbContextOptions<TContext>` and the migrations assembly.

### The one rule

Core may not reference the product. When something belongs on both sides, Core declares the interface
and the product implements it. `StorageFoundationModule<TContext>` follows this: it takes the product
assembly and the product's concrete context type as inputs rather than reaching for them.

## Consuming it from a product

**1. A thin concrete context** — carries identity and migrations, nothing else:

```csharp
internal sealed class StorageDbContext : NordsteinDbContext
{
    public StorageDbContext(IEnumerable<IModelConfiguration> configurations,
        DbContextOptions<StorageDbContext> options) : base(configurations, options) { }
}
```

**2. Register the foundation and your provider** in the product's Autofac module:

```csharp
// Discovery + the ambient-transaction seam + generic repositories/caches.
builder.RegisterModule(new StorageFoundationModule<StorageDbContext>(
    typeof(Module).Assembly,
    // storage-only join entities that carry no Id (and so do not implement IEntity):
    typeof(SomeJoinEntity)));

// PostgreSQL: the provider and one connection pool per tenant (Nordstein.Core.Storage.Postgres).
builder.RegisterModule(new PostgresStorageModule<StorageDbContext>());
builder.RegisterInstance(new PostgresStorageOptions { ConnectionString = connectionString });
```

A product that does not take the PostgreSQL package registers `DbContextOptions<TContext>` itself; that
registration is all the foundation reads. A test container does the same with the in-memory provider.

`StorageFoundationModule` registers `AmbientDbContext`, `ITransaction`, an ambient-aware
`Func<DbContext>`, and — per discovered entity — the entity, its `AbstractEntityConfiguration<>` (as
`IModelConfiguration`), its `AbstractRepository<,>` (as every interface it implements) and, when the
entity is `[Cacheable]`, its `IEntityCache<>` and per-tenant `EntityCacheVersions<>`. A product service
that needs the concrete context registers its own `Func<StorageDbContext>` the same way.

A product that is composed of business modules registers the foundation once, without an assembly
(`new StorageFoundationModule<StorageDbContext>()`), and each module brings its storage assembly with
`UseStorage` in its declaration. The model is then held to two rules when it is built: a module's tables
and views live in the schema named by the module's key, and no foreign key crosses a module's boundary
([`modules.md`](modules.md)). The foundation is registered for one context type per container; a second
type is refused, and a second registration for the same type adds nothing twice.

A deployment that serves several tenants, each with its own database, registers
`DbContextOptions<TContext>` in each tenant scope instead of in the container
([`tenancy.md`](tenancy.md)); nothing else in the wiring changes, because contexts and repositories are
created in the unit of work and read the options there.

**3. Per entity, five product-side pieces** (discovered automatically): a domain interface + entity, a
stored `… : Entity` record with `[StoredDomainEntity(typeof(IThing))]`, an
`AbstractEntityConfiguration<ThingEntity>`, an `IMapper<IThing, ThingEntity>`, and an
`AbstractRepository<IThing, ThingEntity>`.

## The database as a whole

The foundation registers `IStorageDatabase` for the host
([ADR 0012](adr/0012-postgresql-storage.md)). It is not for feature code: a repository works in a unit
of work, this service works on the database.

```csharp
// At startup, before the first unit of work:
await container.Resolve<IStorageDatabase>().MigrateAsync(cancellationToken);

// In a health probe:
bool answers = await database.CanConnectAsync(cancellationToken);
```

- `MigrateAsync` applies every migration of the context's migrations assembly that is not applied yet,
  and creates a database that does not exist. A second call changes nothing. Several nodes of a product
  may call it when they start: on PostgreSQL the provider locks the migration history, so one node
  migrates and the others wait and find nothing left to apply. No node needs to be the one that
  migrates.
- A relational model with tables and no migration at all is refused with `InvalidOperationException`
  before the database is touched. Views, and tables the model excludes from migrations, do not count:
  another party creates them. EF Core would create its history table and nothing else, and the first
  query would fail on a missing table. The usual cause is a migrations assembly that the provider's
  options do not name.
- On a provider without migrations (the in-memory provider of tests) `MigrateAsync` creates the schema
  from the model, so a host's startup code runs unchanged in a test.
- `CanConnectAsync` returns `false` for a database that cannot be reached or does not exist. It throws
  only when it is cancelled.
- Every call works on a context of its own and disposes it. It joins no ambient transaction, so call it
  outside `ITransaction.InvokeAsync`.
- Resolved in a tenant scope, the service is that tenant's database ([`tenancy.md`](tenancy.md)): a
  deployment of several tenants migrates each tenant's database through that tenant's scope.
- The product owns its migrations, in one history for the product, also when it is composed of business
  modules ([`modules.md`](modules.md)). A migration that needs a long time under the provider's command
  time-out is the product's to configure in the provider's options.

## Conventions worth knowing

- **The repository stamps every write**
  ([ADR 0009](adr/0009-entity-base-row-version-authorship-and-the-actor-seam.md)). A repository constructor takes the container's `IClock` and
  `IActorContext` ([`actors.md`](actors.md)) after `AmbientDbContext`, and reads both on each write,
  never the machine clock and never a remembered actor. `Nordstein.Core.Common.Module` registers
  both; a container without that module registers its own.
  - An insert (`AddAsync`, `AddRangeAsync`, the insert of `UpsertAsync`) stores `RowVersion` 1 and the
    current actor as `CreatedBy` and `UpdatedBy`.
  - Every later write (`UpdateAsync`, the update of `UpsertAsync`, archive, unarchive) stores
    `RowVersion` + 1, `UpdatedAt` from the clock, the current actor as `UpdatedBy`, and keeps
    `CreatedBy`.
  - What the mapper put into the three members is overwritten, so a mapper towards storage leaves them
    out. A mapper towards the domain passes the stored entity as the `IDomainEntityData`.
- **Optimistic concurrency on `RowVersion`.** `NordsteinDbContext` marks `RowVersion` as the EF
  concurrency token of every type that derives from `Entity`, so `UPDATE/DELETE … WHERE RowVersion =
  @original` guards against lost updates. The repository pre-checks in memory (the caller's version
  must be the row's) and the database enforces it for the writer that lost a race after that check.
  `UpdatedAt` is no token: two writes of one instant differ in their version. A model that ignores
  `RowVersion` is refused when it is built; a keyless type (a view) is never written and may.
- **A key that exists already is `EntityAlreadyExistsException`.** `AddAsync` and `AddRangeAsync` look for
  the id before they insert, which catches the plain mistake. A writer that loses a race after that look,
  and every other unique index or constraint, is refused by the database. `NordsteinDbContext` turns that
  refusal (SQLSTATE 23505, read from `DbException.SqlState`, so no provider is named) into
  `EntityAlreadyExistsException` with the provider's `DbUpdateException` inside, for `SaveChanges` and
  `SaveChangesAsync`, whoever calls them. The exception names the domain type of the first row of the
  refused statement. A product maps this one exception to its "already exists" answer and catches no
  provider exception for it. Other refusals (a foreign key, a check constraint) and a lost update pass
  through unchanged. A statement outside a save (`ExecuteUpdateAsync`, SQL) is not translated.
- **A refused save ends the unit of work.** The rows of the refused save stay tracked by the context of
  the ambient transaction, and a second save in the same unit would send them again. Let the exception
  leave `ITransaction.InvokeAsync`, which rolls back, and answer or retry from outside in a new unit of
  work.
- **Timestamps are stored to the microsecond, and the caller sees what is stored.** PostgreSQL keeps a
  `timestamptz` to the microsecond; .NET counts in steps of 100 ns. A save truncates every
  `DateTimeOffset` it writes to the microsecond (never rounds, so a stored instant is never later than
  the one the clock gave) and writes the stored value back into the saved instance. The entity a
  repository returns from a write therefore equals the entity a later read returns, on every provider,
  in-memory tests included. The offset is kept. Written are all values of an added row and the changed
  values of a changed row; an unchanged property of an attached instance and the key of a row that is
  not new are not part of the write and are not touched. Also left as they are: a property with a value
  converter (the model says how it is stored), the properties of a complex type, `TimeSpan` and
  `TimeOnly` values, a value an interceptor sets during the save, and a value a statement outside a save
  writes. PostgreSQL stores an instant, not an offset: the Npgsql provider refuses a `DateTimeOffset`
  whose offset is not zero, so hand a repository UTC values, as the clock does.
- **A write of your own goes through `StampUpdate`.** A derived repository that changes a tracked row
  itself computes the new values with `StampUpdate(changed, existing)` before `SetValues`; it sets
  `UpdatedAt`, `UpdatedBy`, the next `RowVersion` and keeps `CreatedBy`:

  ```csharp
  ThingEntity existing = await context.Set<ThingEntity>().SingleAsync(e => e.Id == id, cancellationToken);
  context.Entry(existing).CurrentValues.SetValues(StampUpdate(existing with { State = closed }, existing));
  await context.SaveChangesAsync(cancellationToken);
  ```

  A set-based write (`ExecuteUpdateAsync`, SQL) never reaches the repository: it raises `RowVersion` by
  one and sets `UpdatedBy` and `UpdatedAt` in its own statement, or a writer that read the row before
  it will overwrite it unnoticed.
- **Soft delete.** Derive from `ArchivableRepository<,>` and implement `IArchivableEntity`. Archived
  rows are excluded from list/paged queries but still resolve by id, so history keeps loading.
  `ArchiveAsync` calls `LockForArchiveAsync`, then reads the row (a tracked copy is reloaded), then
  `ArchiveRelationsAsync`. The hook is a no-op; override it with the provider's row lock (PostgreSQL:
  `SELECT 1 … FOR NO KEY UPDATE`) so a concurrent archive of the same row returns `false` before any
  relation clean-up, not after it through the concurrency token.
- **Reference-data cache.** Mark a slow-changing entity `[Cacheable]`. Entries are per-lifetime-scope
  (a cached domain object holds the repository it came from), but invalidation reaches every unit of
  work of the tenant via the per-tenant `EntityCacheVersions<>` ([`tenancy.md`](tenancy.md); where no
  tenant scope is begun that is the whole process). Never cache high-volume entities. The cache is
  bypassed while a transaction is active.
- **The transaction seam.** Repository writes run inside `ITransaction.InvokeAsync`. Nested calls share
  the one ambient context/connection (never promoting to a two-phase transaction), and change
  notifications fire only after the outermost commit. The caller's cancellation token is honored when
  the transaction begins and inside the operation, never during commit or rollback: a commit cancelled
  mid-flight could report failure for a transaction the database did commit.
- **Fencing writes.** `AddAsync`, `AddRangeAsync`, `UpsertAsync`, `RemoveAsync`, `RemoveAllAsync` and the
  `UpdateRelationsAsync` hook (called inside `UpdateAsync`, before the save) are virtual. A repository of
  an immutable or guarded entity overrides them to throw. `UpdateAsync` itself is not virtual: fence it
  in `UpdateRelationsAsync`.
- **Search patterns.** Build `LIKE` right-hand sides with `LikePattern.Contains` (it lowercases and
  escapes wildcards); lower the column in the query too.

## PostgreSQL: `Nordstein.Core.Storage.Postgres`

The opt-in package that sets the foundation up on PostgreSQL
([ADR 0012](adr/0012-postgresql-storage.md)). No other Core package references it, and it is the only
one that references the Npgsql EF Core provider, so a product's domain and application rings never see
the provider.

```csharp
builder.RegisterModule(new StorageFoundationModule<StorageDbContext>(typeof(Module).Assembly));
builder.RegisterModule(new PostgresStorageModule<StorageDbContext>());
builder.RegisterInstance(new PostgresStorageOptions { ConnectionString = connectionString });
```

- **What it registers.** `DbContextOptions<TContext>` on the Npgsql provider, built on one connection
  pool (an `NpgsqlDataSource`). Both are `InstancePerTenant`: one for the container where no tenant
  scope is begun, one per tenant scope otherwise, disposed with the scope, which closes the pool's
  connections. Building a pool opens no connection.
- **`PostgresStorageOptions`** names the database: the connection string, nothing else. The record's
  `ToString` leaves the connection string out, so an options object that reaches a log line gives away no
  password. Without registered options, or with an empty connection string, the first resolution of a
  context fails with an `InvalidOperationException` (inside Autofac's `DependencyResolutionException`)
  that says where to register them.
- **Several tenants.** Register the module on the container and a `PostgresStorageOptions` in each
  tenant scope, none on the container ([`tenancy.md`](tenancy.md)). Each tenant then has its pool on its
  database, `IStorageDatabase` resolved in a tenant's scope migrates that tenant's database, and a
  context resolved outside every tenant scope is refused instead of reaching some default database.
- **Logging.** Where the container has an `ILoggerFactory`, the driver and EF Core log to it. Values of
  parameters are not logged; leave `EnableSensitiveDataLogging` and the driver's parameter logging off
  in production, they put record contents into the log.
- **Three callbacks** for what the connection string cannot say, as init-only properties of the module:

  ```csharp
  builder.RegisterModule(new PostgresStorageModule<StorageDbContext>
  {
      ConfigureDataSource = pool => pool.EnableDynamicJson(),
      ConfigureProvider = provider => provider.MigrationsHistoryTable("migrations", "product"),
      ConfigureContext = options => options.AddRequestTimings(),
  });
  ```

  They run after Core's own set-up, once per pool, so once per tenant: keep them free of state. The
  migrations assembly is the assembly of the context unless `ConfigureProvider` names another.
- **No retrying execution strategy** (`EnableRetryOnFailure`). The transaction seam begins its own
  transactions, which a retrying strategy refuses. A unit of work that failed on a serialization failure
  or a deadlock is run again by its caller, from outside `ITransaction.InvokeAsync`.
- **Timestamps are UTC.** A `timestamptz` column stores an instant; the provider refuses a
  `DateTimeOffset` whose offset is not zero. The clock and the repositories' stamps are UTC already.
- **What the package does not hold yet**: a lock across nodes, sequences and helpers for partitioned
  tables. Each arrives with the Core service that needs it (ADR 0012, open list). A product's own
  PostgreSQL statements (a row lock, an advisory lock, `SKIP LOCKED`) go through EF Core's `FromSql` and
  `ExecuteSqlAsync` on the unit of work's context and need nothing from this package.

`Nordstein.Core.Storage.Postgres.Tests` checks the wiring without a server (the options, the lifetimes,
the callbacks, the refusals) and, on a real PostgreSQL, that a context of the module migrates, writes
and reads, that two tenants on two databases stay apart, and that a pool's connections are closed when
its tenant scope ends.

## Request timings

A product opts its context in to command timing, so the database time of a unit of work lands in that unit's
`IRequestTimings` ([diagnostics.md](diagnostics.md)) under `RequestTimingNames.Database` (`db`):

```csharp
internal sealed class StorageDbContext : NordsteinDbContext, IRequestTimingSource
{
    public StorageDbContext(IEnumerable<IModelConfiguration> configurations,
        DbContextOptions<StorageDbContext> options, IRequestTimings? timings = null)
        : base(configurations, options)
    {
        RequestTimings = timings;
    }

    public IRequestTimings? RequestTimings { get; }
}

options.UseNpgsql(connectionString).AddRequestTimings();
```

- `AddRequestTimings()` (`Nordstein.Core.Storage.Diagnostics`) adds one stateless `DbCommandInterceptor` to the
  options; calling it again adds nothing. Each executed, failed or cancelled command adds its duration and one
  count; each data reader adds its reading time (from creation until disposal), so a large result counts in
  full. No command text or parameter is recorded.
- The context hands over the accumulator through `IRequestTimingSource`, resolved with the context from the
  same lifetime scope; a context without the interface, or with no accumulator (design time, a migration
  tool), is skipped. `NordsteinDbContext` itself is unchanged, so opting in breaks no existing context.
- Hand-written ADO.NET commands on the context's connection bypass EF Core and are not timed; a product that
  runs them times them itself under the same name. The in-memory provider runs no command, so in-memory tests
  record no database time; the interceptor's own tests call its overrides directly.

## Tests

`Nordstein.Core.Storage.Tests` exercises the foundation against an in-memory `NordsteinDbContext` with
a self-contained test domain: discovery wiring, CRUD round-trips, the concurrency-token behaviour, the
stamps of a write (`EntityStampTests`), the model convention, the cache, and the query helpers. The in-memory provider lives in the **test** project
only — the library itself stays provider-neutral.

The in-memory provider has no unique index, no migration, no lock and no column precision, so the tests
in `Nordstein.Core.Storage.Tests/Postgres/` run the same foundation on a real PostgreSQL through the
harness of `Nordstein.Core.Testing.Postgres` ([`testing.md`](testing.md#the-postgresql-harness-nordsteincoretestingpostgres)):
what a write returns equals what a read returns, a racing add of one id, a unique index, the row version
as the token the database enforces, the order of time-ordered ids, and `IStorageDatabase` with a real
migration (an empty database, a second call, eight nodes at once, a database that does not exist). They
are inconclusive without a container runtime and required in CI. What needs no server is tested without
one: the translation of a unique violation with a stand-in for the provider's exception
(`UniqueViolationTests`), the precision of timestamps (`TimestampPrecisionTests`) and the paths of
`IStorageDatabase` that never reach a database (`StorageDatabaseTests`).
