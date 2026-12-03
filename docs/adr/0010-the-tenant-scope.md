# ADR 0010: The tenant scope is a lifetime scope between the container and a unit of work

- Status: accepted with the change that implements it (the owner chose a database per tenant and
  a path to several tenants on 2026-12-02 and left the shape of the scope to this record)
- Date: 2026-12-02
- Issue: [#106](https://github.com/NordsteinSoftware/Nordstein.Core/issues/106) (Phase 0, the
  tenant scope)
- Settles: [ADR 0008](0008-core-as-the-platform-for-large-business-applications.md) decision 2,
  its open question on the shape of the tenant scope. How a request or a job selects its tenant
  stays open, see below.

## Context

ADR 0008 decision 2 gives every tenant a database of its own and keeps one deployment for
several tenants possible. Its rule: everything that belongs to one tenant is reached through a
tenant scope, and no new Core service assumes that its process serves a single tenant.

Core had no such scope. A service was either one for the process (`SingleInstance`) or one per
unit of work (`InstancePerLifetimeScope`). What belongs to one installation was a process
singleton: the invalidation state of the entity cache, the event hubs, the entity change
notifications, the master key ring, the licence. With a second tenant in the process, each of
them would mix two tenants' state or serve one tenant's to the other.

The next items of #106 (the PostgreSQL package with its migration runner and locks, invalidation
across nodes, jobs) each hold something per database. They need the word "per tenant" to mean
something before they are written.

## Decision

1. **A tenant scope is a lifetime scope of the container**, tagged as such, a child of the
   container and the parent of every unit of work of that tenant. A deployment has three levels:
   the process (the container), the tenant (its scope), the unit of work (a request, a job run).
2. **`InstancePerTenant()` shares one instance per tenant scope.** Where no tenant scope is
   begun, the container serves one tenant and is that tenant's scope: the registration then
   behaves as `SingleInstance`. A product for one tenant changes nothing and begins no scope.
   To the container the lifetime is a root lifetime whose root is the tenant scope, so a
   registration made in the callback of a child scope is kept by that scope, as a
   `SingleInstance` registration made there is; in the callback of a tenant scope that is one
   instance for the tenant.
3. **`BeginTenantScope(configure)` begins a tenant scope, on the container only.** The callback
   registers what only this tenant has, such as the options that name its database; inside the
   scope such a registration replaces the container's. The caller owns the scope and disposes
   it. Begun inside a unit of work or inside another tenant's scope, it throws: the first would
   end the tenant with the unit of work, the second would inherit another tenant's
   registrations.
4. **The rule for a Core service:** a service that keeps state or resources of one tenant in
   memory is registered per tenant; a service registered for the process keeps none. Its docs
   page says which it is.
5. **Brought under the rule with this record**, because each holds one tenant's data in memory:
   - `EntityCacheVersions<>`: a write of one tenant no longer invalidates the cached rows of
     another.
   - `IEventHub<>`: an event of one tenant never reaches a subscriber of another, and each
     tenant's hub has its own history.
   - `IEntityEventService`: a change to a record of one tenant is announced to that tenant's
     subscribers only.
6. **The storage foundation needs no change for a database per tenant.** A context, a
   repository and a transaction are created in the unit of work and read their
   `DbContextOptions<TContext>` there. A deployment of several tenants registers those options
   in each tenant scope, and not in the container.
7. **Core does not yet say what identifies a tenant.** There is no tenant type and no tenant
   id. A tenant scope is known to whoever began it. The identity arrives with the code that
   selects a tenant for a request.
8. **Outside every tenant scope, a per-tenant component is the container's own instance.** In a
   deployment of several tenants that instance belongs to nobody. The protection today is by
   construction of the deployment: what only a tenant has is registered only in tenant scopes,
   so a component that needs it cannot be built outside one.

## What this record leaves open

Each is due before a deployment serves a second tenant.

- How a request or a job selects its tenant, where the list of tenants lives, and what
  identifies a tenant. This belongs to the hosting package of ADR 0008 decision 6.
- A switch that makes the container refuse a per-tenant component outside a tenant scope. It can
  be added without changing a deployment for one tenant.
- The master key ring (`IMasterKeyRing`, its file, its initializer) and the licence services.
  Each needs configuration per tenant (where the key file is, which licence applies) and stays
  one for the process until then.
- Hosted services and periodic jobs. They run on the container today; with several tenants a
  job that touches tenant data runs once per tenant scope.

Reviewed and left for the process, because they keep no tenant's data: the clock, the random
source, the keyed lock (`IAsyncLock`), the cryptography and credential primitives, the file
helpers, the text and CSV services, the setting catalogue (it describes settings from code; the
stored values come later and are per tenant), and the services of `Nordstein.Core.AI` and
`Nordstein.Core.Workflows`.

## Alternatives considered

- **A tenant key inside every service.** A context that names the current tenant, and every
  service partitions its state by it. Rejected: each service repeats the partitioning, and one
  forgotten key serves one tenant's state to another. A scope separates the instances
  themselves.
- **A container per tenant.** Rejected: every process-wide service would exist once per tenant,
  and nothing could be shared on purpose.
- **A tenant scope is always required, also for one tenant.** Rejected: every product and every
  test would begin a scope and route its units of work through it, for no gain while there is
  one tenant. The fallback is exactly today's behaviour, and the strict switch can follow.
- **The `Autofac.Multitenant` package.** Rejected: it brings its own container type and its own
  way of identifying a tenant, as a new dependency of every product. One tagged scope and one
  registration helper are what Core needs.
- **Autofac's matching-scope lifetime on two tags** (the tenant scope's and the container's).
  It gives the same sharing for a registration of the container, and it was the first
  implementation. Rejected in the review pass: Autofac refuses such a registration in the
  callback of every child scope, the tenant scope's own included, because the instance would be
  kept by an ancestor of the scope that holds the registration. A module of Core registered in
  a child scope would have stopped working.
- **A tenant id type now.** Rejected: nothing yet decides whether a tenant is named by an id or
  by a key, and adding the type later breaks nothing.
- **Tenant scopes anywhere in the scope tree.** Rejected, see decision 3.

## Consequences

- **New public surface:** `TenantScopeExtensions.BeginTenantScope` and
  `TenantScopeExtensions.InstancePerTenant` in `Nordstein.Core.Common.Tenancy`.
- **No consumer changes anything.** A container that begins no tenant scope resolves the same
  instances as before. The three registrations of decision 5 differ only under a tenant scope.
- **A product's own services follow the same rule** once the product plans for several tenants:
  per-tenant state is registered with `InstancePerTenant()`.
- **Docs:** [`../tenancy.md`](../tenancy.md) is new; [`../events.md`](../events.md) and
  [`../storage.md`](../storage.md) say what is per tenant.
