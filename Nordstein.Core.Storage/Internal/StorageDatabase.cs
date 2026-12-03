using Autofac.Features.OwnedInstances;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Nordstein.Core.Storage.Internal;

/// <inheritdoc />
internal sealed class StorageDatabase<TContext> : IStorageDatabase
    where TContext : DbContext
{
    private readonly Func<Owned<TContext>> contexts;

    public StorageDatabase(Func<Owned<TContext>> contexts)
    {
        this.contexts = contexts;
    }

    /// <inheritdoc />
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using Owned<TContext> owned = contexts();
        TContext context = owned.Value;
        if (!context.Database.IsRelational())
        {
            await context.Database.EnsureCreatedAsync(cancellationToken);
            return;
        }

        // Without a migration EF Core creates its history table and nothing else, and the first
        // query fails on a missing table. The usual cause is a migrations assembly that is not
        // the one the options name. A view, and a table the model excludes from migrations, are
        // created by another party and need none; whether a table is excluded is known to the
        // design-time model only.
        if (!context.Database.GetMigrations().Any() && HasTablesToCreate(context))
        {
            throw new InvalidOperationException(
                $"No migration of {typeof(TContext).Name} was found, so nothing would create the tables of its " +
                "model. Add the first migration, or name the assembly that holds the migrations in the options " +
                "of the provider (MigrationsAssembly).");
        }

        await context.Database.MigrateAsync(cancellationToken);
    }

    private static bool HasTablesToCreate(TContext context)
        => context.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables
            .Any(table => !table.IsExcludedFromMigrations);

    /// <inheritdoc />
    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken = default)
    {
        await using Owned<TContext> owned = contexts();
        return await owned.Value.Database.CanConnectAsync(cancellationToken);
    }
}
