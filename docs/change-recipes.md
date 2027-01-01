# Change recipes

The steps of changes that come up often, with the places that are easy to
forget. [AGENTS.md](../AGENTS.md) has the rules, [architecture.md](architecture.md)
the boundaries and [commands.md](commands.md) the canonical checks.

## A new worktree

```bash
git worktree add -b work/NAME .worktrees/NAME origin/main
cd .worktrees/NAME
corepack pnpm install --frozen-lockfile
dotnet restore
```

Without `dotnet restore`, `format-check` reports missing types in projects you never
built. That is not a formatting problem.

## Focused checks

```bash
# One part of the web app; browser tests do not need the server.
corepack pnpm --filter @legivum/web exec vitest run src/modules/reading
corepack pnpm --filter @legivum/web run typecheck
corepack pnpm --filter @legivum/web run lint

# One journey at phone size.
corepack pnpm --filter @legivum/web exec playwright test reading-flows --project=chromium-narrow

# One .NET test class. `dotnet test FOLDER` does not work here.
dotnet build tests/Legivum.Api.IntegrationTests
dotnet test --no-build --project tests/Legivum.Api.IntegrationTests -- --filter-class '*WorkRating*'
```

A change to the local store (`src/offline`) needs its journeys in all three browsers:
`playwright test library-sync offline` without `--project`. WebKit gives up on some
IndexedDB queries that Chromium answers.

Run browser tests on their own. Beside database tests they can lose their browser
and fail for no reason of yours.

## A new table

1. The entity in the module's `Domain`, its `IEntityTypeConfiguration` in
   `Infrastructure`, and the configuration in the module's
   `...ModelConfiguration`. Name the keys, checks and indexes. A limit in code is
   also a check in the database.
2. A foreign key to another module's table must be listed in
   `tests/Legivum.Architecture.Tests/Policy/CSharpArchitecturePolicy.cs`. Often a plain
   ID is enough: ratings and reading goals have no foreign key.
3. The migration:

   ```bash
   dotnet tool restore
   dotnet build src/Legivum.Host
   dotnet dotnet-ef migrations add AddThing \
     --project src/BuildingBlocks/Legivum.BuildingBlocks.csproj \
     --startup-project src/Legivum.Host \
     --output-dir Persistence/Migrations
   ```

   Remove the byte order mark the tool writes at the start of its files; the other
   sources have none. Read the migration: it must do only what you meant.

4. Raise `ExpectedMigrationCount` in `MigrationRunnerTests`, and add the table and its
   indexes to the module's schema test (`CatalogSchemaTests`, `LibrariesSchemaTests`,
   `ReadingSchemaTests` and so on).
5. Run **all** of `tests/Legivum.Persistence.IntegrationTests`, not only the new
   test. Other tests list tables as well.

Two branches that each add a migration conflict in the model snapshot. Cut the
second from the first, or remove and add its migration again after merging.

## A new endpoint

1. Contracts in `Contracts`, the use case in `Features`, mapping only in `Endpoints`.
   The host may not use a module's internal namespaces.
2. Add the operation's name to the lists in
   `src/Legivum.Host/Http/OpenApiContractPolicy.cs`: one for operations that need a
   session, one for those that need the `X-CSRF-Token` header. Limits of request
   fields belong there too.
3. `corepack pnpm generate:api`, then build the API tests again: they compare with a
   copy of the contract in their output folder. Do this after merging `main` as well:
   Git can write a new schema twice without reporting a conflict.
4. A write the client may repeat after a lost answer must not happen twice. Let
   the client choose the ID, or ask for an idempotency key, and ask for the
   expected revision when something is replaced.
5. The API test covers another account, a missing CSRF token, no session, a stale
   revision and values just outside the limits.

## Open an endpoint to access keys

Every endpoint refuses access keys until it carries
`.WithMetadata(new AccessKeyOpening(...))` with all permissions it takes.

1. Look at every field of its answer. A note, a place or anything else with a
   permission of its own must not be in it: most answers of the app are too rich, so
   the endpoints under `/api/v1/programs` have small answers of their own
   (`ProgramContracts.cs`).
2. A change takes room from `ChangeAllowance` and leaves an audit entry in the same
   save, through a contract such as `IAssistantReadings`.
3. Add the endpoint to the list in `AccessKeyApiIntegrationTests` and its fields to the
   test of its answer. A test walks over all endpoints and fails for one that is open
   but not listed.
4. Describe it in [api.md](api.md). The OpenAPI document reads the permissions itself.

Accounts, members, invitations, keys, passwords, the export of everything, restoring
and permanent deletion stay closed.

## A change that several modules store

One module leads and owns the transaction. The others offer a contract whose
`Stage...` methods add to the shared `DbContext` and leave `SaveChanges` to the caller;
`ILibraryBookImporter`, `IReadingImporter` and `IToReadImporter` are examples. Then all
of it is stored or nothing.

If the same input can come twice, make the ID from it with `DerivedId`. The
second time finds the first record, without a table that remembers what was done.
Never change what an ID is made from: earlier records would look new.

After a failed row call `ChangeTracker.Clear()`, or the next row stores it again.

An import can be undone (`BookImportUndoService`), which depends on two things:

- What an import adds must be named in `BookImportRow`, or the undo does not know it.
- A new way to change or use a book must be visible to the `Inspect...` methods:
  the record's revision or `updated_at` moves, or the undo looks for the new record. A
  table that points to a copy, a book or a reading needs such a look and a case in
  `BookImportUndoIntegrationTests`. Otherwise the undo fails on the foreign key or, without
  one, takes away a book somebody uses.

## A library copied from a phone

A phone without a server can copy its libraries to one with the ordinary endpoints.
Three things exist for that:

- `phoneCopyId` marks a library as made by such a copying. It cannot be set later, and
  nothing else can be taken back.
- `addedAt` of a book, `writtenAt` of a note and `PUT /readings/{id}/times` keep the
  original times. Send the times of a reading last: every change moves them. A time in the
  future counts as now.
- `POST /libraries/{id}/take-back` (`LibraryTakeBackService`) removes the library again.
  The client names each record with the revision its copying left it at. What is not named,
  or stands at another revision, stays with its book.

What the undo of an import needs holds here as well: a table that points to a book or a new
way to use one must be visible to `CopiedLibraryRemover`, `CopiedReadingRemover` or
`CopiedToReadReader`, with a case in `LibraryTakeBackUseIntegrationTests`. A record the
copying can make also belongs in `CopiedLibraryRecords`.

## Another file format for the import

A reader in `apps/web/src/modules/import/files` turns the file into a `BookList`
(`bookList.ts`) with its own `source` name. The questions, the comparison and the server do
not know the format. Take only what the file says: a value that can be read in
two ways is left out and named in `leftOut`.

## A new field of a book

An edition's detail passes through many layers. Follow an existing one:

```bash
git grep -n -i publicationPlace -- src apps/web/src tests
```

- The request fingerprint in `ManualBookDraft` writes a new field only when it is
  given. Requests sent before an update then still match.
- Drafts saved on a device before the field existed have no such property. Keep it
  optional in `offline/localDataStore.ts` and check it in `dexieLocalDataStore.ts`.
- The generated OpenAPI file and client change too (`corepack pnpm generate:api`).

## Texts

Every text is in `apps/web/src/shared/i18n/texts/en.ts` and `tr.ts`; add it to both.
Only the language in use is fetched. Tests that render a screen create their own
instance with `createAppI18n`.

## A new language

1. Copy `texts/en.ts` in `apps/web/src/shared/i18n` to `texts/CODE.ts` and translate
   it. Begin and end the file as `tr.ts` does: its type makes sure that no text is
   missing.
2. Add the code to `supportedLanguages` in `languagePreference.ts`.
3. Run `corepack pnpm --filter @legivum/web run typecheck`. It names the other places:
   the list of files in `i18n.ts`, the name of the language in `LanguageSwitcher.tsx`,
   and the names of the subjects in `modules/libraries/commonSubjects.ts`.
4. Look at the main screens at 390 px width; long words are what breaks them.

You can send a part first as a draft and ask about texts whose use is not clear.

## A new screen

- A page few people open is loaded lazily in `app/router.ts`, as the pages for names
  and categories are. `corepack pnpm run build` in `apps/web` checks the size budgets.
- A new request on a page that exists needs a handler in the tests that show the page:
  the defaults in `src/test/mocks/apiWorker.ts` for component tests, and
  `e2e/fixtures.ts` for journeys. An unanswered request fails the test.
- Look at 390 px width in Turkish, light and dark. Turkish labels are longer.
- Anything that pushes the to-read list down on the Reading page can put its handles
  under the tab bar, and dragging fails at phone size. The `to-read-flows` journey
  notices.
- On a phone without a server the page must work too, or not be shown; see
  [phone-only.md](phone-only.md).
- Something that needs the server must have an answer for being offline. The error
  for that is a `TypeError`; see [offline.md](offline.md).
- The link in an `.item-row__title` covers its whole row. Use the class only inside
  `.item-row--link`; elsewhere the link covers the page and nothing below it can be
  pressed. Component tests do not notice, a journey does.
- What touches an edge of the screen uses the `--safe-*` and `--edge-*` names in
  `theme.css`, so that it stays clear of a phone's camera and bars.

## A home network without encryption

Legivum also runs at addresses such as `http://casaos.local:8095`. Browsers trust
`127.0.0.1` but not those, and leave out `crypto.randomUUID`, `crypto.subtle`,
`navigator.clipboard`, Web Locks, service workers and the live camera. So a feature that
works while you develop can do nothing there. Use the functions in
`apps/web/src/shared/platform`; the linter refuses the first three. The project
`chromium-home-network` runs the journeys at such an address:

```bash
corepack pnpm --filter @legivum/web exec playwright test --project=chromium-home-network
```

## A file for the reader

`shared/platform/saveFile.ts` saves a file or opens the device's share window, in
browsers and in the Android app, whose web view can do neither. Ask `canShareFile`
before offering to share: at an address without encryption only saving works. Have the
file ready before the button is pressed, because browsers open the share window only
right after a press.

## The Android app

CI does not build it. After changing `apps/web/android` or what it calls, build it
yourself with JDK 21:

```bash
cd apps/web
corepack pnpm run android:build:debug
```

A plugin that opens another screen must take large values out of its call first
(`FileSavePlugin` does): Capacitor stores the call with the app's state, and Android
ends an app whose state is too large. Try it with a file of a few hundred kilobytes.

The app runs from web view 111 on (`minWebViewVersion` in `capacitor.config.ts`), and
phones without updates keep an old one. What came later needs another way: popovers came
with 114, `AbortSignal.any` with 116. An emulator with Android 14 as it was delivered has
version 113. Look at the pictures: a part that fails quietly still looks finished to a
script.

An XML comment with two dashes in it is enough to break the build.
