namespace Nordstein.Core.Common.Actors;

/// <summary>
/// The party on whose authority a unit of work runs: who a write is attributed to.
/// Immutable; two actors are equal when their <see cref="Id"/> and <see cref="Kind"/> are equal.
/// </summary>
public sealed record Actor
{
    private static readonly Guid SystemId = new("00000000-0000-0000-0000-000000000001");

    /// <summary>
    /// Creates an actor.
    /// </summary>
    /// <param name="id">
    /// The actor's id. For a <see cref="ActorKind.User"/> or <see cref="ActorKind.Service"/> it is
    /// the id of the record the product keeps for that party.
    /// </param>
    /// <param name="kind">The kind of party.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="id"/> is <see cref="Guid.Empty"/>; or <paramref name="kind"/> is
    /// <see cref="ActorKind.System"/> and <paramref name="id"/> is not the id of
    /// <see cref="System"/>; or <paramref name="kind"/> is another kind and <paramref name="id"/>
    /// is the id of <see cref="System"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="kind"/> is not a defined <see cref="ActorKind"/>.
    /// </exception>
    public Actor(Guid id, ActorKind kind)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("An actor id cannot be the empty id.", nameof(id));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "The actor kind is not defined.");
        }

        if ((kind == ActorKind.System) != (id == SystemId))
        {
            throw new ArgumentException(
                "The system actor has one fixed id, and no other actor may use it.",
                nameof(id));
        }

        Id = id;
        Kind = kind;
    }

    /// <summary>
    /// The one actor of kind <see cref="ActorKind.System"/>. Its id is the same in every
    /// installation, <c>00000000-0000-0000-0000-000000000001</c>, and can never equal a generated
    /// id, because a generated id carries a version.
    /// </summary>
    public static Actor System { get; } = new(SystemId, ActorKind.System);

    /// <summary>
    /// The actor's id. Never <see cref="Guid.Empty"/>.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// The kind of party.
    /// </summary>
    public ActorKind Kind { get; }
}
