# Architecture boundaries

Legivum is a pragmatic modular monolith. It ships as one backend by default,
while business capabilities own explicit module boundaries. Clean Architecture
is applied inside each module; it is not represented by solution-wide
`Domain`, `Application`, `Infrastructure`, and `Api` projects.

No product module exists during the M0 foundation milestone. Empty module
projects and speculative domain types are intentionally not created. The
architecture checks discover modules when real vertical slices add them.

## Backend layout

A product module lives under `src/Modules/<Module>` and normally uses one
implementation assembly:

```text
Contracts/       narrow cross-module command, query, and event contracts
Domain/          entities, value objects, aggregates, and business rules
Features/        use-case-oriented application slices
Infrastructure/  EF configuration, SQL, providers, and adapters
Endpoints/       HTTP transport validation and application mapping
ModuleRegistration.cs
```

The dependency direction is:

```text
Host or Migrator -> Modules -> BuildingBlocks
Module A -> Module B.Contracts
Infrastructure -> Features and Domain
Endpoints -> Features and Contracts
```

`BuildingBlocks` contains reusable technical primitives, not business-domain
rules. A module implementation remains internal unless a deliberately narrow
registration, endpoint-mapping, or contract surface must be public.

## Enforced backend rules

The .NET architecture project reads production project references and parses
C# with Roslyn. It reports stable rule IDs for:

- disallowed production project-reference directions and cycles;
- module source outside the D-109 layer folders or allowed root entry points;
- ASP.NET Core, EF Core, or Npgsql dependencies in module Domain source;
- references to another module outside its `Contracts` namespace;
- Host or Migrator references to a module's internal implementation namespaces;
- Domain, Infrastructure, EF Core, or provider access from Endpoints;
- Domain, Infrastructure, framework, or provider types leaking into Contracts;
- global using directives that could hide a forbidden layer dependency;
- generic repository or generic CRUD service declarations;
- EF entity configurations outside the owning module's Infrastructure layer,
  or duplicate configurations for the same module entity.

Comments and string literals are not treated as dependencies. Architecture
exceptions are not suppressed in source: they require an explicit architecture
decision and a reviewed policy change.

The first real module will establish its PostgreSQL schema naming convention.
At that point its work item must extend the EF ownership check to enforce that
concrete convention; M0 does not invent an unused schema constant.

## Frontend layout

The React application uses feature modules rather than mirroring backend
assemblies:

```text
src/app/                 composition, routing, providers, and shell
src/modules/<feature>/   feature routes, components, and use-case UI
src/shared/              genuine cross-feature API, UI, i18n, and platform code
src/offline/             local projection, outbox, and sync orchestration
```

A feature may use another feature only through that feature's root barrel
(`modules/<feature>` or `modules/<feature>/index`). Relative, supported `@/` or
`~/` root aliases, static, re-exported, and dynamic imports are parsed with the
pinned TypeScript compiler. `shared` source cannot depend on a feature module;
`app` and `offline` composition can use only feature barrels.
An import into another feature's component, route, hook, or other internal path
fails `frontend.cross-module-deep-import`.

## Running the checks

Run both backend and frontend checks through the canonical command:

```bash
./scripts/legivum test-architecture
```

PowerShell uses `./scripts/legivum.ps1 test-architecture`. Both targets are
required. A missing .NET project or frontend package script is a failure, not a
skip. The command writes the normal verification summary with separate
`dotnet-test-architecture` and `frontend-test-architecture` steps.

Every policy family has a negative fixture that proves a representative
violation is rejected even before a production module exists. New boundaries
must add a passing example and a negative canary in the same change.

Architecture checks complement domain, integration, authorization, migration,
and performance tests; they do not replace them.
