namespace Nordstein.Core.Domain;

/// <summary>
/// Data common to all persistent domain entities.
/// </summary>
public interface IDomainEntityData
{
    /// <summary>
    /// Unique identifier of the entity; never <see cref="Guid.Empty"/>.
    /// </summary>
    Guid Id { get; }

    /// <summary>
    /// UTC instant the entity was first persisted; always in the past.
    /// </summary>
    DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// UTC instant of the most recent write; always &gt;= <see cref="CreatedAt"/>.
    /// </summary>
    DateTimeOffset UpdatedAt { get; }

    /// <summary>
    /// The number of writes the stored row has seen: <c>0</c> while the entity was never stored,
    /// <c>1</c> after its insert, and one more after every later write.
    /// </summary>
    /// <remarks>
    /// This is the optimistic-concurrency token. A write is accepted only while the stored row
    /// still carries the version the writer read; otherwise the repository throws
    /// <see cref="Exceptions.OptimisticConcurrencyException"/>. The repository sets the value; a
    /// value a caller assigns is used only to say which version that caller read.
    /// </remarks>
    long RowVersion { get; }

    /// <summary>
    /// The id of the actor under which the entity was first stored
    /// (<see cref="Nordstein.Core.Common.Actors.IActorContext.Current"/> at that write);
    /// <see cref="Guid.Empty"/> while the entity was never stored.
    /// </summary>
    /// <remarks>
    /// The repository sets the value and never changes it afterwards. It is an id, not a
    /// reference: the actor's record may be archived, and work without a signed-in party carries
    /// the id of <see cref="Nordstein.Core.Common.Actors.Actor.System"/>.
    /// </remarks>
    Guid CreatedBy { get; }

    /// <summary>
    /// The id of the actor under which the most recent write ran;
    /// <see cref="Guid.Empty"/> while the entity was never stored.
    /// </summary>
    /// <remarks>
    /// The repository sets the value on every write, together with <see cref="UpdatedAt"/> and
    /// <see cref="RowVersion"/>.
    /// </remarks>
    Guid UpdatedBy { get; }

    /// <summary>
    /// <see langword="true"/> when the entity has been soft-deleted.
    /// </summary>
    /// <remarks>
    /// The default implementation returns <see langword="false"/> for entity types that do not
    /// implement <see cref="IArchivable"/>.
    /// </remarks>
    bool IsArchived => false;
}
