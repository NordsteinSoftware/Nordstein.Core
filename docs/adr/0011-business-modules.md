# ADR 0011: A business module is one declaration; one context holds every module's model

- Status: accepted with the change that implements it (the owner accepted ADR 0008 decision 4 on
  2026-12-02 and left its design to this record)
- Date: 2026-12-02
- Issue: [#106](https://github.com/NordsteinSoftware/Nordstein.Core/issues/106) (Phase 0, the
  business module declaration and storage discovery over many assemblies)
- Settles: [ADR 0008](0008-core-as-the-platform-for-large-business-applications.md) decision 4,
  its three open questions (one context for the product or one per module; whether a reference
  across modules is backed by a foreign key; the shape of the declaration)

## Context

ADR 0008 decision 4 makes a product a modular monolith: one deployable, one database, one
transaction that may span modules, and any number of business modules that use each other
through public contracts and record ids only. It asks Core to define what a module is and to
let each Core package read its own part of a module's declaration.

Core had no such thing. A product handed one domain assembly to `Nordstein.Core.Domain.Module`
and one storage assembly to `StorageFoundationModule<TContext>`. Registering the storage
foundation once per assembly registered the context and the transaction seam again each time,
and nothing said which table belonged to which part of the product, so nothing could keep one
part from joining its tables to another's.

## Decision

1. **A business module is declared by one class that derives from
   `Nordstein.Core.Common.Modules.BusinessModule`**, an Autofac module. Its constructor names the
   module: a key and the keys of the modules it depends on. Its `Declare` method says what the
   module brings. A product registers each of its modules once on the builder of its container.
2. **The key is permanent.** 1 to 32 characters: lower-case ASCII letters, digits and single
   underscores, starting with a letter and not ending with an underscore. It names the module's
   database schema (decision 6) and will prefix what the module declares later (permissions,
   number ranges). `public`, `information_schema` and keys that start with `pg_` are refused,
   because PostgreSQL keeps those names.
3. **Each Core package adds its part of a declaration as an extension method** on
   `IBusinessModuleBuilder`, which carries the module's descriptor and the container's builder.
   `Nordstein.Core.Domain` adds `UseDomain`, `Nordstein.Core.Storage` adds `UseStorage`.
   `Nordstein.Core.Common` knows the declaration and none of its parts, so the dependency flow
   of [`../architecture.md`](../architecture.md) stands.
4. **`IBusinessModuleCatalog` lists the declared modules**, each after the modules it depends
   on, one for the process and empty for a product without modules. Building the container
   fails when a key is declared twice, when a module depends on a key nobody declares, and when
   modules depend on each other in a cycle. A product with a wrong set of modules does not
   start. A module declared in the configuration of a child scope is refused when that scope is
   begun: the catalogue is one for the process.
5. **One context per product holds the model of every module.** A module declares its storage
   assembly with `UseStorage`; the product registers the storage foundation once
   (`StorageFoundationModule<TContext>`, now also without an assembly). One context means one
   connection and one transaction for a change that spans modules, which is what decision 4 of
   ADR 0008 promises, and it is what every repository and the transaction seam are built on.
   Registering the foundation for a second context type in one container is refused.
6. **A module's tables and views live in the schema named by its key.** The model is corrected
   when it is built: a mapping leaves the schema out, and a mapping that names another schema is
   refused. Two modules can both have a table `Items`, the database shows who owns a table, and
   a module's tables can be granted, sized and moved as a group.
7. **No foreign key crosses the boundary of a module.** A foreign key joins two types of one
   module, or two types outside every module. A model with any other foreign key is refused when
   it is built. A record of another module is referred to by its id, without a foreign key and
   without a navigation, as authorship is (ADR 0009 decision 3). What keeps such a reference
   valid is the owning module's contract: a record others refer to is archived, not deleted.
8. **What belongs to a module:** a type that one of its types owns, wherever the owned type is
   declared, because it is stored with its owner; a stored entity the module's declaration
   found; a mapped type declared in the module's storage assembly; a type derived from one of
   those; and the join table of a relation between two types of the module. A type that derives
   from a type of another module is refused like a foreign key. A stored entity is declared by
   exactly one owner, a module or the product outside every module; a second owner is refused
   when the container is configured.
9. **The product owns the migrations**, in one migrations assembly with one history, because the
   model is the union of the modules it is composed of. Decisions 6 and 7 keep the other way
   open: with a schema per module and no foreign key between modules, a module's tables can get
   a migration history of their own later without a change to the tables.
10. **A product without business modules changes nothing.** `Nordstein.Core.Domain.Module` and
    `StorageFoundationModule<TContext>` with an assembly work as before; such a product's tables
    belong to no module, keep their schema and may join each other.

## What this record leaves open

- The other parts of a declaration: permissions, settings, the licence feature, jobs and number
  ranges (ADR 0008 decision 4). Each arrives with its package as one more extension method.
- A version on the module, and what a module does when the product starts (seed data, checks).
- Switching a declared module off for an installation or a tenant. The catalogue lists what is
  compiled in; whether a tenant may use a module is the licence's question.
- A check that a module's assemblies reference another module's contracts only. Assembly
  references are compiled, so the check belongs in a test helper of `Nordstein.Core.Testing`.
- Objects a migration creates by hand (a sequence, a function, an index by SQL). Core places
  tables and views; a migration names the module's schema for the rest itself.
- How the migration runner of `Nordstein.Core.Storage.Postgres` orders work across modules.

## Alternatives considered

- **One context per module.** Each module would own its model, its migrations and its history.
  Rejected: the storage foundation, the transaction seam and every repository are built on one
  ambient context. A change that spans modules would need several contexts on one connection
  and one transaction, and every product would pay for that from the first module on.
  Decision 9 says how the benefit that matters, migrations per module, stays reachable.
- **Foreign keys across modules.** The database would refuse an order for a customer that does
  not exist. Rejected: it ties one module's tables to another's, which ADR 0008 decision 4
  rules out; a module could not be changed, moved or tested without the other's tables; and a
  hard delete across modules would be decided by a constraint, not by the owning module.
- **Table name prefixes instead of schemas.** Rejected: a prefix is a naming habit the database
  does not know. A schema is an object with rights of its own.
- **Leave the schema to each mapping and only check it.** Rejected: every mapping of every
  module would repeat the key, and the check would find the one that forgot.
- **A descriptor with a property for every part** (entities, permissions, jobs, ranges).
  Rejected: the type would live in `Nordstein.Core.Common` and know every later package.
- **An attribute on the assembly.** Rejected: a declaration that registers services needs code,
  and an Autofac module is where every other package already puts it.
- **Modules loaded from a folder at run time.** Rejected: assemblies an operator drops in need
  signing, isolation and a compatibility contract. The modules of a product are compiled in.
- **Free-form keys.** Rejected: the key becomes a schema name and a prefix; one plain lower-case
  form serves every such use.
- **Refuse every word SQL reserves as a key** (`order`, `user`). Rejected: the list belongs to
  the database and grows with its versions, and every statement Core and EF Core write quotes
  the name. [`../modules.md`](../modules.md) advises against such a key.

## Consequences

- **New public surface.** In `Nordstein.Core.Common.Modules`: `BusinessModule`,
  `BusinessModuleDescriptor`, `IBusinessModuleBuilder`, `IBusinessModuleCatalog`. In
  `Nordstein.Core.Domain`: `BusinessModuleDomainExtensions.UseDomain`. In
  `Nordstein.Core.Storage`: `BusinessModuleStorageExtensions.UseStorage` and the constructor
  `StorageFoundationModule<TContext>()`.
- **Three behaviour changes in the storage foundation and the domain module**, none of which a
  product on Core meets today:
  - Registering `StorageFoundationModule<TContext>` twice in one container registers the context,
    the transaction seam and each stored entity once. Before, every registration was repeated.
    The same holds in the configuration of a child scope of a container that has the foundation:
    the scope adds only what the container lacks.
  - What the configuration of one child scope registers, of the storage foundation or of
    `Nordstein.Core.Domain.Module`, no longer counts for a sibling scope. Before, a second scope
    that registered the same assembly got nothing when the container had the module too.
  - Registering it for two context types in one container throws. Before, the later context
    silently served every repository.
- **A product that moves to modules moves its tables.** A table that joins a module gets the
  module's schema, which is one migration that moves it (`ALTER TABLE ... SET SCHEMA`), and
  SQL the product wrote by hand names the schema from then on.
- **Reference data another module needs is read through that module's contract**, not joined in
  SQL. List queries that span modules are a topic of the list query item of #106.
- **Docs:** [`../modules.md`](../modules.md) is new; [`../architecture.md`](../architecture.md),
  [`../domain.md`](../domain.md) and [`../storage.md`](../storage.md) name the declaration;
  [`../tenancy.md`](../tenancy.md) says what a scope's configuration may register.
