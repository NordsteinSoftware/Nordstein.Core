# ADR 0008: Core becomes the platform for large business applications

- Status: accepted (the owner accepted all nine decisions, 2026-12-02, and chose the form of
  decision 2 that keeps multi-tenancy possible later that day)
- Date: 2026-12-02
- Issue: [#106](https://github.com/NordsteinSoftware/Nordstein.Core/issues/106) (the work, in order)
- Amends: ADR 0007 decision 1 (ASP.NET Core counts as a provider; opt-in packages of one
  provider may reference each other); the rule of [`../security.md`](../security.md) (scoped to
  `Nordstein.Core.Common.Security`)
- Settles: ADR 0001 decision 7, its item `Core.Storage.Postgres` (it is built)

## Context

Core today is a kernel for a product that runs as one process on small data: the entity pattern,
generic repositories, cryptography, credential primitives, a settings catalogue, a licence engine,
a workflow kernel, search and a test harness.

The owner set a larger target on 2026-12-02. Core is the base of large business applications:
dozens of business modules in one product, hundreds of users in several companies and sites,
millions of records kept for ten years or longer, and records that fall under bookkeeping and
quality regulation. Measured against that target, three things are in the way.

**The platform is missing, and the rules forbid it.** The products built on Core each wrote their
own authentication, token handling and start-up migration, and two wrote their own audit log.
That is the duplication Core exists to remove, in the code where a defect costs most. Three
written rules stood against moving it here:

- [`../security.md`](../security.md): Core never knows what an account, a user or a session is.
- `CLAUDE.md`, Hard Rules: framework-specific packages, ASP.NET among them, stay in the products.
- [`../dependencies.md`](../dependencies.md) item 2: no provider coupling in a shipped project.

**The kernel assumes a small product.** Each of these holds today and fails at the target's size:

- `StorageFoundationModule<TContext>` discovers entities in one product assembly.
- `UpdatedAt` is the optimistic-concurrency token, compared at microsecond precision
  (`ConcurrencyTokenExtensions`). Two writes stamped in the same microsecond, or under a clock
  that stands still, are not told apart, so the second can overwrite the first unnoticed.
- `DomainEntity<TSelf>` takes its id from `Guid.NewGuid()`. Random keys scatter the inserts of a
  large table across its whole primary-key index.
- An entity records when it changed, never who changed it.
- `EntityCacheVersions<T>`, `IEventHub<TEvent>`, `IAsyncLock` and `IPeriodicJob` live inside one
  process. A second node serves cache entries the first one invalidated and runs every periodic
  job again.
- `IRepository<T>.GetPagedAsync` pages by page number, and `IMapper<,>.Map` maps one row per
  awaited call that may run further queries.

**Nothing is published.** Core is at `0.1.0-dev` and every consumer pins a commit. A change to the
entity base or to a table shape costs one change here today. After the first business modules it
costs a data migration of every table in every installation.

## Decision

1. **PostgreSQL is the one production database Core supports.** A contract stays in a
   provider-neutral package and its PostgreSQL implementation goes to
   `Nordstein.Core.<Area>.Postgres` (ADR 0007 decision 1). What changes: a contract no longer has
   to be implementable on any relational database. It may promise what only PostgreSQL features
   deliver, such as a number allocated without a gap inside the business transaction, a lock held
   across nodes, a partitioned table or a queue read with `SKIP LOCKED`.
   `Nordstein.Core.Storage.Postgres` is built: provider set-up, a migration runner that one node
   runs at a time, locks across nodes, sequences and partition helpers. A contract whose
   production behaviour needs PostgreSQL ships an implementation for tests, so a product's unit
   tests need no container; the PostgreSQL implementation itself is tested on a real PostgreSQL
   (ADR 0007 decision 6).
2. **One database per tenant; companies and sites inside it. One deployment serving several
   tenants stays possible.** A tenant is one organisation that licenses a product and owns its
   data. A tenant's data lives in a database of its own, under a master key ring of its own.
   Today one installation serves one tenant. Multi-tenancy, if a product needs it, takes this
   shape: one deployment, several tenants, a database per tenant, chosen per request. To keep
   that path open, everything that belongs to one tenant (the database connection, the key
   ring, the licence, caches, stored settings) is reached through a tenant scope, and no new
   Core service assumes that its process serves a single tenant. The services that assume it
   today (the master key ring, the licence service, the entity cache) are brought under the
   rule before a deployment serves a second tenant. Core builds no shared-database
   multi-tenancy: no tenant key on a row, no tenant query filter. Inside a tenant's database
   the organisation structure (companies, sites, departments) is data. A record that belongs to
   a company carries the company's id, and that id scopes permissions, number ranges and
   settings. Company scope is opt-in per entity, as archiving is: a user or shared master data
   belongs to no company.
3. **No Core service may assume it is the only process.** Every service is correct with several
   application nodes and separate worker processes on one database, whether or not an
   installation runs more than one. A service that keeps state in the process says in its docs
   page what that means across nodes. The four services named in the context are brought under
   this rule: each either works across nodes or, where it is per process by nature (a stream to
   one node's connected clients), says so and names what to use across nodes instead.
4. **A product is a modular monolith, and Core defines what a business module is.** One
   deployable, one database, and one transaction may span modules. A business module declares in
   one place what it brings: its entities and storage model, migrations, permissions, settings,
   licence feature, jobs and number ranges. Core composes any number of modules, so storage
   discovery covers many assemblies. A module uses another module through that module's public
   contracts and through record ids, never through its stored entities or its tables. Each Core
   package reads its own part of the declaration, so `Nordstein.Core.Domain` learns nothing of
   permissions and the dependency flow of [`../architecture.md`](../architecture.md) stands.
5. **Every entity carries authorship, a row version and a time-ordered id.**
   - `CreatedBy` and `UpdatedBy` hold the id of the actor. The repository stamps them in the
     write, from an actor seam in `Nordstein.Core.Common`; a caller cannot set them. Work without
     a person runs as a fixed system actor, and that is the default: a product without users
     implements nothing.
   - A `long` row version, raised by one on every write, replaces `UpdatedAt` as the
     optimistic-concurrency token. `UpdatedAt` stays, as information.
   - A new id is a UUID version 7 (`Guid.CreateVersion7`) taken from the entity's clock. Ids
     already stored stay valid. An id is neither a secret nor a sequence number: it shows its
     creation time, and two ids of one millisecond have no defined order.
6. **Users, sessions, API keys, roles, permissions, the organisation structure and the audit trail
   are Core territory.** They arrive as new packages above the kernel (`Identity`, `Organization`,
   `Authorization`, `Audit`). The primitives in `Nordstein.Core.Common.Security` keep their rule:
   they hold no entity and touch no storage. ASP.NET Core is allowed in opt-in packages named
   `Nordstein.Core.<Area>.AspNetCore`: it counts as a provider under ADR 0007 decision 1, and the
   shared-framework reference is the package's one provider dependency. An opt-in package may
   reference another opt-in package of the same provider; a provider-neutral package still
   references none. The One Rule is untouched: Core holds roles and permissions as a mechanism
   and defines no concrete role and no business permission.
7. **The audit trail, electronic signatures and released records are designed for the strictest
   rules a product may meet**: the rules for electronic records and signatures (FDA 21 CFR Part
   11, EU GMP Annex 11) and for bookkeeping records (GoBD, BAO). For the design that means: an
   audit entry is written in the transaction of the change, is append-only and tamper-evident,
   and holds actor, time, old value, new value and, where the product asks for one, a reason; a
   signature is bound to one row version of one record, carries its meaning and needs a fresh
   proof of identity; a released record cannot be changed; retention is set per record type.
   Core supplies the mechanisms. Whether an installation complies is the matter of the product
   and its operator.
8. **A reference application in this repository is the first consumer of the new packages.** It
   is not packed, uses a neutral subject (`CLAUDE.md`, The One Rule), runs on PostgreSQL and uses
   every new package end to end. It is the consumer that the Standard of Care asks for before a
   type becomes public. Core stays at `0.x`, where a contract may still break, until the first
   business module of a real product runs on it; from then on that product is the judge and the
   reference application stays as the test bed.
9. **Core is built for several languages and currencies.** No text meant for an end user is a
   literal in Core: Core returns a code and its arguments, and the text comes from a catalogue,
   German and English first. Messages for developers (exceptions, logs) stay English. A monetary
   amount always carries its currency, and a quantity its unit.

## What the decisions leave open

Each is settled by the change that implements it, in a decision record that names this one.

- Decision 1: whether `Nordstein.Core.Storage.Postgres` takes the Npgsql EF Core provider as its
  one provider dependency, judged against [`../dependencies.md`](../dependencies.md).
- Decision 2: the shape of the tenant scope, and how a request or a job selects it. Until a
  deployment serves a second tenant there is exactly one.
- Decision 4: one `DbContext` for the product or one per module; whether a reference across
  modules is backed by a database foreign key; the shape of the declaration.
- Decision 5: how an entity that is not stored yet presents its authorship; the id of the system
  actor.
- Decision 6: the permission model (scopes, rules on single records, duties one person may not
  hold together).
- Decision 9: Core's validation helpers return English sentences today
  (`Validation.NotNull` and its siblings); they get codes with the localisation package.

## Alternatives considered

- **Core stays a small kernel; each product builds its platform.** The state before this record.
  Rejected: sign-in, permissions and audit would exist once per product, and a fix would land in
  one copy.
- **Shared-database multi-tenancy.** One database for several tenants, a tenant key on every
  row. Rejected: a tenant filter on every query is the largest leak risk a platform can carry,
  and it must be built into every table from the first day. A database per tenant isolates by
  construction and gives backup, restore, retention and key custody per tenant for free.
  Serving several tenants from one deployment stays possible through decision 2.
- **One installation per tenant, with no path to multi-tenancy.** The first form of decision 2.
  Changed the same day: the owner wants multi-tenancy kept possible and chose a database per
  tenant for it. The rule that keeps it open costs little while no new service exists.
- **Every contract implementable on any relational database.** Rejected: gapless numbering, a
  partitioned audit trail, locks across nodes and a job queue each need database features; written
  neutrally, each is weaker or written twice.
- **A service per business module.** Rejected: a posting that spans modules needs one
  transaction, and a small team pays more for the distribution than it gets back.
- **Authorship as an opt-in interface, like `IArchivable`.** Rejected: a module that forgets it
  has records without an author, and decision 7 needs the author everywhere. The cost is two
  `uuid` columns.
- **PostgreSQL's `xmin` as the row version.** Rejected: it is provider-specific, absent from the
  in-memory provider, does not survive dump and restore, and is not a number a signature can name.
- **Build the platform inside the first product and extract it later.** Rejected: extraction is
  the costly path ADR 0001 exists for. Code that already works in a product is ported under ADR
  0001; it is not designed again.

## Consequences

- **Announced contract changes, none of them released.** The entity base gains `CreatedBy`,
  `UpdatedBy` and the row version; `UpdatedAt` stops being the concurrency token and
  `ConcurrencyTokenExtensions` goes; `StorageFoundationModule<TContext>` accepts many
  assemblies. A consumer takes them when it moves its Core pin, with one additive migration: the
  new columns, filled with the system actor and version 1.
- **Rules changed with this record:** [`../security.md`](../security.md) scopes its rule to
  `Nordstein.Core.Common.Security`; `CLAUDE.md` (Hard Rules) and
  [`../dependencies.md`](../dependencies.md) item 2 allow ASP.NET Core in an opt-in package;
  [`../architecture.md`](../architecture.md) points here.
- **Core grows well beyond its eleven packages over the phases of #106.** A product still
  restores only what it references: every new package is opt-in by reference.
- **More tests need PostgreSQL.** They follow the policy of [`../testing.md`](../testing.md):
  inconclusive without a container runtime, required in CI.
- **This record changes no code.** Each decision is implemented by its own change, with its own
  tests and docs.
