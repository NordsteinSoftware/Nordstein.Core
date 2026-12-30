# Testing

Two things live in this repository: the tests **of** Core (`*.Tests` projects) and the shared
test harness **for** every Nordstein product (`Nordstein.Core.Testing`). Both are held to the
foundation bar: a harness bug silently weakens every product's suite, and Core's own tests are
the only safety net the foundation has.

## The coverage bar (Core-specific)

- **Every public type and member is exercised by a test.** If it is public, a consumer will call
  it; if no test calls it, we do not know it works.
- **Every branch of non-trivial logic gets a test**, including the unhappy paths: `null`/empty
  inputs, cancellation observed mid-operation, concurrent callers for anything claiming thread
  safety, disposal, boundary values.
- **Every bug fix starts with a failing regression test** — red first, then the fix.
- Run the **full solution** before claiming done — `dotnet test Nordstein.Core.sln` takes
  seconds; scoped runs are for iterating only, and a scoped green run is never reported as "all
  tests pass".

### The coverage gate (CI)

The owner's floor is **90 % line and 90 % branch coverage for every shipped assembly**, the
test harness `Nordstein.Core.Testing` included. CI's `build` job enforces it after the one test run:

```bash
dotnet test Nordstein.Core.sln --settings tools/coverage.runsettings --collect "XPlat Code Coverage" --results-directory artifacts/coverage
python3 tools/coverage_gate.py --reports artifacts/coverage --floors tools/coverage-floors.json
```

- `tools/coverage.runsettings` instruments `[Nordstein.Core.*]*` except `[*.Tests]*`, and skips
  generated code (`GeneratedCodeAttribute`, `CompilerGeneratedAttribute`) and auto-properties.
- `tools/coverage_gate.py` merges every `coverage.cobertura.xml` under `--reports` per line (an
  assembly appears in the report of every test project that loads it: hits add up, each branch
  condition keeps its best coverage), truncates each percentage to one decimal (89.99 % is 89.9 %)
  and compares it with `tools/coverage-floors.json` (`{"<assembly>": {"line": 90.0, "branch": 90.0}}`).
- It prints `coverage gate: PASS — line N %, branch N %` (or `FAIL`) and one `BELOW`, `NO FLOOR` or
  `NO DATA` line per failure, writes `coverage.json` next to the reports, and exits 0 or 1.
- **Never green on a missing result.** No report file, an unreadable or empty report, unreadable
  floors, a measured assembly without a floor and a floor without coverage all fail.
- A new shipped assembly gets its floor (at least 90.0 for both) in the same change;
  `tools/tests/test_coverage_config.py` fails on a shipped assembly the settings do not measure, on
  a test project they do, and on a missing floor or one below 90. Lowering a floor needs the owner.
- The gate's own tests run in CI's `tooling` job: `python3 -m unittest discover -s tools/tests`.
  Python standard library only.

### Repository checks (CI `tooling` job)

- `python3 -m unittest discover -s tools/tests`: the tests of everything under `tools/` and
  `.claude/hooks/`, including one that runs each check against the live repository.
- `python3 tools/docs_check.py --root .`: every relative link in every Markdown file resolves (the
  file part; anchors are not checked; links in code are not links), and every `docs/*.md` page but
  `docs/README.md` has a row in the `CLAUDE.md` index table. One line per problem, exit 1 on any.
- `.claude/hooks/guards.py edit`, wired in `.claude/settings.json` as a `PreToolUse` hook on
  `Edit|Write|MultiEdit`: denies (exit 2, the reason on stderr) a C# edit that adds a
  `#pragma warning disable`, `#nullable disable`, `[SuppressMessage]` or `[ExcludeFromCodeCoverage]`
  without a `// WHY:` on its line or in the comment block directly above, or that adds a
  null-forgiving `!`, with no exemption. Only what an edit adds counts. It lexes the file, so a `!`
  in a string, a character, a comment, a directive (`#if !DEBUG`), a negation or `!=` is no alarm,
  while the holes of an interpolated string are code; its test runs it over every C# file of the
  repository as a positive control (it must find `Validation.Success`) and a false-alarm check. A
  malformed event exits 1 and never blocks. It catches accidents; review and CI are the backstop.
  Claude Code reads the hook from the project settings of the directory a session starts in, so
  only a session started in the repository (or worktree) root runs it; a session started elsewhere
  that later works in the repository does not (seen with Claude Code 2.1.332, 2026-11-30).
- `.claude/agents/reviewer.md`: the adversarial reviewer for Standard of Care 3, read-only.

## Core principles (non-negotiable, shared across all Nordstein repos)

1. **No shared state between tests.** No system-under-test, fakes, fixtures, or seeded entities
   in instance fields, static fields, or `TestContext.Properties`. Everything a test needs is
   built *inside* the test method from a fresh service provider. A shared service-container
   handle under the opt-in exception in
   [Container-backed tests](#container-backed-tests-rare-deliberate) is infrastructure, not test
   state: it holds no test data and is never a fixture.
2. **No `[TestFixture]`-style helper classes or shared setup objects.** Dependencies are
   configured through **DI + NSubstitute**, not hand-rolled fixture plumbing.
3. **The DI container is the fixture.** A fresh, isolated container (with its own in-memory
   database where storage is involved) is created per `GetServices()` call; `[TestCleanup]`
   disposes it. That is how you get isolation *and* avoid fixture classes at the same time.
4. **Substitute infrastructure, never the domain.** Fake external clients and I/O; use real
   domain entities, real repositories, real in-memory storage.

If you find yourself writing `private readonly Foo foo = Substitute.For<Foo>();` at class scope —
stop; register the substitute in the container instead.

## The harness (`Nordstein.Core.Testing`)

All tests extend `BaseTest<TModule>` (MSTest + AwesomeAssertions + NSubstitute):

```csharp
[TestClass]
public sealed class MyTests : BaseTest<Module>
{
    [TestMethod]
    public async Task GetAsync_AfterAdd_RoundTrips()
    {
        IServiceProvider services = GetServices();

        var repo = services.GetRequiredService<IRepository<ICustomer>>();
        var generator = services.GetRequiredService<IDomainEntityGenerator<ICustomer>>();

        ICustomer entity = await generator.CreateAsync(CancellationToken); // persists
        ICustomer result = await repo.GetAsync(entity.Id, CancellationToken);

        result.Id.Should().Be(entity.Id);
    }
}
```

How it works, and why it is stateless:

- `GetServices(action)` builds a **brand-new Autofac container every call**: it registers
  the harness's own module (`Nordstein.Core.Testing.Internal.Module`), then your `TModule`, then the class-level
  `ConfigureContainer(ContainerBuilder)` override, then the per-call `action`.
- Containers are recorded in `TestContext.Properties` and disposed in `[TestCleanup]` — never
  manage container lifetime yourself. `BuildContainer` (static, not auto-disposed) exists as a
  deliberate last-resort escape hatch for a genuinely expensive `[ClassInitialize]` fixture that
  holds no test data.
- `CancellationToken` is a protected property sourced from `TestContext.CancellationToken`; pass
  it to every async call.
- MSTest creates a new test-class instance per test method, and each test builds its own
  container — there is no state to leak as long as everything stays inside the method.

Two configuration hooks: `ConfigureContainer` applies to every test in the class (use sparingly);
`GetServices(builder => …)` is per-method and is the default choice.

Each test project ships **one `Module : Autofac.Module`** wiring the layer under test plus the
always-needed stubs. That per-project module *is* the shared baseline — there are no other shared
fixtures.

## Substitution toolkit

- `builder.RegisterStub<T>()` registers an NSubstitute fake, optionally with behavior:
  `builder.RegisterStub<IMailClient>(fake => fake.SendAsync(default!, default).ReturnsForAnyArgs(…))`.
  ⚠️ **Scope gotcha:** `RegisterStub` is `InstancePerDependency` — every resolve returns a
  *different* fake, so `Received()` assertions against a freshly resolved stub silently see
  nothing.
- For a fake you must both configure **and assert on**, create it once and
  `builder.RegisterInstance(fake).As<T>()` — same instance for the SUT and the assertion, still
  local to the test method.
- Default to **real in-memory storage** over substituted repositories — it exercises the real
  mappers. Substitute `IRepository<T>` only to test failure handling or isolate from persistence.
- **NSubstitute 6 nullability (no `!` allowed):** `CallInfo.Arg<T>()` returns `T?` — guard with
  `ArgumentNullException.ThrowIfNull(arg)` before feeding it somewhere non-null. `Arg.Is<T>(x => …)`
  predicates are expression trees, so `x is not null` is illegal — use `x != null && …`.
- **Passing `null` to an argument guard (no `null!`):** pass a plain `null` inside
  `#pragma warning disable CS8625 // WHY: …` / `#pragma warning restore CS8625`, scoped to the
  statements that build the guarded calls; a cast such as `((string)null)` also needs `CS8600`.
  Assert outside the pragma. The guard tests in `tools/tests` fail on any `!` outside
  `Validation.Success`.
- Private **static** helper methods taking a `ContainerBuilder` (or building a value object) are
  fine — the rule is *no shared state*, not *no helper methods*.

## Shared fakes

`Nordstein.Core.Testing` ships the fakes every suite otherwise writes again. Use them instead of a
private copy; each is thread-safe where a real test uses it from several threads, and documents
how in its XML docs. Like any fixture, build them **inside the test method** (or in the test
project's `Module`, one per container), never in a field.

| Fake | Namespace | Use it for |
|---|---|---|
| `ManualClock` | `Testing.Time` | "Now" and timers. One instance is both `IClock` and `TimeProvider`: `builder.RegisterInstance(clock).As<IClock>().As<TimeProvider>()`, registered after `Nordstein.Core.Common.Module` (in `GetServices(builder => …)`, or after the module in the test project's `Module`), so it wins over the module's `SystemClock` and `TimeProvider.System`. |
| `ScriptedHttpMessageHandler` | `Testing.Http` | An `HttpClient` that answers from a script: `Respond(status, body)`, `Respond(factory)`, `Throw(exception)`, `TimeOut()`, `Hang()`, `RepeatLast()`; `Requests` and `RemainingSteps` to assert on. |
| `NoNetworkHttpMessageHandler` | `Testing.Http` | Proving code makes **no** outbound call: every send throws `InvalidOperationException` (which transport-failure handling does not catch) and lands in `Attempts`. |
| `RecordingLoggerProvider`, `RecordingLogger<T>` | `Testing.Logging` | Proving what a log line carries, and what it never carries: category, level, event id, rendered message, exception and the structured properties of every entry. |
| `ThrowawayCertificateAuthority` | `Testing.Certificates` | A real TLS server in a test: an in-memory CA that issues short-lived server certificates (`IssueServerCertificate("localhost", "127.0.0.1")`) as `X509Certificate2` and PEM. |

`ManualClock` semantics worth knowing before writing a test with it:

- `Advance(delta)` moves the wall clock and the monotonic timestamp together and fires every timer
  that falls due, **synchronously on the advancing thread**, earliest first; a callback reads the
  instant it was due. `SetUtcNow` forward is the same; backward it is a wall-clock correction that
  leaves timestamps and timers alone, as `TimeProvider.System` does when the system clock is set
  back. Use it to test clock skew.
- Timers fire only inside an advance, never while being created: a zero due time fires on the next
  `Advance(TimeSpan.Zero)`. `Task.Delay(…, clock)`, `CancellationTokenSource(…, clock)` and
  `PeriodicTimer(…, clock)` all run on it.
- A background loop the test does not drive directly: `await clock.WaitForPendingTimerAsync(CancellationToken)`
  to learn it reached its next wait, then `Advance`. Never sleep.

Routing the container's loggers into a `RecordingLoggerProvider`
(`builder.RegisterInstance(provider).As<ILoggerProvider>()`) goes through the container's logger
factory, whose default minimum level is `Information`; for `Debug` and `Trace`, hand the class under
test a `RecordingLogger<T>` instead.

## Architecture fences

A fence is a test that fails the build when a structural rule is broken: a type takes a dependency
it must not, a static helper appears, an internal type sits outside `Internal/`, an assembly calls a
member it must not. `Nordstein.Core.Testing.Fences` holds the generic kit; each product writes its
own fences on top of it.

| Kit member | Scans |
|---|---|
| `assembly.InjectedParameters()`, `assembly.ParametersMentioning(isFenced)`, `type.Mentions(isFenced)` | Every constructor and method parameter, compiler-generated types included, and whether its type reaches a fenced type: through an interface or base type, an element type, a generic argument, a constraint or a delegate signature. |
| `assembly.StaticMembers(isExempt)` | Static members the "no statics" rule forbids: non-private methods and properties (extension methods, operators and accessors allowed), mutable static fields and events, private settable static auto-properties. |
| `assembly.InternalTypesOutsideInternalNamespaces(isExempt)` | Top-level internal types whose namespace does not end in `.Internal`. |
| `assembly.ReferencedMemberNames()`, `assembly.ReferencedTypeNames()` | The metadata reference tables (`Type::Member`, full type names), so a call made only inside an async state machine or a type named only in a `typeof` is found. |
| `SolutionFile`, `SolutionProject` | The projects a `.sln` or `.slnx` lists, their assembly names, `IsTestProject` (name ends in `Tests`) and `LoadAssembly()`, which fails with the remedy when the test project does not reference the project. |

How to write one that can be trusted:

- **Derive the scope from the solution**, never from a hand-kept list: scan
  `new SolutionFile("X.sln", AppContext.BaseDirectory).Projects`, filtered to production projects.
  Pair it with a test that loads each of them (`LoadAssembly`), so a new project the fence's test
  project does not reference fails instead of going unscanned, and one that compares the project
  files on disk with the solution's list.
- **Assert equality with an allowlist**, not "nothing outside it": every scan returns sorted,
  distinct lines, so `Should().Equal(allowlist)` fails on a new offender and on a stale entry.
- **Plant a positive control**: a deliberately violating fixture type in the fence's own test
  project, one per branch of the scan, and a test that the scan of that assembly reports each. A
  scan that silently stopped finding anything fails there first. Name them `Planted…` and never
  delete them; `Nordstein.Core.Testing.Tests/Fences/` holds the kit's own.

### Core's own fence: internal types live in `Internal/`

`Nordstein.Core.Testing.Tests/Fences/InternalNamespaceFenceTests` enforces on every shipped package
(every project of `Nordstein.Core.sln` not named `…Tests`, the harness included) that each
internal type lives in an `Internal/` folder with the matching `.Internal` namespace. Two checks
make the rule: the compiled assemblies keep every top-level internal type in a namespace ending in
`.Internal` (nested types live in their declaring type's file; compiler-generated and file-local
types have no folder of their own), and every source file declares the namespace of its folder
(project name plus folder path). The namespace check is reliable through reflection; the folder
check reads the sources, which is exact in Core because Core declares file-scoped namespaces only.
Together they place every internal type in an `Internal/` folder. A new shipped project fails the
fence until `Nordstein.Core.Testing.Tests` references it.

## Performance budgets

`Nordstein.Core.Testing.Performance` is the dependency-free half of a product's perf suite (the
database, container and query-plan half stays in the product):

- `PerfTestBase<TModule>` — the base of a scenario. Override `OptInVariable` (the product's
  `…_RUN_PERF_TESTS`); its `[TestInitialize]` ends every scenario inconclusive (skipped) unless that
  variable is `1`, so a solution-wide `dotnet test` never runs, and never passes, a perf test.
  Unset, empty or `0` skip; any other value fails the test, so a misspelt opt-in is loud. Never
  gate in a test body: one forgotten call puts a large seed back into every run.
- `Measurement` — the latencies of one scenario (`TimeAsync`, `Record`) and nearest-rank `P50Ms`,
  `P95Ms`, `MaxMs`, `MeanMs`, `Percentile(q)`. A measurement with no samples throws instead of
  reporting zero. Pass a `ManualClock` to its constructor to test timing code deterministically.
- `PerfBudgets` — the committed `perf-budgets.json` (comments allowed, nested groups flattened to
  dotted keys). `ShouldBeAtMostBudget(key, measured, unit)` / `ShouldBeAtLeastBudget` on the base
  class log `BUDGET [key] …` and fail past the budget with a message naming the key, both numbers
  and the file; a key with no budget logs `MEASURE-ONLY` and passes, so a new scenario lands first
  and gets its budget from measured numbers. A malformed file (a string, boolean, null, array,
  negative or non-finite budget, a dotted or empty name, a duplicate key) fails loudly. The base
  class reads the file lazily, behind the gate.
- `OptInGate` — the gate on its own, for any other opt-in suite.

## Naming

```
[Subject]_[Condition]_[ExpectedOutcome]
```

e.g. `LockAsync_WhenCancelled_ThrowsOperationCanceled`, `Map_WithArchivedReferent_StillResolves`.

## Container-backed tests (rare, deliberate)

Substituting a client library asserts how we *call* a driver, never how the server *replies* — a
mocked suite cannot see a wire-format change (a full protocol switch in a Redis client passed a
mocked suite untouched). Where reply parsing or server-side semantics are the thing under test,
start the real service in a throwaway container (Testcontainers):

- Build the container **inside the test method** by default — the no-shared-fixture rule still
  applies.
- Pin the image to the tag the deployed stack actually runs.
- When no container runtime is reachable, `Assert.Inconclusive` (report as skipped) — `dotnet
  test` must never acquire a hard Docker dependency. Provide an environment flag (Proxytrace uses
  `PROXYTRACE_REQUIRE_DOCKER_TESTS`) that flips the skip into a hard failure, and set it in CI so
  the coverage can never be lost silently.
- The skip guard must wrap the builder's `Build()` call, not just `StartAsync` — Testcontainers
  pings the Docker endpoint during `Build()`, so that is where a missing runtime actually throws.
- **Opt-in exception: one shared service container per test process.** A product may start one
  container lazily and share it across a test process only when every condition holds:
  - every test creates its own namespace on the server (a database, a schema, a bucket) from a
    generated name inside the test method, and drops it when the test ends — also when it fails
    or is inconclusive;
  - the server holds no test data between tests: anything shared, such as a template the
    namespaces are cloned from, holds only schema and its bookkeeping;
  - startup is lazy, thread-safe and not bound to one test's cancellation token: a cancelled
    first caller never fails a later one;
  - a startup failure reaches every test through the skip/require policy above, per test;
  - the handle exposes only the per-test namespace's connection details, never the container;
  - tests that act on the server itself or on server-wide objects (roles, tablespaces, server
    configuration) keep their own container.

Default to a mock; a container test is a targeted supplement for what a mock structurally cannot
cover, and it costs seconds, not milliseconds.

### The PostgreSQL harness (`Nordstein.Core.Testing.Postgres`)

An opt-in package ([ADR 0007](adr/0007-opt-in-provider-packages-and-vector-search.md)) that
implements the opt-in exception above for PostgreSQL, condition by condition:

- `PostgresServer` starts one container lazily, on its own `StartTimeout` and never on a caller's
  token. The port binds to `127.0.0.1` and the password is random per start.
- When the host port Docker picked is taken before it is bound ("address already in use", a race
  of rootless Docker), `PostgresServer` starts a fresh container, at most three in all. This also
  covers the Testcontainers helper container. Any other start error is not retried.
- `CreateDatabaseAsync` creates a database named `test_<guid>` for one test; disposing the
  returned `PostgresDatabase` drops it with `WITH (FORCE)`, also after a failed test when the
  test holds it in an `await using`.
- `CreateDatabaseAsync(template, …)` clones from a `PostgresTemplate`: a schema-only database
  that is built once by a callback (typically the product's migrations) and then closed to
  connections.
- A start failure ends each test inconclusive, or fails it when the options' `RequireVariable`
  is `1`. Any other spelling of that variable throws.
- The handle exposes connection strings only, never the container. Statements on whole
  databases run through `psql` inside the container, so the harness references no driver.

A test project keeps its one server in a `static readonly` field of an internal `SharedPostgres`
class: infrastructure, not test state. Core's own PostgreSQL tests
(`Nordstein.Core.Search.Postgres.Tests`, `Nordstein.Core.Testing.Postgres.Tests`) run on the
pinned `pgvector/pgvector:0.8.2-pg17` image and are required in CI through
`NORDSTEIN_CORE_REQUIRE_DOCKER_TESTS=1`. Locally they are skipped without Docker, so a scoped
green run without Docker is never reported as "all tests pass".

## Lessons from the products

Rules a consuming product's suite learned the hard way; they hold for Core's tests too.

- **Never `Assert.Inconclusive` inside an exception filter.** The runtime swallows an exception
  thrown while a `catch (…) when (…)` filter runs: the filter counts as false, the original
  exception propagates, and a test meant to be skipped fails instead. Catch in the body, decide
  there, and rethrow with a bare `throw;` (which keeps the stack trace):

  ```csharp
  catch (Exception exception)
  {
      SkipOrRethrow(exception); // returns only when the runtime is required; else Assert.Inconclusive
      throw;
  }
  ```
- **Gate opt-in suites with an environment variable, never a runsettings filter.** VSTest ANDs a
  runsettings `TestCaseFilter` with the command line's `--filter`, so a filter that excludes perf
  tests silently drops the very tests a `--filter` asks for. Gate in the suite's base class
  `[TestInitialize]`: every test is `Inconclusive` unless `<PRODUCT>_RUN_PERF_TESTS=1`. Never gate
  inside a test body, and load budgets lazily, behind the gate.
- **An inconclusive result is not a pass.** A local green run whose container tests were skipped
  proves nothing about them; CI sets the require flag ([Container-backed tests](#container-backed-tests-rare-deliberate))
  so a skip is red there.
- **Triage before touching code.** Classify a red test from its evidence (the TRX, the logs):
  - a product bug: the behaviour is wrong. Fix the code, keep the test;
  - infrastructure: a registry rate limit, a daemon gone, the network denied. Fix the environment
    and re-run once; never change a test for it;
  - a test bug: it asserts the wrong thing, races, or depends on order or shared state. Fix the
    test and the pattern it copied, and say so in the change.

  Never skip, disable, retry until green, or quarantine a test.
- **Every guard test carries a positive control.** A fence, scan or guard that inspects code (all
  types in `Internal/`, no static state, no suppression) also runs against a planted violation, or
  asserts that it finds a known instance, so a scan that silently matches nothing fails. Never
  delete the planted violation.

## Changing the harness itself

`Nordstein.Core.Testing` is consumed by thousands of tests across the products. Before changing
its behavior (container composition order, cleanup semantics, the in-memory database identity),
ask what every existing test that relies on the current behavior will do — and verify against a
consuming product's suite (source mode makes that a one-build check), not just Core's own.
