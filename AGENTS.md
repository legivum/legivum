# Legivum contributor and agent contract

This file is the canonical starting point for humans and AI agents working in
this repository. Provider-specific files may point here, but they do not
override or duplicate these rules.

## Before making changes

1. Read the issue or work item and identify one verifiable outcome.
2. Read the closest README, architecture note, and existing implementation.
3. Confirm dependencies, allowed paths, shared/generated files, and risk.
4. Do not invent product behavior to fill an unresolved requirement.
5. Inspect the working tree and preserve unrelated user or agent changes.

If a task is not executable without a product or security decision, report the
exact blocker. Do not hide the gap behind a generic abstraction or placeholder
implementation.

## Architecture invariants

- The backend is a pragmatic modular monolith.
- Module internals follow clean dependency direction and vertical slices.
- Commands and queries are distinct where their behavior differs; this is
  lightweight CQRS, not separate databases or event sourcing by default.
- PostgreSQL is the source of truth. Modules own their schemas while one
  ordered migration chain and one application DbContext are used.
- A module must not access another module's entities, repositories, DbSets, or
  infrastructure types.
- Cross-module writes use an explicit contract or a durable integration event.
- Reliable asynchronous side effects require a transactional outbox.
- Generic repositories and generic CRUD services are prohibited.
- The host is a composition root and contains no business rules.
- Unused future modules, projects, and compatibility shims are not created.

## Common changes

[docs/change-recipes.md](docs/change-recipes.md) lists the steps for a table, an
endpoint, a book field, texts and a screen, with the places that are easy to
forget. Add to it when a change taught you something the next person needs.

## Engineering expectations

- Prefer the smallest correct vertical slice and domain language over
  framework-oriented folders.
- Keep public contracts separate from domain and persistence models.
- Use default-deny authorization. Search, list, count, and aggregate queries
  must include authorization in the query itself.
- Use bounded pagination and projection-first, no-tracking reads.
- Carry cancellation through all I/O and make retries, concurrency, and
  idempotency explicit.
- Enforce durable invariants in PostgreSQL as well as application code.
- Do not log secrets, credentials, request bodies, or user-authored content.
- Keep frontend state ownership explicit and TypeScript strict.
- Build responsive, keyboard-accessible interfaces targeting WCAG 2.2 AA.
  Web UI work follows [docs/ui-guidelines.md](docs/ui-guidelines.md).
- Add a dependency only for a concrete need and pin it through the repository's
  package management.

Before the first usable Base release, remove unused legacy paths instead of
preserving hypothetical compatibility. After real persistent data or a
supported public contract exists, use migrations, versioning, deprecation, and
expand-migrate-contract changes.

## Validation

Use the canonical commands documented in [docs/commands.md](docs/commands.md).
Unix callers use `./scripts/legivum`; PowerShell callers use
`./scripts/legivum.ps1`. CI must call the same semantic command surface and
must not reimplement hidden alternatives. A successful compile alone is not
completion.

During development, run focused file, project, or package checks for the changed
behavior. Run the work item's canonical checkpoint when the step is complete,
and its final `verify-work-item WORK-ITEM-ID` gate when the feature is ready for
merge. Record the artifact path. Do not rerun unchanged expensive checks solely
because documentation or commit metadata changed; new failures or relevant
source, dependency, or environment changes require fresh evidence. Focused runs
must never be reported as full-suite or CI success.

Low-risk documentation and isolated changes may use self-review and a concise
scope/result/checks/remaining-work record. High-risk authorization, privacy,
schema, upload, and recovery changes retain independent review and the required
merge checks. Preserve user data and unrelated work throughout.

Match evidence to risk:

- pure invariant: unit test;
- PostgreSQL, EF Core, constraint, or transaction: real PostgreSQL integration;
- HTTP authorization and serialization: API integration;
- frontend behavior: browser component test;
- critical user journey: Playwright;
- module boundary: architecture test;
- public API or event: compatibility/contract test;
- latency or throughput: measured benchmark or k6 scenario.

Test negative authorization, validation, conflict/concurrency, and
retry/idempotency behavior when relevant. Do not conceal flaky tests with
blind retries.

For visual changes, provide deterministic states for narrow and wide
viewports, light and dark themes, loading, empty, error, offline, and
permission states as applicable. Automated screenshots are evidence; they do
not replace required product approval.

## Git and handoff

- Keep branches short-lived and commits focused.
- Use English imperative commit and pull request titles.
- Do not mix unrelated refactors, dependency upgrades, or formatter churn.
- Do not hand-edit generated files.
- Call out API, schema, migration, security, privacy, and performance impact in
  the pull request.
- Record checks that were actually run and any remaining risk.
- Never commit secrets, private planning material, personal data, or local
  absolute paths.

The public repository must remain independently buildable and understandable.
It must not depend on private planning repositories, private package feeds, or
an agent's conversation history.
