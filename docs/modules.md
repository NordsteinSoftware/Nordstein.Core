# Business modules

`Nordstein.Core.Common.Modules` defines what a business module is: a self-contained part of a product
(its entities, its storage model, its services) that the rest of the product uses through its public
contracts and through record ids only. Decision records:
[ADR 0008](adr/0008-core-as-the-platform-for-large-business-applications.md) decision 4 and
[ADR 0011](adr/0011-business-modules.md).

A product without business modules ignores this page: `Nordstein.Core.Domain.Module` and
`StorageFoundationModule<TContext>` with an assembly work as before.

## The one rule this area lives by

A module reaches into another module through that module's contracts and through ids. Never through its
stored entities, never through its tables. Core enforces the storage half of the rule when the model is
built; the code half is the module's project references.

## Declaring a module

One class per module, derived from `BusinessModule`. The constructor names the module, `Declare` says
what it brings:

```csharp
public sealed class StockModule : BusinessModule
{
    public StockModule() : base("stock", "parties") { }   // key, then the keys it depends on

    protected override void Declare(IBusinessModuleBuilder module)
    {
        module
            .UseDomain(typeof(IStockItem).Assembly)          // Nordstein.Core.Domain
            .UseStorage(typeof(StockItemEntity).Assembly);   // Nordstein.Core.Storage

        // The module's own services:
        module.ContainerBuilder.RegisterType<StockLevels>().As<IStockLevels>();
    }
}
```

The product registers each module once, and the storage foundation once:

```csharp
builder.RegisterModule(new StorageFoundationModule<ProductDbContext>());   // no assembly: modules bring them
builder.RegisterModule(new PartiesModule());
builder.RegisterModule(new StockModule());
```

Register a business module on the builder of the container. Declared in the callback of a child scope it
is refused when that scope is begun.

## The key

`BusinessModuleDescriptor` holds the key and the keys the module depends on. The key is permanent: it
names the module's database schema and will prefix what the module declares later.

- 1 to 32 characters: lower-case ASCII letters, digits and single underscores; starts with a letter, does
  not end with an underscore.
- `public`, `information_schema` and keys that start with `pg_` are refused.
- Avoid a word SQL reserves (`order`, `user`, `group`): it works, because every statement Core and EF Core
  write quotes the name, but SQL written by hand has to quote it too. Prefer the plural (`orders`).
- An invalid key throws `ArgumentException` when the module is constructed.

## The catalogue

`IBusinessModuleCatalog` (one for the process, immutable) lists the declared modules, each after the
modules it depends on; ties follow the ordinal order of the keys. It is empty for a product without
modules. Building the container throws `InvalidOperationException`, naming the keys, when

- a key is declared twice,
- a module depends on a key nobody declares,
- modules depend on each other in a cycle.

`DependsOn` states which modules a module uses. It orders the catalogue; it does not register the other
module.

## The parts of a declaration

Each Core package adds the part it understands as an extension method on `IBusinessModuleBuilder`, so no
package learns of the parts of another.

| Part | Package | What it does |
|------|---------|--------------|
| `UseDomain(assemblies)` | Domain | Discovers the module's entities, domain objects, factory delegates and generators ([`domain.md`](domain.md)). A domain interface implemented in two modules is refused. |
| `UseStorage(assembly, additionalEntities)` | Storage | Discovers the module's stored entities with their configurations, repositories and caches ([`storage.md`](storage.md)), and puts them under the two storage rules below. |

Permissions, settings, the licence feature, jobs and number ranges follow with their packages.

## One context, and two rules for the model

One context per product holds the model of every module, so one transaction spans modules. The product
owns the context, its options and the migrations. When the model is built:

1. **A module's tables and views live in the schema named by its key.** Leave the schema out of the
   mapping (`builder.ToTable("Items")`). A mapping that names another schema is refused. SQL written by
   hand names the schema (`stock."Items"`), and so does a migration that creates a sequence or a function.
2. **No foreign key crosses the boundary of a module.** Inside a module, relate as you like. A record of
   another module, or of the product outside every module, is held as its id: a `Guid` property, no
   navigation, no `HasOne`. A model that breaks this is refused with a message that names both types.

What belongs to a module: a type one of its types owns, wherever the owned type is declared (it is stored
with its owner); a stored entity its `UseStorage` found; any mapped type declared in its storage assembly;
a type derived from one of its types; the join table of a relation between two of its types. A type that
derives from a type of another module is refused like a foreign key. A stored entity declared by two
modules, or by a module and by the product's own `StorageFoundationModule` assembly, is refused when the
container is configured.

Because nothing in the database keeps an id of another module valid, a record that others refer to is
archived, not deleted ([`domain.md`](domain.md#soft-delete-archiving)).

## Review focus (Standard of Care #3)

For a module, the adversarial pass hunts for: a join or a raw SQL statement that reads another module's
table; a contract that hands out a stored entity instead of a domain interface or an id; a key chosen for
today's wording (it can never change); a hard delete of a record other modules hold by id; and a
dependency that is used but not named in `DependsOn`.
