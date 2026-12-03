# Architecture

Nordstein.Core is a small family of product-agnostic packages with a strict, one-way dependency
flow. Each package may only depend on packages below it:

```
Nordstein.Core.Storage ──► Nordstein.Core.Domain ──► Nordstein.Core.Common
Nordstein.Core.AI ───────► Nordstein.Core.Domain ──► Nordstein.Core.Common
Nordstein.Core.Licensing ─────────────────────────► Nordstein.Core.Common
Nordstein.Core.Testing ───────────────────────────► Nordstein.Core.Common
Nordstein.Core.Search ────────────────────────────► Nordstein.Core.Common
Nordstein.Core.Workflows (BCL + Autofac only)

Opt-in provider packages (ADR 0007); no other Core package references them:
Nordstein.Core.Search.Postgres ────► Nordstein.Core.Search, Nordstein.Core.Storage
Nordstein.Core.Storage.Postgres ───► Nordstein.Core.Storage
Nordstein.Core.AI.OpenAiCompatible ► Nordstein.Core.AI
Nordstein.Core.Testing.Postgres ───► Nordstein.Core.Testing
```

This is the kernel. [ADR 0008](adr/0008-core-as-the-platform-for-large-business-applications.md)
records where Core is heading: platform packages above it (identity, organisation, authorization,
audit, an opt-in ASP.NET Core host) and the rule that no Core service may assume it is the only
process. None of the platform packages exists yet; each arrives with its own change and joins the
diagram then.

| Package | Role | Notable external deps |
|---------|------|-----------------------|
| `Nordstein.Core.Common` | Utilities every layer needs: clock (`Time/`) and randomness (`Random/`) seams, the actor seam (`Actors/` — `IActorContext`, `Actor`: who acts in the current unit of work, the system actor by default; see [`actors.md`](actors.md)), the tenant scope (`Tenancy/` — `BeginTenantScope`, `InstancePerTenant`: one instance per tenant of a deployment, one per container where no tenant scope is begun; see [`tenancy.md`](tenancy.md)), the business module declaration (`Modules/` — `BusinessModule`, `IBusinessModuleBuilder`, `IBusinessModuleCatalog`: what a business module is, its permanent key and its dependencies; see [`modules.md`](modules.md)), async primitives incl. the keyed `IAsyncLock` (`Async/`), validation helpers (`Validation/`, incl. `Validation.HttpsBaseUrl`), type conversion (`Conversion/`), secret-protection contracts, password hashing, credential primitives and the master key ring (`Security/` — `ISecretProtector`, `ISecretHasher`, `Sha256`, `IPasswordHasher`, `IPasswordPolicy`, `IPasswordGenerator`, `IDummyPasswordVerifier`, `ILoginLockout`, `ISecretTokenFormat`, `IMasterKeyRing`, `IMasterKeyRingInitializer`; see [`security.md`](security.md)), AEAD cryptography (`Cryptography/` — `IAeadStreamCodec`, `IAeadKeyWrap`), durable file IO, secret-file custody and path containment (`Io/` — `IDurableFilePublisher`, `IDirectorySync` with `CreateDurably`, `IExclusiveFileLock`, `IFilesystemProbe`, `IPrivateFileSpool`, `ISecretFileLoader`, `IPathContainment`), the setting catalogue (`Settings/` — `[Setting]`, `[Protected]`, `[Sink]`, `SettingRoot`, `SettingNaming`, `ISettingRegistry`, the value check `CheckValue` and the template resolver `ISettingResolver` over the product seam `ISettingCollections`; see [`settings.md`](settings.md)), endpoint URL parsing and credential-free URL display (`Net/` — `ToEndpointUri`, `ToDisplayString`), IBAN and VAT id validation (`Banking/` — `TryNormalizeIban`: whitespace-free uppercase form, ISO 7064 MOD 97-10 check; `TryNormalizeVatId`: compact uppercase form, the country's shape and check digit for AT, BE, CH, DE, DK, FI, FR, IT, LU, NL, PL, PT, SE, the shared shape elsewhere), the outbound HTTP handler (`Http/` — `DirectHttpHandlerFactory.Create()`, a `SocketsHttpHandler` with no proxy, no redirect and two-minute pooled connections, for an adapter whose configured endpoint must be the only hop), serialization + text helpers (`Text/` — `ToSlug`, `ToSingleLogLine`, `Shorten`: a cut to a length limit that never splits a surrogate pair; `CodePointText`: a string indexed and sliced in code points; `OffsetMappedText` + `OffsetMappedTextBuilder`: a transformed text that maps each of its code points to its original's offset, so a range found in it maps back; `ITextNormalizer`, `ITextChunker` and `IMarkdownRenderer` over `StructureMarker`, quote folding and `FindExactlyOnce`, `RequireStorable`, `StrictEncoding.Utf8`; see [`text.md`](text.md)), the in-process event hub with bounded replay (`Events/` — `IEventHub<TEvent>`; see [`events.md`](events.md)), the request-timing accumulator (`Diagnostics/` — `IRequestTimings`; see [`diagnostics.md`](diagnostics.md)), DI extensions (`DependencyInjection/`), lifecycle, hosting defaults (`Hosting/` — `AddResilientBackgroundServices`, `IPeriodicJob` + `RegisterPeriodicJob`), the container's `TimeProvider` (`TimeProvider.System` unless the host registered its own first), `ShiftedTimeProvider` (a host's clock, the real one plus a fixed offset) | Autofac, MS.Extensions Hosting/DI abstractions |
| `Nordstein.Core.Domain` | Domain foundation: `IDomainObject`/`IDomainEntity` contracts and bases, factory-delegate conventions, generators, `IRepository`/`ITransaction`, archive contracts, paging, persistence exceptions, entity events, consuming-assembly discovery (`Module`) | Autofac |
| `Nordstein.Core.Storage` | EF Core storage foundation: `NordsteinDbContext`, generic repositories, the ambient-transaction seam, reference-data cache, `StorageFoundationModule<TContext>`. **Provider-neutral** — see [`storage.md`](storage.md) | EF Core **Relational only** (no provider), Autofac |
| `Nordstein.Core.Licensing` | Generic license engine: JWT verification, activation, snapshot/status, server check — see [`licensing.md`](licensing.md) | System.IdentityModel.Tokens.Jwt, MS.Extensions Http |
| `Nordstein.Core.AI` | AI foundation: messages, tools, prompts, completions, the versionless `IAgent` and `IModelClient` contracts, the `IAgentLoop` tool-call loop, structured output parsing. Provider implementations stay in the products — see [`ai.md`](ai.md) | System.Memory.Data, Autofac |
| `Nordstein.Core.Workflows` | Workflow kernel: a DAG of typed nodes with data references, the validator and the deterministic interpreter with suspend and resume — see [`workflows.md`](workflows.md) | Autofac |
| `Nordstein.Core.Search` | The search contract: a named index of text entries with facets, hybrid search, the schema seam that binds an index to one embedding model. Contracts and values only, no module: see [`search.md`](search.md) | none |
| `Nordstein.Core.Search.Postgres` | **Opt-in.** The pgvector and `tsvector` implementation of the search contract, as plain SQL on the ambient transaction: see [`search.md`](search.md) | Autofac; **no driver** |
| `Nordstein.Core.Storage.Postgres` | **Opt-in.** The PostgreSQL set-up of the storage foundation: `PostgresStorageModule<TContext>` gives the product's context its provider and one connection pool per tenant, from a `PostgresStorageOptions` the product registers: see [`storage.md`](storage.md#postgresql-nordsteincorestoragepostgres) | Npgsql EF Core provider (the one provider dependency, [ADR 0012](adr/0012-postgresql-storage.md)), Autofac |
| `Nordstein.Core.AI.OpenAiCompatible` | **Opt-in.** An `IEmbeddingClient` for the OpenAI embeddings wire format: see [`ai.md`](ai.md#the-openai-compatible-embedding-client) | Autofac; HTTP and `System.Text.Json` only |
| `Nordstein.Core.Testing.Postgres` | **Opt-in.** One PostgreSQL container per test process, one database per test: see [`testing.md`](testing.md#the-postgresql-harness-nordsteincoretestingpostgres) | Testcontainers.PostgreSql |
| `Nordstein.Core.Testing` | The shared test harness: `BaseTest<TModule>` + the MSTest / AwesomeAssertions / NSubstitute baseline, the shared fakes (`Time/`, `Http/`, `Logging/`, `Certificates/`), the architecture fence kit (`Fences/`) and the perf-budget harness (`Performance/`) — see [`testing.md`](testing.md) | MSTest, AwesomeAssertions, NSubstitute, Autofac |

Each package has a sibling `*.Tests` project; the whole solution builds and tests standalone
(`dotnet build/test Nordstein.Core.sln`) — that standalone property is the extraction guarantee.

Inside a package, a concept folder's root holds only its public surface (`Time/IClock.cs`); every
internal type sits in that concept's `Internal/` folder with the matching `.Internal` namespace
(`Time/Internal/SystemClock.cs`). `InternalNamespaceFenceTests` fails the build otherwise — see
[`testing.md`](testing.md#cores-own-fence-internal-types-live-in-internal).

## The one rule (repeated because it shapes everything)

**Core may not reference any product.** When a capability needs product knowledge, Core declares
the seam and the product implements it. Recurring shapes of that seam:

- **Interface + product implementation** — e.g. `ISecretProtector`/`ISecretHasher` live in
  `Common.Security`; each product supplies the Data Protection purpose, key-ring, and persisted
  scheme. `ISecretHasher` also has a Core default (upper-hex SHA-256, registered with
  `PreserveExistingDefaults`) that a product's own registration replaces.
- **Assembly handed in, never assumed** — discovery modules take the product assembly as a
  constructor argument (`Nordstein.Core.Domain.Module`, `StorageFoundationModule<TContext>`)
  rather than scanning "known" locations.
- **Generic type parameter** — `StorageFoundationModule<TContext>` is keyed by the product's
  concrete `DbContext`; the foundation itself only ever handles the `DbContext` base.
- **Configuration object** — `LicensingConfiguration` carries the product's issuer/audience/keys
  into the generic engine.

Pick the same shapes for new seams; do not invent a fifth without a reason.

## Dependency Injection (Autofac)

Every package that registers a service ships one `Module : Autofac.Module`
(`Nordstein.Core.Common.Module`, `Nordstein.Core.Domain.Module`, …). `Nordstein.Core.Search` and
`Nordstein.Core.Testing.Postgres` register nothing and ship none. Conventions, proven across the consuming products:

- **One module per assembly**, registered by the consumer's composition root. A module registers
  its own assembly's services and (where it is a foundation) discovers types in the *consumer's*
  assembly that was passed in.
- **Discovery over manual registration** for pattern-shaped types: `Nordstein.Core.Domain.Module`
  discovers a product's entities, factory delegates and generators from the passed assembly;
  `StorageFoundationModule<TContext>` discovers stored entities, EF configurations, repositories
  and caches. This keeps a product's per-entity plumbing at five files with zero wiring edits —
  see [`domain.md`](domain.md).
- **A product of several business modules declares each in one `BusinessModule`**
  (`Common/Modules`): the module names its key and its dependencies and brings its domain and
  storage assemblies with `UseDomain` and `UseStorage`, and the product registers the storage
  foundation once. One context holds every module's model; a module's tables live in the schema
  named by its key and no foreign key crosses a module's boundary — see [`modules.md`](modules.md).
- **Domain entities are validated on activation** — the domain module wires `OnActivated` to run
  `Validator.ValidateObject`, so an invalid entity cannot even be constructed through DI. Keep
  that guarantee intact.
- **Resolution failures are unwrapped once, in Core**: Autofac wraps a failure raised while it
  builds an object (constructor, factory delegate, activation callback such as validation) in a
  `DependencyResolutionException`, one per resolution hop. A surface that maps exceptions to an
  outcome (exit code, wire error) calls `exception.UnwrapResolutionFailures()`
  (`Common/DependencyInjection`) instead of peeling the wrapper itself. Only the Autofac wrapper
  is peeled; any other exception is the answer.
- **Bridging to `IServiceCollection`**: modules that need Microsoft-DI extension methods
  (`AddHttpClient`, `AddMemoryCache`, …) go through the `RegisterServiceCollection` helper, which
  populates a fresh `ServiceCollection` into Autofac and **dedupes identical type-based
  descriptors across modules**. That dedup is load-bearing: MS extension methods share plumbing
  via `TryAdd`, which only dedupes within one collection — without the guard, four modules calling
  `AddHttpClient` registered four logging handlers and every outgoing HTTP request was logged four
  times. Don't bypass the helper.

## Hosting: what may kill the host

`AddResilientBackgroundServices()` (`Common/Hosting`) sets
`HostOptions.BackgroundServiceExceptionBehavior = Ignore`. .NET's default is `StopHost`: one
throwing `BackgroundService` stops the whole host with exit code **0** — a "clean" shutdown no
container restart policy acts on, with the explanatory log line lost because the process is
already dying. With `Ignore`, the faulted loop stops, everything else keeps serving, and the
fault is logged at `Error`.

This splits hosted services into two kinds, and consumers rely on the split:

| Kind | Base | On throw |
|---|---|---|
| Long-running loop (workers, schedulers, cleanups) | `BackgroundService` (work in `ExecuteAsync`) | Loop stops, logged, host keeps running |
| Startup-critical work (migrations, backfills, seeders) | `IHostedService` (work in `StartAsync`) | **Startup aborts** — unaffected by the option |

Rule of thumb for products: anything the app must not serve traffic without goes in `StartAsync`
on a plain `IHostedService`; anything whose failure should degrade one feature goes in
`ExecuteAsync` on a `BackgroundService`. `Ignore` keeps the *host* alive — a loop that wants to
survive its own transient failures still catches them itself.

### Recurring work: `IPeriodicJob`

A loop that does one bounded unit of work every so often is an `IPeriodicJob`, not a hand-written
`BackgroundService`. `builder.RegisterPeriodicJob<TJob>(context => new PeriodicJobSchedule { … })`
(`Common/Hosting`) registers `TJob` and the hosted service that runs it:

- Every pass resolves a **new `TJob` in its own lifetime scope** (`Owned<TJob>`), disposed when the
  pass ends, so scoped dependencies (a database context) are safe and the job keeps no state.
- `RunOnceAsync` returns `true` when it found more work than it did: the next pass starts at once.
  `false` waits one `Interval`, measured from the end of the pass, so passes never overlap.
- A failing pass is logged at `Error` with the job type's name and the schedule continues; only the
  stopping token ends the loop. Cancellation of that token during a pass ends it quietly.
- The delay runs on the container's `TimeProvider`, so tests drive it with a manual one and never
  wait for real time. `Nordstein.Core.Common.Module` registers `TimeProvider.System` unless the
  host registered a `TimeProvider` first.

It is a `BackgroundService`, so it falls on the "degrades one feature" side of the table above.

## How consumers reference Core

A consuming product embeds this repository (today: git submodule) and declares an item, not a
reference:

```xml
<ItemGroup>
  <NordsteinCoreReference Include="Nordstein.Core.Common" />
</ItemGroup>
```

The product's `Directory.Build.targets` expands that into a `ProjectReference` (**source mode**,
the default with the submodule present) or a `PackageReference` at `$(NordsteinCoreVersion)`
(**package mode**). Both modes run on every consuming-product CI push: source mode as the everyday
build, package mode via a job that packs Core and rebuilds the product against the `.nupkg`s —
which is what catches a type public in source but missing from the package surface, or a
dependency Core forgot to declare. Full mechanics live in the consuming product's
`docs/code-reuse.md`; packaging decisions in [`../PUBLISHING.md`](../PUBLISHING.md).

`Directory.Build.props` here conditionally imports a parent props file so the same tree builds
identically standalone and inside a product checkout — read the comments in that file before
touching it. `Directory.Build.targets` here is empty on purpose: it seals the targets chain, so a
product's root targets file never reaches Core projects. Core enforces its code style itself
(`EnforceCodeStyleInBuild`, [code-style.md](code-style.md)).
