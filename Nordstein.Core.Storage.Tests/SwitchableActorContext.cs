using Nordstein.Core.Common.Actors;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// The actor context of the storage tests: the system actor until a test puts another actor in
/// <see cref="Current"/>, so a test can say who writes.
/// </summary>
internal sealed class SwitchableActorContext : IActorContext
{
    public Actor Current { get; set; } = Actor.System;
}
