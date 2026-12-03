using Microsoft.EntityFrameworkCore;
using Nordstein.Core.Common.Actors;
using Nordstein.Core.Common.Time;
using Nordstein.Core.Domain;
using Nordstein.Core.Domain.Events;

namespace Nordstein.Core.Storage;

/// <summary>
/// Base repository for entities that soft-delete (archive) instead of hard-deleting. Provides
/// <see cref="ArchiveAsync"/>, excludes archived rows from the list/paged queries via the
/// <see cref="FilterListQuery"/> override (so the exclusion runs in SQL and the cached snapshot
/// holds only live rows), and exposes <see cref="ArchiveRelationsAsync"/> for subclasses to clean
/// up forward-looking memberships (e.g. junction rows) in the same transaction. By-id lookups stay
/// unfiltered (inherited from <see cref="AbstractRepository{TDomainEntity,TStoredEntity}"/>) so
/// history keeps resolving.
/// </summary>
public abstract class ArchivableRepository<TDomainEntity, TStoredEntity>
    : AbstractRepository<TDomainEntity, TStoredEntity>, IArchivableRepository<TDomainEntity>
    where TDomainEntity : class, IArchivable
    where TStoredEntity : Entity, IArchivableEntity
{
    /// <summary>
    /// Initializes the archivable repository by forwarding all parameters to
    /// <see cref="AbstractRepository{TDomainEntity,TStoredEntity}"/>.
    /// </summary>
    /// <param name="mapper">Maps between domain and storage entities in both directions.</param>
    /// <param name="contextFactory">
    /// Factory that returns the <see cref="DbContext"/> appropriate for the current async flow.
    /// </param>
    /// <param name="transaction">The transaction seam used for all write operations.</param>
    /// <param name="entityEvents">Service that broadcasts entity-change events to subscribers.</param>
    /// <param name="ambient">
    /// The ambient-context holder; threads the shared EF context across nested repository calls
    /// inside a single logical transaction.
    /// </param>
    /// <param name="clock">The clock that stamps <c>UpdatedAt</c> on every write, archiving included.</param>
    /// <param name="actors">
    /// Answers who acts; stamped as <c>CreatedBy</c> and <c>UpdatedBy</c> on every write, archiving
    /// included.
    /// </param>
    /// <param name="cache">
    /// Optional scope-local entity cache. When <see langword="null"/> the repository performs no
    /// caching and always reads from the database.
    /// </param>
    protected ArchivableRepository(
        IMapper<TDomainEntity, TStoredEntity> mapper,
        Func<DbContext> contextFactory,
        ITransaction transaction,
        IEntityEventService entityEvents,
        AmbientDbContext ambient,
        IClock clock,
        IActorContext actors,
        IEntityCache<TDomainEntity>? cache = null)
        : base(mapper, contextFactory, transaction, entityEvents, ambient, clock, actors, cache)
    {
    }

    /// <summary>
    /// Whether this archivable entity may still be hard-deleted. Defaults to <c>true</c> — archiving
    /// is the *normal* path but a hard delete remains available. Config-style entities whose history
    /// would be cascade-destroyed by a hard delete override this to <c>false</c> so
    /// <see cref="ArchiveAsync"/> is the *only* delete path.
    /// </summary>
    protected virtual bool SupportsHardDelete => true;

    /// <summary>
    /// Refuses a hard delete on an archive-only entity (<see cref="SupportsHardDelete"/> is
    /// <c>false</c>), redirecting the caller to <see cref="ArchiveAsync"/>. This enforces the
    /// soft-delete contract in application code, complementing the database-level <c>Restrict</c> FK
    /// (which also catches raw SQL / bulk deletes). Otherwise hard-deletes as normal.
    /// </summary>
    public override Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default)
        => SupportsHardDelete
            ? base.RemoveAsync(id, cancellationToken)
            : throw new InvalidOperationException(
                $"{typeof(TDomainEntity).Name} is archive-only and cannot be hard-deleted; call " +
                "ArchiveAsync instead. A hard delete would cascade-remove the history that references it.");

    /// <summary>
    /// Refuses a bulk hard delete on an archive-only entity (<see cref="SupportsHardDelete"/> is
    /// <c>false</c>). This is the same soft-delete contract as <see cref="RemoveAsync"/>: the bulk
    /// path is a wider escape hatch, so leaving it open would let one call wipe exactly the history
    /// archiving protects. Otherwise clears the table as normal.
    /// </summary>
    public override Task RemoveAllAsync(CancellationToken cancellationToken = default)
        => SupportsHardDelete
            ? base.RemoveAllAsync(cancellationToken)
            : throw new InvalidOperationException(
                $"{typeof(TDomainEntity).Name} is archive-only and cannot be hard-deleted; call " +
                "ArchiveAsync per row instead. A bulk hard delete would cascade-remove the history that references it.");

    /// <inheritdoc />
    /// <remarks>
    /// Takes <see cref="LockForArchiveAsync"/> first, then reads the row, so a concurrent archive the
    /// lock waited for reads as already archived (<c>false</c>, no relation clean-up) rather than as a
    /// lost race.
    /// </remarks>
    public async Task<bool> ArchiveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        bool archived = await transaction.InvokeAsync(async () =>
        {
            DbContext context = ambient.RequireContext();
            await LockForArchiveAsync(context, id, cancellationToken);
            TStoredEntity? existing = await ReadAfterLockAsync(context, id, cancellationToken);
            if (existing is null)
            {
                return false;
            }

            // Already archived: report no state transition (false), so a repeated delete is a true
            // no-op — callers return 404 and skip auditing rather than recording a phantom deletion.
            if (existing.IsArchived)
            {
                return false;
            }

            await ArchiveRelationsAsync(context, id, cancellationToken);

            TStoredEntity archivedRow = StampUpdate(existing with { IsArchived = true }, existing);
            context.Entry(existing).CurrentValues.SetValues(archivedRow);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // RowVersion is a concurrency token: a concurrent writer moved the row on after our
                // read, so report no state transition rather than clobbering their change.
                return false;
            }
            InvalidateCacheEntry(id);
            return true;
        }, cancellationToken);

        if (archived)
        {
            Notify(id, EntityChangeType.Removed);
        }

        return archived;
    }

    /// <summary>
    /// Reverses an archive: clears the flag so the entity reappears in list/picker queries. Used when
    /// a by-key resolver (e.g. <c>GetOrCreateAsync</c>) matches an archived row that is about to be
    /// referenced by new work — leaving it archived would create a live-but-invisible "zombie".
    /// </summary>
    protected async Task UnarchiveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        bool unarchived = await transaction.InvokeAsync(async () =>
        {
            DbContext context = ambient.RequireContext();
            TStoredEntity? existing = await context.Set<TStoredEntity>().FindAsync([id], cancellationToken);
            if (existing is null || !existing.IsArchived)
            {
                return false;
            }

            TStoredEntity liveRow = StampUpdate(existing with { IsArchived = false }, existing);
            context.Entry(existing).CurrentValues.SetValues(liveRow);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A concurrent writer moved the row on after our read; skip the unarchive.
                return false;
            }
            InvalidateCacheEntry(id);
            return true;
        }, cancellationToken);

        if (unarchived)
        {
            Notify(id, EntityChangeType.Added);
        }
    }

    /// <summary>
    /// Takes the store's write lock on the entity's row before <see cref="ArchiveAsync"/> reads it, so
    /// a concurrent archive of the same row waits here and then reads it as already archived. Runs
    /// inside the archive transaction, before <see cref="ArchiveRelationsAsync"/>; a lock taken here
    /// is held until that transaction ends. Default no-op: the library is provider-neutral, so the
    /// provider-specific statement (for PostgreSQL, <c>SELECT … FOR NO KEY UPDATE</c>) belongs to the
    /// consuming repository. Without an override, a concurrent archive that commits between the read
    /// and the flag update still ends as <c>false</c> through the <c>RowVersion</c> concurrency token,
    /// but only after <see cref="ArchiveRelationsAsync"/> ran.
    /// </summary>
    /// <param name="context">The ambient context of the archive transaction.</param>
    /// <param name="id">The id of the row about to be archived; it may not exist.</param>
    /// <param name="cancellationToken">Observed while waiting for the lock.</param>
    protected virtual Task LockForArchiveAsync(DbContext context, Guid id, CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// Reads the row as committed once the lock is held. A copy this context already tracks (the caller
    /// read the row earlier in the same transaction) is reloaded, because a plain find would return it
    /// unchanged; a row deleted meanwhile reads as <c>null</c>.
    /// </summary>
    private static async Task<TStoredEntity?> ReadAfterLockAsync(
        DbContext context,
        Guid id,
        CancellationToken cancellationToken)
    {
        bool tracked = context.ChangeTracker.Entries<TStoredEntity>().Any(entry => entry.Entity.Id == id);
        TStoredEntity? existing = await context.Set<TStoredEntity>().FindAsync([id], cancellationToken);
        if (existing is null || !tracked)
        {
            return existing;
        }

        var entry = context.Entry(existing);
        await entry.ReloadAsync(cancellationToken);
        return entry.State == EntityState.Detached ? null : entry.Entity;
    }

    /// <summary>
    /// Cleans up forward-looking references to the entity being archived (e.g. junction rows) so it
    /// is no longer used in new work, while leaving historical references intact. Runs inside the
    /// archive transaction, before the row is flagged. Default no-op.
    /// </summary>
    protected virtual Task ArchiveRelationsAsync(
        DbContext context,
        Guid id,
        CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// Excludes archived rows from the list/paged queries (<c>GetAllAsync</c>/<c>GetPagedAsync</c>);
    /// by-key lookups stay unfiltered so historical references keep resolving.
    /// </summary>
    protected override IQueryable<TStoredEntity> FilterListQuery(IQueryable<TStoredEntity> query)
        => query.ExcludeArchived();
}
