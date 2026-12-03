using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Nordstein.Core.Domain.Exceptions;
using Nordstein.Core.Storage.Internal;

namespace Nordstein.Core.Storage;

/// <summary>
/// Reusable EF Core context base for Nordstein products. It owns the behaviours every product
/// context shares — applying the discovered <see cref="IModelConfiguration"/> slices, enforcing
/// the <see cref="Entity.RowVersion"/> optimistic-concurrency-token convention, storing timestamps
/// at the precision of the database and reporting a unique violation as
/// <see cref="EntityAlreadyExistsException"/> — while each product derives a
/// concrete context that carries its own identity (for <c>DbContextOptions&lt;TContext&gt;</c>
/// and its migrations assembly) and its provider wiring.
/// </summary>
/// <remarks>
/// <para>
/// A save the database refuses on a unique index or constraint (SQLSTATE 23505, read from
/// <see cref="DbException.SqlState"/>) leaves <c>SaveChanges</c> and <c>SaveChangesAsync</c> as
/// <see cref="EntityAlreadyExistsException"/> with the provider's <see cref="DbUpdateException"/>
/// as its inner exception, so no caller sees a provider exception for the commonest write
/// conflict. Every other failure of a save, a lost update included, passes through unchanged. A
/// statement that does not go through a save (<c>ExecuteUpdateAsync</c>, SQL) is not translated.
/// </para>
/// <para>
/// A save stores every <see cref="DateTimeOffset"/> it writes at microsecond precision, the
/// precision of a PostgreSQL <c>timestamptz</c>, and writes the stored value back into the saved
/// instance: the ticks below one microsecond are dropped (truncated, never rounded), the offset
/// is kept. What a caller holds after a save is therefore the instant a later read returns, on
/// every provider. Written are all values of an added row and the changed values of a changed
/// row; a value the save does not write (an unchanged property, the key of a row that is not
/// new) is not touched. A property the model converts itself is left as it is, and so are the
/// properties of a complex type and a value a statement outside a save writes.
/// </para>
/// <para>
/// A product context is expected to look like:
/// </para>
/// <code>
/// internal sealed class StorageDbContext : NordsteinDbContext
/// {
///     public StorageDbContext(IEnumerable&lt;IModelConfiguration&gt; configurations,
///         DbContextOptions&lt;StorageDbContext&gt; options) : base(configurations, options) { }
/// }
/// </code>
/// </remarks>
public abstract class NordsteinDbContext : DbContext
{
    private const string UniqueViolation = "23505";

    private readonly IReadOnlyCollection<IModelConfiguration> configurations;

    protected NordsteinDbContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions options)
        : base(options)
    {
        this.configurations = configurations.ToArray();
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        foreach (IModelConfiguration configuration in configurations.Where(candidate => candidate is not IModelPolicy))
        {
            configuration.CreateModel(modelBuilder);
        }

        // A policy is a rule over the whole model (the boundaries of the business modules, ADR
        // 0011). It runs after every configuration, whatever the order of registration.
        foreach (IModelConfiguration policy in configurations.Where(candidate => candidate is IModelPolicy))
        {
            policy.CreateModel(modelBuilder);
        }

        // Every persisted entity derives from Entity and carries a RowVersion that the
        // repositories raise by one on each write. Marking it as a concurrency token makes EF emit
        // `UPDATE/DELETE ... WHERE RowVersion = @original` and check the affected row count, so a
        // concurrent writer that already moved the row on causes a DbUpdateConcurrencyException
        // instead of a silent lost update. This enforces optimistic concurrency at the database —
        // the in-app pre-check in AbstractRepository.UpdateCoreAsync is only a fast-fail. A counter,
        // not the UpdatedAt timestamp: two writes stamped with the same instant (a clock that
        // stands still, a coarse clock) would carry the same token (ADR 0009).
        // A keyless type (a view, a query result) is never written, so it needs no token and may
        // leave the column out.
        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(Entity).IsAssignableFrom(entityType.ClrType) || entityType.IsKeyless)
            {
                continue;
            }

            // A model that ignores the column would store rows whose version never moves: every
            // stale write would pass. Refuse the model instead.
            IMutableProperty rowVersion = entityType.FindProperty(nameof(Entity.RowVersion))
                ?? throw new InvalidOperationException(
                    $"The model of {entityType.ClrType.Name} does not map {nameof(Entity.RowVersion)}. " +
                    "It is the optimistic-concurrency token of every stored entity and cannot be ignored.");
            rowVersion.IsConcurrencyToken = true;
        }
    }

    /// <inheritdoc />
    /// <exception cref="EntityAlreadyExistsException">
    /// The database refused the save on a unique index or constraint. The exception names the
    /// domain type of the first row the refused statement carried, or the row's own type where it
    /// has no domain type.
    /// </exception>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AlignTimestamps();
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            throw new EntityAlreadyExistsException(WrittenTypeOf(exception), exception);
        }
    }

    /// <inheritdoc />
    /// <exception cref="EntityAlreadyExistsException">
    /// The database refused the save on a unique index or constraint; see
    /// <see cref="SaveChanges(bool)"/>.
    /// </exception>
    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        AlignTimestamps();
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            throw new EntityAlreadyExistsException(WrittenTypeOf(exception), exception);
        }
    }

    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        // Tests construct multiple contexts with independent service providers.
        optionsBuilder.ConfigureWarnings(config => config.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
    }

    // PostgreSQL keeps a timestamp to the microsecond; .NET counts in steps of 100 ns. Left
    // alone, the instance a caller holds after a save differs from the row by up to 900 ns, and
    // no later read returns what the write returned. Setting the value through the entry writes
    // it into the instance too. Entries() looks for changes once more than the save itself does:
    // an interceptor or a handler of the save may still change an instance afterwards, so the
    // save's own look stays on.
    // Only what the save writes is aligned. Setting an unchanged property of a changed row would
    // mark it as changed and send it: a caller that attached a stale instance and changed one
    // property would overwrite the row's other timestamps. The key of such a row is never
    // changed, so it is never touched either.
    private void AlignTimestamps()
    {
        foreach (EntityEntry entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (PropertyEntry property in entry.Properties)
            {
                // The type is asked first: reading the value of every property of every row
                // would box each of them.
                bool written = entry.State == EntityState.Added || property.IsModified;
                if (!written
                    || !IsTimestamp(property.Metadata.ClrType)
                    || property.CurrentValue is not DateTimeOffset value
                    || property.Metadata.GetTypeMapping().Converter is not null)
                {
                    continue;
                }

                long finerThanStored = value.Ticks % TimeSpan.TicksPerMicrosecond;
                if (finerThanStored != 0)
                {
                    property.CurrentValue = value.AddTicks(-finerThanStored);
                }
            }
        }
    }

    private static bool IsTimestamp(Type type)
        => type == typeof(DateTimeOffset) || type == typeof(DateTimeOffset?);

    // SQLSTATE is the SQL standard's error code and DbException.SqlState the BCL's place for it,
    // so the check names no provider. Class 23 is "integrity constraint violation", 23505 the
    // unique violation; PostgreSQL, Core's production database, reports it under that code.
    private static bool IsUniqueViolation(DbUpdateException exception)
        => exception.InnerException is DbException { SqlState: UniqueViolation };

    // The domain interface the stored row belongs to, so the message and the caller see the
    // concept, not the storage type. A row without [StoredDomainEntity] (a join row) is named by
    // its own type. A failure the provider attributed to no row at all is named by nothing.
    private static Type WrittenTypeOf(DbUpdateException exception)
    {
        Type? stored = exception.Entries.Select(entry => entry.Entity.GetType()).FirstOrDefault();
        return stored is null ? typeof(object) : stored.GetDomainEntityType() ?? stored;
    }
}
