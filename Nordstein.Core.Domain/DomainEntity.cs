using System.ComponentModel.DataAnnotations;
using Nordstein.Core.Common.Conversion;
using Nordstein.Core.Common.Time;
using Nordstein.Core.Common.Validation;

namespace Nordstein.Core.Domain;

/// <summary>
/// Abstract base record for persistent domain entities.
/// </summary>
/// <remarks>
/// Manages <see cref="Id"/>, timestamps (<see cref="CreatedAt"/>, <see cref="UpdatedAt"/>),
/// <see cref="RowVersion"/>, authorship (<see cref="CreatedBy"/>, <see cref="UpdatedBy"/>) and
/// <see cref="IsArchived"/>. Persistence operations are delegated to the injected
/// <see cref="IRepository{TSelf}"/>; timestamps come from the injected <see cref="IClock"/>, the
/// same clock the timestamps are validated against, so a host whose clock is not the machine's
/// (a demonstration clock) stays consistent. Entity equality is determined by type and <see cref="Id"/>,
/// not by value — two instances of the same type with the same <see cref="Id"/> are equal even if
/// other properties differ.
/// <para>
/// Thread safety: not thread-safe. Do not share mutable instances across threads.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The concrete entity type. Must implement <see cref="IDomainEntity"/>.</typeparam>
public abstract record DomainEntity<TSelf> : IDomainEntity<TSelf>
    where TSelf : class, IDomainEntity
{
    private readonly IRepository<TSelf> repository;
    private readonly IClock clock;

    /// <summary>
    /// Constructor for NEW entities.
    /// </summary>
    /// <remarks>
    /// Takes one reading of <paramref name="clock"/> and uses it for <see cref="CreatedAt"/>,
    /// <see cref="UpdatedAt"/> and the time part of <see cref="Id"/>, a UUID version 7: ids of
    /// entities created later sort later, at millisecond resolution, which keeps the inserts of a
    /// large table at the end of its primary-key index. Two ids of one millisecond have no defined
    /// order, and an id is not a secret: it shows its creation time. A clock before the Unix epoch
    /// yields an id whose time part is the epoch. <see cref="RowVersion"/> is <c>0</c> and
    /// <see cref="CreatedBy"/> and <see cref="UpdatedBy"/> are <see cref="Guid.Empty"/> until the
    /// repository stores the entity. <see cref="IsArchived"/> is <see langword="false"/>.
    /// </remarks>
    /// <param name="repository">The repository used for persistence operations.</param>
    /// <param name="clock">The clock that stamps and validates the timestamps.</param>
    /// <exception cref="ArgumentNullException"><paramref name="clock"/> is null.</exception>
    protected DomainEntity(IRepository<TSelf> repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        this.repository = repository;
        this.clock = clock;
        DateTimeOffset now = clock.UtcNow;
        Id = Guid.CreateVersion7(now < DateTimeOffset.UnixEpoch ? DateTimeOffset.UnixEpoch : now);
        CreatedAt = now;
        UpdatedAt = now;
        RowVersion = 0;
        CreatedBy = Guid.Empty;
        UpdatedBy = Guid.Empty;
        IsArchived = false;
    }

    /// <summary>
    /// Constructor for RECONSTITUTED entities loaded from storage.
    /// </summary>
    /// <remarks>
    /// Copies identity, timestamps, row version and authorship from <paramref name="existing"/>;
    /// the resulting instance reflects the persisted state rather than initialising new values.
    /// </remarks>
    /// <param name="existing">The raw data record returned from the storage layer.</param>
    /// <param name="repository">The repository used for persistence operations.</param>
    /// <param name="clock">The clock the timestamps are validated against.</param>
    /// <exception cref="ArgumentNullException"><paramref name="clock"/> is null.</exception>
    protected DomainEntity(IDomainEntityData existing, IRepository<TSelf> repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        this.repository = repository;
        this.clock = clock;
        Id = existing.Id;
        CreatedAt = existing.CreatedAt;
        UpdatedAt = existing.UpdatedAt;
        RowVersion = existing.RowVersion;
        CreatedBy = existing.CreatedBy;
        UpdatedBy = existing.UpdatedBy;
        IsArchived = existing.IsArchived;
    }

    /// <summary>
    /// Unique identifier of this entity; never <see cref="Guid.Empty"/>.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// UTC instant the entity was first persisted; always in the past.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// UTC instant of the most recent write to this entity; always &gt;= <see cref="CreatedAt"/>.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; }

    /// <inheritdoc />
    public long RowVersion { get; }

    /// <inheritdoc />
    public Guid CreatedBy { get; }

    /// <inheritdoc />
    public Guid UpdatedBy { get; }

    /// <summary>
    /// <see langword="true"/> when the entity has been soft-deleted.
    /// </summary>
    /// <remarks>
    /// Archived entities may still be resolved by <see cref="Id"/> but are excluded from list
    /// and paged queries.
    /// </remarks>
    public bool IsArchived { get; }

    /// <summary>
    /// Validates <see cref="Id"/>, <see cref="CreatedAt"/>, <see cref="UpdatedAt"/> and
    /// <see cref="RowVersion"/> using the standard domain rules; the timestamps must not be after
    /// the injected clock's now, and the row version must not be negative.
    /// </summary>
    /// <remarks>
    /// Derived classes should call <c>base.Validate</c> and then <c>yield return</c> their own
    /// rules so the full contract is always enforced.
    /// </remarks>
    /// <param name="validationContext">The validation context supplied by the framework.</param>
    /// <returns>
    /// A sequence of <see cref="ValidationResult"/> entries; <see cref="ValidationResult.Success"/>
    /// entries indicate passing checks.
    /// </returns>
    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        DateTimeOffset now = clock.UtcNow;
        yield return Validation.NotDefault(Id);
        yield return Validation.InPast(CreatedAt, now);
        yield return Validation.InPast(UpdatedAt, now);
        yield return Validation.NotBefore(UpdatedAt, CreatedAt);
        yield return Validation.NotNegative(RowVersion);
    }

    /// <summary>
    /// Fetches the latest persisted state of this entity from the repository.
    /// </summary>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    /// <returns>The freshly loaded entity instance.</returns>
    /// <exception cref="Exceptions.EntityNotFoundException">
    /// The entity no longer exists in the repository.
    /// </exception>
    public Task<TSelf> ReloadAsync(CancellationToken cancellationToken = default)
        => repository.GetAsync(Id, cancellationToken);

    /// <summary>
    /// Persists this entity to the repository as a new record.
    /// </summary>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    /// <returns>The persisted entity, as returned by the repository.</returns>
    /// <exception cref="Exceptions.EntityAlreadyExistsException">
    /// An entity with the same <see cref="Id"/> already exists.
    /// </exception>
    public Task<TSelf> AddAsync(CancellationToken cancellationToken = default)
        => repository.AddAsync(this.As<TSelf>(), cancellationToken);

    /// <summary>
    /// Persists the current state of this entity to the repository.
    /// </summary>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    /// <returns>The updated entity, as returned by the repository.</returns>
    /// <exception cref="Exceptions.EntityNotFoundException">
    /// The entity no longer exists in the repository.
    /// </exception>
    public Task<TSelf> UpdateAsync(CancellationToken cancellationToken = default)
        => repository.UpdateAsync(this.As<TSelf>(), cancellationToken);

    /// <summary>
    /// Validates <paramref name="updated"/> and then persists it via <see cref="UpdateAsync"/>.
    /// </summary>
    /// <remarks>
    /// Intended for use by derived classes that follow an immutable-style mutation pattern: create a
    /// modified copy, pass it to <c>ApplyAsync</c>, and return the persisted result.
    /// </remarks>
    /// <param name="updated">The modified entity instance to validate and persist.</param>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    /// <returns>The persisted entity, as returned by the repository.</returns>
    /// <exception cref="System.ComponentModel.DataAnnotations.ValidationException">
    /// <paramref name="updated"/> fails validation.
    /// </exception>
    /// <exception cref="Exceptions.EntityNotFoundException">
    /// The entity no longer exists in the repository.
    /// </exception>
    protected Task<TSelf> ApplyAsync(TSelf updated, CancellationToken cancellationToken = default)
    {
        Validator.ValidateObject(updated, new ValidationContext(updated), validateAllProperties: true);
        return repository.UpdateAsync(updated, cancellationToken);
    }

    /// <summary>
    /// Adds or updates this entity in the repository; safe regardless of whether it currently exists.
    /// </summary>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    /// <returns>The persisted entity, as returned by the repository.</returns>
    public Task<TSelf> UpsertAsync(CancellationToken cancellationToken = default)
        => repository.UpsertAsync(this.As<TSelf>(), cancellationToken);

    /// <summary>
    /// Permanently deletes this entity from the repository.
    /// </summary>
    /// <remarks>
    /// This is a hard delete. For soft deletion, implement <see cref="IArchivable"/> and call
    /// <see cref="IArchivableRepository{T}.ArchiveAsync"/> instead.
    /// </remarks>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    public Task RemoveAsync(CancellationToken cancellationToken = default)
        => repository.RemoveAsync(Id, cancellationToken);

    /// <summary>
    /// Determines equality by runtime type and <see cref="Id"/>.
    /// </summary>
    /// <remarks>
    /// Two entities of the same concrete type with the same <see cref="Id"/> are considered equal,
    /// regardless of any other property values.
    /// </remarks>
    /// <param name="other">The other entity to compare, or <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="other"/> is non-null, has the same runtime type,
    /// and has the same <see cref="Id"/>; otherwise <see langword="false"/>.
    /// </returns>
    public virtual bool Equals(DomainEntity<TSelf>? other)
        => other is not null && EqualityContract == other.EqualityContract && Id == other.Id;

    /// <summary>
    /// Returns a hash code consistent with <see cref="Equals(DomainEntity{TSelf}?)"/>.
    /// </summary>
    /// <remarks>
    /// Combines the runtime type and <see cref="Id"/> so that equal entities hash to the same bucket.
    /// </remarks>
    /// <returns>A hash code derived from the entity's type and <see cref="Id"/>.</returns>
    public override int GetHashCode() => HashCode.Combine(EqualityContract, Id);
}
