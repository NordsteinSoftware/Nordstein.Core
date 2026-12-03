using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Storage.Postgres.Internal;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Nordstein.Core.Storage.Postgres;

/// <summary>
/// Gives the product's context its PostgreSQL provider: registers the
/// <see cref="DbContextOptions{TContext}"/> that <see cref="StorageFoundationModule{TContext}"/>
/// reads, built on one connection pool per tenant.
/// </summary>
/// <remarks>
/// <para>
/// The product registers this module beside the storage foundation, and a
/// <see cref="PostgresStorageOptions"/> with the connection string:
/// </para>
/// <code>
/// builder.RegisterModule(new StorageFoundationModule&lt;StorageDbContext&gt;(typeof(Module).Assembly));
/// builder.RegisterModule(new PostgresStorageModule&lt;StorageDbContext&gt;());
/// builder.RegisterInstance(new PostgresStorageOptions { ConnectionString = connectionString });
/// </code>
/// <para>
/// The pool and the options are shared per tenant (<c>InstancePerTenant</c>): one for the
/// container where no tenant scope is begun, one per tenant scope otherwise, built from the
/// <see cref="PostgresStorageOptions"/> that scope registered and disposed with it, which closes
/// the pool's connections. A deployment of several tenants registers the options in each tenant
/// scope and not on the container. Building the pool opens no connection.
/// </para>
/// <para>
/// Where the container has an <see cref="ILoggerFactory"/>, the driver and EF Core log to it.
/// Values of parameters are not logged unless the product switches that on itself.
/// </para>
/// <para>
/// The three callbacks are applied after Core's own set-up, each time a pool and its options are
/// built, so they must be safe to call more than once and from any thread. Do not enable a
/// retrying execution strategy in them: the transaction seam begins its own transactions, which
/// such a strategy refuses.
/// </para>
/// </remarks>
/// <typeparam name="TContext">The product's concrete context.</typeparam>
public sealed class PostgresStorageModule<TContext> : Autofac.Module
    where TContext : NordsteinDbContext
{
    /// <summary>
    /// Changes the connection pool before it is built, for what the connection string cannot say:
    /// a type mapping, a plugin of the driver, a provider of passwords.
    /// </summary>
    public Action<NpgsqlDataSourceBuilder>? ConfigureDataSource { get; init; }

    /// <summary>
    /// Changes the provider's options: the migrations assembly where it is not the assembly of
    /// <typeparamref name="TContext"/>, the table of the migration history, the command time-out.
    /// </summary>
    public Action<NpgsqlDbContextOptionsBuilder>? ConfigureProvider { get; init; }

    /// <summary>
    /// Changes the context's options after the provider is set: an interceptor, the request
    /// timings (<c>AddRequestTimings</c>).
    /// </summary>
    public Action<DbContextOptionsBuilder<TContext>>? ConfigureContext { get; init; }

    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        base.Load(builder);

        // Keyed by this module's own type: the pool is found by nothing but the registration
        // below, and a product's own NpgsqlDataSource for another database is left alone.
        Type poolKey = typeof(PostgresStorageModule<TContext>);
        builder.Register(context => PostgresDataSourceFactory.Create(
                context.ResolveOptional<PostgresStorageOptions>(),
                context.ResolveOptional<ILoggerFactory>(),
                ConfigureDataSource))
            .Keyed<NpgsqlDataSource>(poolKey)
            .InstancePerTenant();

        builder.Register(context =>
            {
                var options = new DbContextOptionsBuilder<TContext>();
                options.UseNpgsql(
                    context.ResolveKeyed<NpgsqlDataSource>(poolKey),
                    provider => ConfigureProvider?.Invoke(provider));
                if (context.ResolveOptional<ILoggerFactory>() is { } loggers)
                {
                    options.UseLoggerFactory(loggers);
                }

                ConfigureContext?.Invoke(options);
                return options.Options;
            })
            .As<DbContextOptions<TContext>>()
            .InstancePerTenant();
    }
}
