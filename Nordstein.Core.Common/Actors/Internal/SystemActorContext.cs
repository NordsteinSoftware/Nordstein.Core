namespace Nordstein.Core.Common.Actors.Internal;

/// <summary>
/// Default <see cref="IActorContext"/>: every unit of work runs as <see cref="Actor.System"/>.
/// </summary>
internal sealed class SystemActorContext : IActorContext
{
    public Actor Current => Actor.System;
}
