using Microsoft.Extensions.Logging;
using Npgsql;

namespace Nordstein.Core.Storage.Postgres.Internal;

/// <summary>
/// Builds the connection pool of one database from the options a product registered.
/// </summary>
internal static class PostgresDataSourceFactory
{
    /// <summary>
    /// Builds the pool. Opens no connection: a database that does not answer is found by the
    /// first statement, or by <c>IStorageDatabase.CanConnectAsync</c>.
    /// </summary>
    /// <param name="options">The registered options, or null where none are registered.</param>
    /// <param name="loggers">The container's logger factory, or null where it has none.</param>
    /// <param name="configure">The product's changes to the pool, applied last.</param>
    /// <exception cref="InvalidOperationException">
    /// No options are registered, or they name no connection string.
    /// </exception>
    /// <exception cref="ArgumentException">The driver cannot read the connection string.</exception>
    public static NpgsqlDataSource Create(
        PostgresStorageOptions? options,
        ILoggerFactory? loggers,
        Action<NpgsqlDataSourceBuilder>? configure)
    {
        if (options is null)
        {
            throw new InvalidOperationException(
                $"No {nameof(PostgresStorageOptions)} is registered here. Register the options of the database " +
                "on the container, or, in a deployment of several tenants, in each tenant scope: outside every " +
                "tenant scope there is no database then.");
        }

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            throw new InvalidOperationException(
                $"The registered {nameof(PostgresStorageOptions)} name no connection string.");
        }

        var builder = new NpgsqlDataSourceBuilder(options.ConnectionString);
        if (loggers is not null)
        {
            builder.UseLoggerFactory(loggers);
        }

        configure?.Invoke(builder);
        return builder.Build();
    }
}
