# ADR 0002: Architecture fence kit in Core.Testing and the Internal/ fence

- Status: proposed
- Date: 2026-11-27, amended 2026-11-29 ([#79](https://github.com/NordsteinSoftware/Nordstein.Core/issues/79))
- Issue: [#73](https://github.com/NordsteinSoftware/Nordstein.Core/issues/73) (part of #54, ADR 0001 decision 6)

## Context

nordstein-dms guards its architecture with reflection tests ("fences"). The shared scan code is
`Nordstein.Dms.Testing/Fences/FenceScanExtensions.cs`; the fences and their planted positive
controls are in `Nordstein.Dms.Server.Tests/Fences/` (source at `cf146a85`). The scan code mixes
generic walks (constructor and method parameters, static members, type reachability) with dms
policy (`IsAccessContextSource`, `IsRawRepository`, `IsEntityGenerator`, the `Migrations`
exemption). The assembly list comes from `Internal/SolutionProjects.cs`, which hard-codes
`Nordstein.Dms.sln`, the `core/` folder and the kiosk.

dms also has the written rule "every `internal` type lives in an `Internal/` folder with a
matching `.Internal` namespace". No test enforces it. Core follows the same layout
(`Io/Internal/`, `Conversion/Internal/`), with four breaks in shipped assemblies:
`Common/Async/AsyncLock.cs`, `AI/Tools/JsonToolArgument.cs`, `Storage/Transaction.cs` and
`Testing/Module.cs`.

The kit shipped in PR #82 (`c96358b`) before this ADR merged, with a different public API.
Decisions 2 and 3 were amended on 2026-11-29 to record the shipped API, which nordstein-hivemind
already consumes. The first version named `StaticHelpers`, `MisplacedInternalTypes`,
`ReferencedAssembliesMatching`, record types and `UnlistedProjectFiles()`.

Questions: the public API of the kit, how a product names its own fences without Core knowing
its assemblies, and when the four breaks are fixed.

## Decision

1. **The kit is generic mechanics only; the policy stays in the product.** A new namespace
   `Nordstein.Core.Testing.Fences` in the existing `Nordstein.Core.Testing` package. It adds no
   package reference. Every scan takes the policy as an argument: a `Func<Type, bool>` for
   "fenced", namespace prefixes for exemptions. A product writes its fences, allowlists and
   planted controls in its own test project. `IsAccessContextSource`, `IsRawRepository` and
   `IsEntityGenerator` stay in dms.
2. **Public surface** (all extension methods on `FenceScanExtensions`, each scan returns sorted,
   distinct `string[]` lines in ordinal order; exemptions are an optional `Func<Type, bool>`):
   - `InjectedParameters(this Assembly)` returns `IEnumerable<InjectedParameter>`: the
     constructor and method parameters of every non-interface type, nested, compiler-generated
     and static types included. `InjectedParameter` is a public sealed class with `Owner`,
     `Member`, `Parameter` and `ParameterType`. Its `ToString()` is the `Owner.FullName: Display`
     line.
   - `ParametersMentioning(this Assembly, Func<Type, bool> isFenced)` returns the matching
     parameters as lines.
   - `Mentions(this Type, Func<Type, bool> isFenced)` walks interfaces, base types, element types,
     generic arguments and constraints, and delegate `Invoke` signatures. It is cycle-safe.
   - `StaticMembers(this Assembly, Func<Type, bool>? isExempt = null)` lists every non-private
     static method or property that is not an extension method, operator or accessor, every
     static field that is neither `const` nor `readonly` (field-like events included), and
     private settable static auto-properties. Always exempt: compiler-generated types (a `<` in
     the name) and `Coverlet.*`.
   - `InternalTypesOutsideInternalNamespaces(this Assembly, Func<Type, bool>? isExempt = null)`
     returns every top-level non-public type whose namespace does not end in `.Internal`. Exempt
     are `[CompilerGenerated]` types, a `<` in the name (file-local, embedded, anonymous) and
     `Coverlet.*`. Nested types follow their outer type.
   - `ReferencedMemberNames(this Assembly)` (`Type::Member` lines) and
     `ReferencedTypeNames(this Assembly)` (full type names) read the metadata reference tables,
     so a reference made only inside a state machine or a `typeof` is found. The product filters
     the lines. An assembly without a file throws `InvalidOperationException`.
   - `Display(this Type)` gives the C# spelling without namespaces.
3. **The solution-derived assembly list is data, not a rule.** `SolutionFile` is a public sealed
   class. `new SolutionFile(fileName, startDirectory)` finds the file in `startDirectory` or the
   nearest directory above it; a test passes `AppContext.BaseDirectory`. It reads `.sln` and
   `.slnx`. Members: `Path`, `Directory`, and `Projects` (`IReadOnlyList<SolutionProject>`, sorted
   by relative path).
   `SolutionProject` is a public sealed class: `Name`, `RelativePath`, `FullPath`, `Directory`,
   `AssemblyName` (read from the csproj on first use, else the project name), `IsTestProject`
   (name ends in `Tests`), `LoadAssembly()` and `TryLoadAssembly(out Assembly?)`.
   `LoadAssembly()` throws `AssertFailedException` that names the project and the remedy, so an
   unreferenced project fails the fence with a readable message.

   Core knows no project names; the product filters `Projects`. Errors use the BCL type that fits:
   a bad file name throws `ArgumentException`, a missing solution `FileNotFoundException` (names
   the file and the start directory), a malformed `.slnx` or csproj `InvalidDataException`.
   The check that no csproj on disk is missing from the solution is a test in the product
   (Core's is `ProjectFilesOnDisk_AreExactlyTheSolutionsProjects`), not a kit member: which
   folders to skip is the product's layout.
4. **Every fence has a planted positive control.** This is a convention, not an API. Each fence
   test has a sibling test that runs the same scan over a planted violating type in the test
   project's `Fences/Internal/`, and asserts the exact hits. Core's own tests do the same for
   every scan branch.
5. **Core adopts the Internal/ fence for its shipped assemblies.** A new test project,
   `Nordstein.Core.Testing.Tests`, references every packable project. It holds the kit's tests
   and planted controls, plus Core's own fences:
   - Every packable project in `Nordstein.Core.sln` loads in the test host, and no csproj on
     disk is unlisted.
   - `InternalTypesOutsideInternalNamespaces` is empty for every packable assembly, and every
     source file declares the namespace of its folder.

   Test projects are not fenced. They ship nothing, and 13 test files hold internal helpers at
   the project root today. Core does not adopt the static-helper fence: `BaseTest.BuildContainer`
   and other public statics are part of the existing contract.
6. **The four breaks move before the fence lands, in their own PR.** They move into
   `Internal/` with a `.Internal` namespace. All four types are internal, so no public API
   changes. The fence PR then starts green and has no unrelated moves.

## Alternatives considered

- **Port `FenceScanExtensions` as it is.** Rejected. It names dms types and would make Core know
  a product (the One Rule).
- **Attribute-driven fences** (`[Fenced]` on a type, one generic test). Rejected. That puts a
  marker on production types, so the policy leaks into the code it guards. A planted control
  cannot prove an attribute that is missing.
- **NetArchTest or ArchUnitNET.** Rejected for now. Each adds a dependency to every consumer of
  `Core.Testing`. Neither covers the dms parameter-reachability walk (delegates, `IIndex<,>`,
  `Lazy<>`). The walk is about 150 lines that we already own.
- **A separate `Nordstein.Core.Testing.Architecture` package.** Rejected. ADR 0001 decision 2
  allows existing packages only, and the kit needs nothing that `Core.Testing` lacks.
- **Fix the four breaks in the fence PR.** Rejected. The diff would mix moves with new API and be
  harder to review.
- **Rename the shipped kit to the first version of this ADR** (amendment, #79). Rejected. It
  breaks nordstein-hivemind, which vendors Core, for names only. The shipped API also
  generalises better: an exemption predicate instead of prefixes, raw reference lines instead of
  an assembly filter, and BCL exception types that say what went wrong.
- **Fence test projects too.** Deferred. That needs 13 more moves for no consumer-facing gain.
  Revisit it when a test project ships a package.

## Consequences

- New public API in `Nordstein.Core.Testing`: `Fences` namespace, four classes, eight extension
  methods. A minor version bump. XML docs and `docs/testing.md` ("Architecture fences") came in
  the same PR (#82).
- `Nordstein.Core.sln` gains `Nordstein.Core.Testing.Tests`. Adding a packable project without
  listing it fails the build's test run.
- dms (switched off) can drop its copy of the walk and `SolutionProjects` once it consumes the
  release. Its policy predicates stay. No task is written for it now.
- The `.slnx` support is new code with no dms precedent. It needs its own tests: a fixture
  solution in each format.
