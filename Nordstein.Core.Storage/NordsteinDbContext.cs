using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Nordstein.Core.Storage.Internal;

namespace Nordstein.Core.Storage;

/// <summary>
/// Reusable EF Core context base for Nordstein products. It owns the two behaviours every product
/// context shares — applying the discovered <see cref="IModelConfiguration"/> slices and enforcing
/// the <see cref="Entity.RowVersion"/> optimistic-concurrency-token convention — while each product
/// derives a concrete context that carries its own identity (for <c>DbContextOptions&lt;TContext&gt;</c>
/// and its migrations assembly) and its provider wiring.
/// </summary>
/// <remarks>
/// A product context is expected to look like:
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
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        // Tests construct multiple contexts with independent service providers.
        optionsBuilder.ConfigureWarnings(config => config.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
    }
}
