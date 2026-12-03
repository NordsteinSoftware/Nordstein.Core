# Actors

`Nordstein.Core.Common.Actors` answers one question for every other package: who acts in the current
unit of work. The repositories ask it on every write and record the answer as `CreatedBy` and
`UpdatedBy` ([`storage.md`](storage.md)). Decision record:
[ADR 0009](adr/0009-entity-base-row-version-authorship-and-the-actor-seam.md).

## The one rule this area lives by

The seam carries an id and a kind, nothing else. `Common` knows no user, no account and no session: a
product (later Core's identity package) owns those and tells Core only which id is acting.

## The types

| Type | Role |
|------|------|
| `IActorContext` | `Current`: the `Actor` of the current unit of work. Never `null`, never throws. |
| `Actor` | An id and an `ActorKind`. `Actor.System` is the party behind work nobody signed in for. |
| `ActorKind` | `System`, `User` (a person who signed in), `Service` (a machine caller, such as an API key). |

`Actor` checks itself: the id is never `Guid.Empty`, the kind is a defined one, and the system actor's
id belongs to the system actor alone. Its id is `00000000-0000-0000-0000-000000000001` and never
changes; stored rows carry it.

## Who supplies it

- **A product without users implements nothing.** `Nordstein.Core.Common.Module` registers a default
  whose `Current` is always `Actor.System`, unless an `IActorContext` is registered already. A
  registration made after the module replaces the default as well.
- **A product with users registers its own**, per lifetime scope, so each request or job run has its
  actor:

```csharp
internal sealed class RequestActorContext : IActorContext
{
    private readonly ISignedInParty party; // the product's own view of the caller

    public RequestActorContext(ISignedInParty party)
    {
        this.party = party;
    }

    public Actor Current => party.Id is Guid id ? new Actor(id, ActorKind.User) : Actor.System;
}

builder.RegisterType<RequestActorContext>().As<IActorContext>().InstancePerLifetimeScope();
```

## Rules for an implementation

- `Current` returns `Actor.System` where nobody is signed in: a background job, start-up, a migration.
  It never returns `null` and never throws, because a write must not fail for want of an author.
- It is read on every write and may be read from several threads: keep it cheap and thread-safe.
- Never a singleton that holds one request's actor. A consumer resolved from the root container (a
  hosted service) gets the root's instance; that instance must answer for the work of that consumer,
  which usually means `Actor.System`.
- The id is the acting party's stable id, the one an audit trail can resolve years later. It is not a
  secret, and it is not a display name.

## Tests

A test that cares who writes registers its own context, after the module under test:

```csharp
IServiceProvider services = GetServices(builder =>
    builder.RegisterInstance(new FixedActorContext(alice)).As<IActorContext>());
```

`FixedActorContext` is three lines in the test project: a class with one `Actor Current` property.
