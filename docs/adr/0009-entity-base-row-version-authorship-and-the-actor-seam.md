# ADR 0009: The entity base carries a row version, authorship and a time-ordered id

- Status: accepted with the change that implements it (the owner accepted ADR 0008 decision 5 on
  2026-12-02 and left its design to this record)
- Date: 2026-12-02
- Issue: [#106](https://github.com/NordsteinSoftware/Nordstein.Core/issues/106) (Phase 0, the
  entity base and the actor seam)
- Settles: [ADR 0008](0008-core-as-the-platform-for-large-business-applications.md) decision 5
  and its two open questions (how an entity that is not stored yet presents its authorship; the
  id of the system actor)

## Context

ADR 0008 decision 5 says what every entity carries: who created it and who changed it last, a
row version that replaces `UpdatedAt` as the optimistic-concurrency token, and an id that is
ordered by time. It names the two defects behind it:

- `UpdatedAt` was the token, compared at microsecond precision. Two versions of a row stamped at
  the same instant carried the same token, so a writer holding the older one overwrote the newer
  one unnoticed. A clock that stands still (a pinned clock in a test, a demonstration clock) makes
  that the normal case, and a fast pair of writes makes it possible on a real clock.
- An id came from `Guid.NewGuid()`. Random keys spread the inserts of a large table over its
  whole primary-key index.

The decision left open how the design looks: where the acting party comes from, which id work
without a person carries, what an entity shows before it is stored, who sets the values, and
what happens to the code that relied on the old token.

## Decision

1. **The actor seam lives in `Nordstein.Core.Common.Actors`.** `IActorContext.Current` answers
   who acts in the current unit of work, as an `Actor`: an id and an `ActorKind` (`System`,
   `User`, `Service`). `Nordstein.Core.Common.Module` registers a default whose answer is always
   `Actor.System`, unless an `IActorContext` is registered already. A product with users
   registers its own per lifetime scope; Core's identity package will supply one. Nothing in
   `Common` knows what a user is: the seam carries an id and a kind, no name and no entity.
2. **The system actor has the id `00000000-0000-0000-0000-000000000001`, for good.** It is not
   `Guid.Empty`, which means "never stored". Its version digit is 0, so no generated id (version
   4 or 7) can equal it. `Actor` refuses any other actor with that id and a system actor with
   any other id.
3. **`IDomainEntityData` gains `RowVersion`, `CreatedBy` and `UpdatedBy`**, as plain members
   with no default, and `Entity` stores them as three columns that are never null: a `long` and
   two ids. Authorship is an id, not a foreign key: the actor may be the system or a service,
   `Nordstein.Core.Domain` knows no user table, and a person's record may be archived while
   their work stays.
4. **An entity that was never stored shows `RowVersion` 0 and `Guid.Empty` for both authors.**
   The members are not nullable: one shape for every consumer, and 0 and the empty id cannot be
   mistaken for a stored value, because a stored row starts at version 1 and an actor id is
   never empty.
5. **The repository sets the three values; nobody else can.**
   - On an insert: `RowVersion` 1, `CreatedBy` and `UpdatedBy` the current actor.
   - On every later write of the row, archiving and unarchiving included: `RowVersion` one
     higher, `UpdatedBy` the current actor, `UpdatedAt` from the clock, `CreatedBy` kept from
     the row.
   - Whatever the caller or the mapper put into the three members is overwritten. The value a
     caller passes as `RowVersion` has one meaning: the version that caller read.
   - The actor is read on each write, never kept, so a repository follows the unit of work it
     was resolved in.
   - The increment is checked: a row written `long.MaxValue` times throws `OverflowException`
     instead of starting again at a low version.
6. **`RowVersion` is the one optimistic-concurrency token.** The repository compares the
   caller's version with the row's before it writes, and `NordsteinDbContext` marks the property
   as the concurrency token of every type that derives from `Entity`, so the database refuses
   the write of a writer that lost a race after that check. `UpdatedAt` is no token any more
   and stays as information. A model that ignores `RowVersion` is refused when it is built: its
   rows would never change version, and every stale write would pass. A keyless type (a view) is
   never written and is left alone.
7. **A write returns the stored state, and the caller continues with it.** That held for
   `UpdateAsync` already. It now holds for `AddAsync` too: the instance handed in keeps version
   0, and a later update from it is refused with `OptimisticConcurrencyException`.
8. **`AbstractRepository.StampUpdate` is the one place a tracked write is stamped.** It is
   `protected`, so a derived repository that writes a row itself (a state change, a soft delete)
   calls it on the values it is about to set. It replaces `RealignConcurrencyToken`, and
   `ConcurrencyTokenExtensions` is removed with the token it served: a `long` has one precision.
9. **A write that bypasses the repository stamps itself.** A set-based update
   (`ExecuteUpdateAsync`, SQL) raises `RowVersion` by one and sets `UpdatedBy` and `UpdatedAt`
   in the same statement. Core cannot see such a write; the rule is the one that held for
   `UpdatedAt` before.
10. **A new `DomainEntity` takes a UUID version 7 from its clock.** One reading of the clock
    gives `CreatedAt`, `UpdatedAt` and the time part of the id, so the three agree. PostgreSQL
    orders a `uuid` by its bytes, most significant first, which is the order of the time part.
    A clock before the Unix epoch gives an id whose time part is the epoch, because the format
    has no earlier value. Ids already stored stay as they are, and an entity that implements
    `IDomainEntity` without the base class chooses its id itself.

## What this record leaves open

- Who deleted a row. A hard delete leaves no row to stamp; the audit trail records it (ADR 0008
  decision 7).
- How a version travels over an API (an entity tag built from `RowVersion`). That belongs to the
  web package of ADR 0008 decision 6.
- A public test double for `IActorContext` in `Nordstein.Core.Testing`. A test today registers
  its own three-line implementation; the double is added when a consumer needs more.

## Alternatives considered

- **The insert stores version 0, and the instance handed to `AddAsync` stays usable.** Rejected:
  a mapper that forgets to carry the version back would pass the first update of every row and
  fail the second. With 1, it fails at the first update, in the product's first test.
- **Stamp in `SaveChanges` of the context instead of in the repository.** It would also reach a
  tracked write that forgets `StampUpdate`. Rejected for now: the context has neither a clock nor
  an actor, so every product context would take two more constructor parameters; a change that
  touches only an owned value or a relation leaves the owner row unmodified and would not count;
  and a set-based write passes it anyway.
- **A version the database sets** (PostgreSQL's `xmin`, a trigger). `xmin` was rejected in ADR
  0008. A trigger is provider code on every table, and the in-memory provider of the unit tests
  has none.
- **Keep `UpdatedAt` as a second token.** Rejected: it needed the alignment to microseconds on
  every tracked write and added nothing a counter does not give.
- **Authorship as an opt-in interface, or as nullable ids.** The first was rejected in ADR 0008.
  The second gives every consumer a null check for a state that only exists before the first
  write.
- **`Guid.Empty` as the system actor.** Rejected: "never stored" and "stored by the system"
  must differ, and an empty id is what a forgotten assignment looks like.
- **Pass the actor into every repository call.** Rejected: every signature changes, every caller
  repeats it, and a caller could name somebody else.
- **An ambient static actor** (`AsyncLocal`). Rejected: Core keeps no mutable static state, and
  the lifetime scope already is the unit of work.
- **An `int` version.** Rejected: four bytes saved per row against a limit a busy row can reach.
- **The id's time from the machine clock.** Rejected: a host whose clock is not the machine's
  would create ids that disagree with `CreatedAt`.

## Consequences

- **Contract changes, none of them released.** A consumer takes them when it moves its Core pin:
  - `IDomainEntityData` has three new members. An entity on `DomainEntity<TSelf>` needs nothing.
    A type that implements the interface itself adds the members, and its mapper carries them
    from the stored entity to the domain entity. A mapper towards storage needs nothing.
  - `AbstractRepository` and `ArchivableRepository` take an `IActorContext` after the clock; a
    derived repository passes it on. A container that registers `Nordstein.Core.Common.Module`
    needs nothing more; one that does not registers an `IActorContext`.
  - `ConcurrencyTokenExtensions.MatchesConcurrencyToken` is gone: compare `RowVersion`.
    `RealignConcurrencyToken` is gone: a derived repository's own tracked write calls
    `StampUpdate(changed, existing)` before `SetValues`, and no longer sets `UpdatedAt` itself.
  - Code that goes on with the instance it handed to `AddAsync` and updates from it now gets an
    `OptimisticConcurrencyException`: it takes the instance `AddAsync` returns.
  - The convention no longer marks `UpdatedAt` as a token. A type in the model that does not
    derive from `Entity` and relied on it marks its own token. A configuration that marks
    `UpdatedAt` of an `Entity` itself drops that line: nothing aligns the value any more.
  - A set-based update of entity rows raises `RowVersion` and sets `UpdatedBy` (decision 9).
- **One additive migration per consumer.** Each entity table gets `RowVersion`, `CreatedBy` and
  `UpdatedBy`, not null. The rows that exist get version 1 and the system actor: the migration
  sets the column defaults to `1` and to `Actor.System.Id`. The defaults a migration tool
  proposes (0 and the empty id) would mark every existing row as never stored.
- **Stored ids keep their place.** Only new rows get time-ordered ids, so an existing table's
  index improves as it grows; nothing is rewritten.
- **The author of a row is a fact only as far as the actor context is right.** A product that
  never registers one records the system actor everywhere, which is correct for a product
  without users and wrong for one with them.
- **Docs:** [`../actors.md`](../actors.md) is new; [`../domain.md`](../domain.md) and
  [`../storage.md`](../storage.md) describe the members, the token and the stamping.
