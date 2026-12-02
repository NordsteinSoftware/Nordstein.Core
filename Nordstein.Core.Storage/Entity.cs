using System.ComponentModel.DataAnnotations;
using Nordstein.Core.Common.Validation;
using Nordstein.Core.Domain;

namespace Nordstein.Core.Storage;

/// <summary>
/// Base implementation of <see cref="IEntity"/>. Every persisted entity derives from this and so
/// carries the identity, the timestamps, the row version and the authorship the generic
/// repositories depend on; <see cref="RowVersion"/> is the optimistic-concurrency token. A
/// mapper sets <see cref="Id"/>, <see cref="CreatedAt"/> and <see cref="UpdatedAt"/> and leaves
/// <see cref="RowVersion"/>, <see cref="CreatedBy"/> and <see cref="UpdatedBy"/> alone: the
/// repository sets those three on every write. A stored entity has no clock, so
/// it checks only that its timestamps are set and ordered; the domain entity, which has one,
/// checks that they are not in its future.
/// </summary>
public abstract record Entity : IEntity
{
    /// <inheritdoc cref="IDomainEntityData" />
    public required Guid Id { get; init; }

    /// <inheritdoc cref="IDomainEntityData" />
    public required DateTimeOffset CreatedAt { get; init; }

    /// <inheritdoc cref="IDomainEntityData" />
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>
    /// The number of writes the row has seen, and the optimistic-concurrency token: see
    /// <see cref="IDomainEntityData.RowVersion"/>. Set by the repository; whatever a mapper
    /// assigns is overwritten.
    /// </summary>
    public long RowVersion { get; init; }

    /// <summary>
    /// The id of the actor that stored the row first: see <see cref="IDomainEntityData.CreatedBy"/>.
    /// Set by the repository on the insert and kept on every later write.
    /// </summary>
    public Guid CreatedBy { get; init; }

    /// <summary>
    /// The id of the actor of the most recent write: see <see cref="IDomainEntityData.UpdatedBy"/>.
    /// Set by the repository on every write.
    /// </summary>
    public Guid UpdatedBy { get; init; }

    /// <inheritdoc />
    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        yield return Validation.NotDefault(Id);
        yield return Validation.NotDefault(CreatedAt);
        yield return Validation.NotDefault(UpdatedAt);
        yield return Validation.NotBefore(UpdatedAt, CreatedAt);
        yield return Validation.NotNegative(RowVersion);
    }
}
