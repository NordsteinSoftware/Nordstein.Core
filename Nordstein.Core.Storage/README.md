# Nordstein.Core.Storage

Product-agnostic EF Core storage foundation for Nordstein applications.

- `NordsteinDbContext` — a reusable context base that applies discovered model configurations,
  enforces the `RowVersion` optimistic-concurrency-token convention, reports a unique violation as
  `EntityAlreadyExistsException` and stores timestamps at the precision of the database
- `Entity` stored-entity base, `IEntity` / `IArchivableEntity` contracts, and `IMapper<,>`
- `AbstractRepository<,>` and `ArchivableRepository<,>` — generic CRUD, paging, soft-delete,
  optimistic concurrency on a row version, the author of every write (`CreatedBy`, `UpdatedBy`),
  deferred change notifications and an optional reference-data cache
- The ambient-transaction seam: `AmbientDbContext` and `ITransaction`
- `EntityCache<>` / `EntityCacheVersions<>` — a scope-local cache whose invalidation reaches every scope of the tenant (the whole process where no tenant scope is begun)
- `AbstractEntityConfiguration<>`, and helpers (`LikePattern`, `ExcludeArchived`)
- Autofac discovery of a consuming assembly's entities, configurations and repositories
- `IStorageDatabase` for the host: apply the migrations at startup (several nodes may at once), ask
  whether the database answers

Provider-neutral: it depends only on `Microsoft.EntityFrameworkCore.Relational`. Each product supplies
its concrete `DbContext` and its migrations. PostgreSQL is set up by the opt-in
[`Nordstein.Core.Storage.Postgres`](../Nordstein.Core.Storage.Postgres); a test registers the in-memory
provider's `DbContextOptions<TContext>` itself.

Register a product's storage assembly explicitly; the provider comes from the registered
`DbContextOptions<TContext>`:

```csharp
builder.RegisterModule(new StorageFoundationModule<StorageDbContext>(
    typeof(Product.Storage.Module).Assembly));
```

A product that is composed of business modules registers the foundation without an assembly, and each
module brings its storage assembly in its declaration (`module.UseStorage(...)`). One context then holds
every module's model, a module's tables live in the schema named by its key, and no foreign key crosses
a module's boundary — see [`docs/modules.md`](../docs/modules.md).

Core never scans all loaded assemblies and never assumes product types live beside the Core module.
