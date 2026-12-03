# Tenancy

`Nordstein.Core.Common.Tenancy` gives "per tenant" a meaning in the container. A tenant is one
organisation that licenses a product and owns its data; each tenant has a database of its own. Decision
records: [ADR 0008](adr/0008-core-as-the-platform-for-large-business-applications.md) decision 2 and
[ADR 0010](adr/0010-the-tenant-scope.md).

## The one rule this area lives by

A service that keeps state or resources of one tenant in memory is registered per tenant. A service
registered for the process keeps none. Nothing in Core puts a tenant key on a row or a tenant filter on a
query: tenants are separated by their databases and by their scopes.

## Three levels

```
container (the process)          SingleInstance: clock, cryptography, catalogues
  └─ tenant scope                InstancePerTenant: cache state, event hubs, later keys and licence
       └─ unit of work           InstancePerLifetimeScope and per dependency: context, repositories
```

- **One tenant, which is every product today:** begin no tenant scope. The container is the tenant's
  scope, and `InstancePerTenant()` behaves as `SingleInstance()`. Nothing to do.
- **Several tenants:** begin one tenant scope per tenant and every unit of work inside its tenant's scope.

## The two calls

```csharp
// A service that holds one tenant's state:
builder.RegisterType<ExchangeRateCache>().As<IExchangeRateCache>().InstancePerTenant();

// A deployment of several tenants, once per tenant:
ILifetimeScope tenant = container.BeginTenantScope(tenantBuilder =>
    tenantBuilder.RegisterInstance(optionsOfThisTenantsDatabase));

// Every unit of work of that tenant:
await using ILifetimeScope unitOfWork = tenant.BeginLifetimeScope();
```

- `BeginTenantScope` is called on the container. Inside a unit of work or another tenant's scope it throws
  `InvalidOperationException`.
- The callback registers what only this tenant has. Inside the scope it replaces the container's
  registration of the same service. If it throws, no scope is begun.
- The caller owns the scope. Disposing it disposes that tenant's per-tenant instances; disposing the
  container does not.
- A per-tenant instance is created in the tenant scope, so its dependencies see the tenant's
  registrations. It must not depend on something of one unit of work: it would get an instance of its
  own that lives as long as the tenant.
- A `SingleInstance` service is created in the container. If it depends on a per-tenant service it gets
  the container's instance, which belongs to no tenant: what uses a per-tenant service is itself per
  tenant or shorter-lived.
- `InstancePerTenant()` in the callback of a scope, instead of on the container's builder, is kept by that
  scope, as `SingleInstance()` there is. In the callback of `BeginTenantScope` that is one instance for
  the tenant. Dispose the tenant scopes before the container.
- The domain module (`Nordstein.Core.Domain.Module`) and the storage foundation may be registered in the
  callback too, for a domain or storage assembly only this tenant has. What the container registered is
  not registered again; what one scope's callback registers does not count for another scope. A
  business module is declared on the container's builder only ([`modules.md`](modules.md)).

## What is per tenant in Core today

| Service | Package | Why |
|---------|---------|-----|
| `EntityCacheVersions<>` | Storage | A write of one tenant says nothing about the rows of another. |
| `DbContextOptions<TContext>` and the connection pool | Storage.Postgres | A tenant's database is its own, and so are the connections to it. |
| `IEventHub<>` | Common | An event and its history belong to one tenant. |
| `IEntityEventService` | Domain | A record change is announced to its tenant only. |

The database follows from the scope without any change in `Nordstein.Core.Storage`: contexts and
repositories are created in the unit of work and read `DbContextOptions<TContext>` there, so a deployment
of several tenants registers those options in each tenant scope ([`storage.md`](storage.md)). On
PostgreSQL, `PostgresStorageModule<TContext>` (`Nordstein.Core.Storage.Postgres`) does that: it is
registered once on the container, each tenant scope registers its `PostgresStorageOptions`, and the
options and the connection pool are `InstancePerTenant`
([`storage.md`](storage.md#postgresql-nordsteincorestoragepostgres)). `IStorageDatabase` resolved in a
tenant's scope migrates that tenant's database.

Still one for the process, and due before a deployment serves a second tenant: the master key ring and
the licence services. Each needs configuration per tenant.

## What a deployment of several tenants must do itself, for now

Core has the scope and not yet the hosting around it (ADR 0010, open list):

- Select the tenant of each request or job and begin the unit of work in that tenant's scope.
- Register what only a tenant has (the options of its database) in the tenant scopes and **not** in the
  container. Outside every tenant scope a per-tenant service resolves to the container's own instance,
  which belongs to no tenant; leaving the tenant-only registrations out of the container is what makes
  such a resolution fail instead.
- Run a job that touches tenant data once per tenant scope.

## Review focus (Standard of Care #3)

For anything per tenant the adversarial pass hunts for: a process-wide service that keeps a tenant's data
in a field; a per-tenant service that captures something of one unit of work; a path that resolves a
per-tenant service from the container in a deployment of several tenants; and state keyed by an id that two
tenants can share.
