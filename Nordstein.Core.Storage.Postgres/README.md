# Nordstein.Core.Storage.Postgres

The PostgreSQL set-up of `Nordstein.Core.Storage`: one Autofac module that gives the product's
context its Npgsql provider and one connection pool per tenant.

```csharp
builder.RegisterModule(new StorageFoundationModule<StorageDbContext>(typeof(Module).Assembly));
builder.RegisterModule(new PostgresStorageModule<StorageDbContext>());
builder.RegisterInstance(new PostgresStorageOptions { ConnectionString = connectionString });

// At startup, on every node:
await container.Resolve<IStorageDatabase>().MigrateAsync(cancellationToken);
```

- Opt-in: no other Core package references it. It is the one Core package that references the
  Npgsql EF Core provider, so a product's domain and application rings never see the provider.
- One pool per tenant: a deployment of several tenants registers a `PostgresStorageOptions` in
  each tenant scope, and each tenant gets its pool on its database, closed with the scope.
- `PostgresStorageOptions` prints no connection string.
- The container's `ILoggerFactory`, where it has one, receives the driver's and EF Core's log.
- Three callbacks (`ConfigureDataSource`, `ConfigureProvider`, `ConfigureContext`) for what the
  connection string cannot say.

See [`docs/storage.md`](../docs/storage.md#postgresql-nordsteincorestoragepostgres).
