namespace Nordstein.Core.Storage;

/// <summary>
/// The database behind the product's context as a whole, for the host: it brings the schema to
/// the version this build was compiled with and says whether the database answers.
/// </summary>
/// <remarks>
/// <para>
/// Registered by <see cref="StorageFoundationModule{TContext}"/>. Every call works on a context
/// of its own and disposes it, so a host resolves the service at startup, outside every unit of
/// work. Resolved in a tenant scope it is that tenant's database; resolved from the container it
/// is the database the container's options name.
/// </para>
/// <para>
/// Thread safety: safe for concurrent calls.
/// </para>
/// </remarks>
public interface IStorageDatabase
{
    /// <summary>
    /// Brings the schema of the database to the version this build was compiled with.
    /// Applies every migration that is not applied yet; a second call changes nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// On a relational provider the migrations of the context's migrations assembly are applied,
    /// and a database that does not exist is created first. Several nodes of a product may call
    /// this at once: on PostgreSQL one of them migrates while the others wait and then find
    /// nothing left to apply. A model that differs from what the migrations build is refused by
    /// EF Core before anything is applied.
    /// </para>
    /// <para>
    /// On a provider that has no migrations (the in-memory provider of tests) the schema is
    /// created from the model.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="InvalidOperationException">
    /// The provider is relational and the model has tables a migration creates (a view, and a
    /// table the model excludes from migrations, are not among them), but no migration of the
    /// context was found: nothing would create them.
    /// </exception>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    Task MigrateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Says whether the database answers.
    /// A database that cannot be reached, or does not exist, is reported and not thrown.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// <see langword="true"/> when a connection to the database can be opened; always
    /// <see langword="true"/> on a provider without a server (the in-memory provider of tests).
    /// </returns>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    Task<bool> CanConnectAsync(CancellationToken cancellationToken = default);
}
