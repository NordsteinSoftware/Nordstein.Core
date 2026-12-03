# Nordstein.Core.Domain

Reusable domain foundations for Nordstein applications.

- Domain object and entity contracts; every entity carries a time-ordered id, its timestamps, a row
  version (the optimistic-concurrency token) and the ids of its creator and last writer
- Repository, archive, and transaction contracts
- Domain entity and test-data generator base classes
- Paging records, the opaque keyset cursor codec (`OpaqueCursor`) and persistence exceptions
- In-process entity change notifications
- Autofac discovery for entities and generators in consuming assemblies

Register a product's domain assembly explicitly:

```csharp
builder.RegisterModule(new Nordstein.Core.Domain.Module(typeof(Product.Domain.Module).Assembly));
```

A business module brings its domain assemblies in its declaration instead (`module.UseDomain(...)`) —
see [`docs/modules.md`](../docs/modules.md).

Core never scans all loaded assemblies and never assumes product types live beside the Core module.
