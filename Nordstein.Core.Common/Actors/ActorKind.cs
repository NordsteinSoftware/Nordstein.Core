namespace Nordstein.Core.Common.Actors;

/// <summary>
/// What kind of party an <see cref="Actor"/> is.
/// </summary>
public enum ActorKind
{
    /// <summary>
    /// The product itself: start-up work, background jobs, migrations and anything else that runs
    /// without a signed-in party. There is exactly one such actor, <see cref="Actor.System"/>.
    /// </summary>
    System = 0,

    /// <summary>
    /// A person who signed in.
    /// </summary>
    User = 1,

    /// <summary>
    /// A machine party with credentials of its own, such as an API client or a device.
    /// </summary>
    Service = 2,
}
