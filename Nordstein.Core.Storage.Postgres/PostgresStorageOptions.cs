namespace Nordstein.Core.Storage.Postgres;

/// <summary>
/// Names the PostgreSQL database of a product, or of one tenant of it.
/// Read by <see cref="PostgresStorageModule{TContext}"/> when it builds the connection pool.
/// </summary>
/// <remarks>
/// A product for one tenant registers one instance on the container. A deployment of several
/// tenants registers one in each tenant scope and none on the container. The record prints no
/// connection string: <see cref="ToString"/> leaves it out, so an options object that reaches a
/// log line gives away no password.
/// </remarks>
public sealed record PostgresStorageOptions
{
    /// <summary>
    /// The Npgsql connection string of the database: host, database, user and what else the
    /// driver reads from it. It may hold a password and is never printed or logged by Core.
    /// </summary>
    public required string ConnectionString { get; init; }

    /// <summary>
    /// Returns the name of the record and no value of it.
    /// The connection string may hold a password.
    /// </summary>
    /// <returns>A text without the connection string.</returns>
    public override string ToString()
        => $"{nameof(PostgresStorageOptions)} {{ {nameof(ConnectionString)} = (not shown) }}";
}
