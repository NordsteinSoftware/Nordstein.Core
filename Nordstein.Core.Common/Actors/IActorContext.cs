namespace Nordstein.Core.Common.Actors;

/// <summary>
/// Answers who acts in the current unit of work. Core's repositories read it on every write to
/// record the author of a change.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Nordstein.Core.Common.Module"/> registers a default whose
/// <see cref="Current"/> is always <see cref="Actor.System"/>, unless an
/// <see cref="IActorContext"/> was registered first. A product without users therefore
/// implements nothing.
/// </para>
/// <para>
/// A product with users registers its own implementation, scoped to the unit of work (a request,
/// a job run), that returns the signed-in party and falls back to <see cref="Actor.System"/>
/// where nobody is signed in. Register it per lifetime scope, never as a singleton that holds one
/// request's actor.
/// </para>
/// </remarks>
public interface IActorContext
{
    /// <summary>
    /// The actor of the current unit of work. Never <c>null</c>. An implementation must be safe to
    /// read from several threads and must not throw: where no party is known it returns
    /// <see cref="Actor.System"/>.
    /// </summary>
    Actor Current { get; }
}
