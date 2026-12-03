# Nordstein.Core docs

Developer documentation for the shared, product-agnostic Nordstein.Core packages. Start with the
repository's [`CLAUDE.md`](../CLAUDE.md) — it states the standard of care this repository is held
to and indexes these pages by task.

| Doc | Covers |
|-----|--------|
| [`architecture.md`](architecture.md) | Package layering and dependency rules, the seam shapes that keep Core product-agnostic, Autofac module/discovery conventions, hosting (`AddResilientBackgroundServices`, `BackgroundService` vs `IHostedService`), and how consumers reference Core (source vs package mode). |
| [`code-style.md`](code-style.md) | C# style rules and key conventions — warnings-as-errors, the no-`!` rule, `internal` by default, `DateTimeOffset`, XML-doc requirements, `IAsyncLock` concurrency rules. |
| [`cryptography.md`](cryptography.md) | `Nordstein.Core.Common.Cryptography` — the chunked AES-256-GCM stream codec (`IAeadStreamCodec`), the AEAD key wrap (`IAeadKeyWrap`), the caller-owns-the-header seam, and the CSPRNG-not-`IRandom` rule; password hashing (`IPasswordHasher`: PBKDF2-HMAC-SHA256 PHC strings, the rehash signal, strict parsing). |
| [`security.md`](security.md) | `Nordstein.Core.Common.Security` — the credential primitives (login lockout, secret token format, password policy, dummy verify, password generator) and the master key ring: key file custody, the canary and the fail-closed load. |
| [`io.md`](io.md) | `Nordstein.Core.Common.Io` — durable atomic file publishing (`IDurableFilePublisher`), directory flushing (`IDirectorySync`), durable directory creation (`CreateDurably`), exclusive lock files (`IExclusiveFileLock`), filesystem capability probing (`IFilesystemProbe`), mode-checked secret-file loading (`ISecretFileLoader`) and real-path, case- and normalization-insensitive "must not be inside" checks (`IPathContainment`), with the durability scope and the Windows degrade story. |
| [`values.md`](values.md) | `Nordstein.Core.Common` value helpers — `CulturalValueParser` (numbers and dates re-read under a declared separator pair and date order, refusing anything the format does not explain) and `CanonicalJson` (sorted, compact JSON for stable hashes). |
| [`tabular.md`](tabular.md) | `Nordstein.Core.Common.Tabular` — `ICsvReader` (encoding and delimiter detection, lenient RFC 4180 records), `ICsvRowWriter` (RFC 4180 rows, refusing unencodable fields) and `SpreadsheetNumberFormatExtensions` (built-in number formats 0–49 in a culture, locale tags). |
| [`text.md`](text.md) | `Nordstein.Core.Common.Text` — the text normalizer with its raw-to-normalized offset maps, the structure-aware chunker and Markdown renderer over structure markers, quote folding with exact-once matching, storable text and the shared strict UTF-8 encoding. |
| [`settings.md`](settings.md) | `Nordstein.Core.Common.Settings` — setting attributes, the registry, naming, value checks and template resolution. |
| [`events.md`](events.md) | `Nordstein.Core.Common.Events` — the in-process event hub, its filters, bounded replay and the slow-subscriber policy. |
| [`diagnostics.md`](diagnostics.md) | `Nordstein.Core.Common.Diagnostics` — the request-timing accumulator and its names; its EF Core feed is in [`storage.md`](storage.md). |
| [`actors.md`](actors.md) | `Nordstein.Core.Common.Actors` — the actor seam: `IActorContext`, `Actor` and the system actor, who supplies it, and the rules for an implementation. |
| [`modules.md`](modules.md) | `Nordstein.Core.Common.Modules` — business modules: the one declaration (`BusinessModule`), the permanent key, the catalogue and what stops the boot, `UseDomain` and `UseStorage`, one context for all modules, a schema per module, no foreign key across modules. |
| [`tenancy.md`](tenancy.md) | `Nordstein.Core.Common.Tenancy` — the tenant scope: `BeginTenantScope`, `InstancePerTenant`, the three levels (container, tenant, unit of work), what is per tenant in Core, and what a deployment of several tenants does itself. |
| [`domain.md`](domain.md) | `Nordstein.Core.Domain` — entity/object contracts, the factory-delegate pattern, generators, repositories/transactions, FK and soft-delete (archive) conventions, and the five-file pattern products build on top. |
| [`storage.md`](storage.md) | `Nordstein.Core.Storage` and `Nordstein.Core.Storage.Postgres` — the EF Core storage foundation: `NordsteinDbContext`, the generic repositories, the ambient-transaction seam, the reference-data cache, migrations at startup, the PostgreSQL set-up, and how a product consumes them. |
| [`validation.md`](validation.md) | The validation helpers, the `Validation.Success` rationale (the one sanctioned `!`), and the bar for adding new checks. |
| [`licensing.md`](licensing.md) | `Nordstein.Core.Licensing` — the generic license engine (JWT verification, snapshot, server check) and the product seams (`ILicenseTierPolicy`, `LicensingConfiguration`). |
| [`ai.md`](ai.md) | `Nordstein.Core.AI` — the AI/agent foundation: messages, tools, prompts, completions, the versionless `IAgent` and `IModelClient` contracts, structured output parsing, and the product seams. |
| [`search.md`](search.md) | `Nordstein.Core.Search` and `Nordstein.Core.Search.Postgres` — the index contract, the bound schema identity, write-then-embed, the facet filter, and the pgvector and `tsvector` statement with reciprocal rank fusion. |
| [`workflows.md`](workflows.md) | `Nordstein.Core.Workflows` — the workflow kernel: a DAG of typed nodes with data references, the validator, and the deterministic interpreter with its step journal, suspend and resume. |
| [`adr/`](adr/) | Architecture decision records: one numbered file per decision, with context, decision, alternatives and consequences. Start with [`0001`](adr/0001-port-generic-code-from-nordstein-dms.md), how code from nordstein-dms is ported into Core, and [`0008`](adr/0008-core-as-the-platform-for-large-business-applications.md), where Core is heading: the platform for large business applications. |
| [`testing.md`](testing.md) | The coverage bar for Core, the `BaseTest<TModule>` harness and its stateless-container principles, substitution patterns, container-backed tests, and the care required when changing the harness itself. |
| [`product-playbook.md`](product-playbook.md) | The transferable practices for building a *consuming product*: docs-as-part-of-change, the VitePress user manual (+ automated screenshots), scoped test running, Playwright e2e over the real Docker stack, i18n, perf budgets, CI shape, releasing. |
| [`dependencies.md`](dependencies.md) | The package bar a new dependency meets (stricter than a product's), the Dependabot cooldown, and CI actions pinned by commit SHA. |

See also [`../PUBLISHING.md`](../PUBLISHING.md) for how Core is packaged and published, and — in the
consuming product — `docs/code-reuse.md` for how a product references Core (source vs package mode) and
what remains to be extracted.
