import { expect, test as base, type Route, type Page } from "@playwright/test";

import type { components } from "../src/shared/api/generated/schema";

type PullPage = components["schemas"]["LibraryPullResponse"];

const applicationOrigins = [
  "http://127.0.0.1:4173",
  // The project "chromium-home-network", see playwright.config.ts.
  "http://casaos.local:4173",
];

const account = {
  accountId: "00000000-0000-0000-0000-0000000000a1",
  username: "FirstAdmin",
  isInstanceAdmin: true,
  csrfToken: "csrf-token-value",
} as const;

export interface IdentityController {
  me: "authenticated" | "unauthenticated" | "unreachable";
  account: {
    accountId: string;
    username: string;
    isInstanceAdmin: boolean;
    csrfToken: string;
  };
  logout: "success" | "unreachable";
  /** Session requests in the order the server would see them. */
  requests: string[];
  setupRequired: boolean;
  login: "success" | "invalid";
  setup: "success" | "rejected";
  logoutCsrf: string | null;
}

export interface LibrariesController {
  available: boolean;
  items: {
    id: string;
    name: string;
    description: string | null;
    isVisibleOnProfile?: boolean;
    role: string;
    createdAt: string;
    joinedAt: string;
  }[];
  createCsrf: string | null;
  createIdempotencyKey: string | null;
}

interface AddBookBody {
  title: string;
  subtitle: string | null;
  isbn: string | null;
  authors: string[] | null;
  translators: string[] | null;
  format: string;
  copyMedium: string;
}

interface UpdateBookMetadataBody {
  expectedRevision: number;
  title: string;
  subtitle: string | null;
  isbn: string | null;
  authors: string[] | null;
  translators: string[] | null;
}

interface BookListItem {
  id: string;
  catalogEntryId: string;
  workId: string;
  title: string;
  subtitle: string | null;
  isbn: string | null;
  format: string;
  medium: string;
  scope: string;
  sharedEditionId: string | null;
  authors: string[];
  translators: string[];
  state: "Active" | "Archived";
  hideFromPublic?: boolean;
  revision: number;
  createdAt: string;
}

export interface BooksController {
  available: boolean;
  itemsByLibrary: Record<string, BookListItem[]>;
  creates: {
    libraryId: string;
    csrf: string | null;
    idempotencyKey: string | null;
    body: AddBookBody;
  }[];
}

interface SharedEdition {
  sharedEditionId: string;
  workId: string;
  title: string;
  subtitle: string | null;
  isbn: string | null;
  format: string;
  authors: string[];
  translators: string[];
}

export interface CatalogController {
  editions: SharedEdition[];
  searches: string[];
  promotions: {
    libraryId: string;
    catalogEntryId: string;
    csrf: string | null;
  }[];
  reuses: {
    libraryId: string;
    csrf: string | null;
    idempotencyKey: string | null;
    body: { sharedEditionId: string; copyMedium: string };
  }[];
  metadataUpdates: {
    libraryId: string;
    catalogEntryId: string;
    csrf: string | null;
    body: UpdateBookMetadataBody;
  }[];
  covers: Record<
    string,
    { revision: number; bytes: Buffer | null; design?: string | null }
  >;
}

const compatibleMedia: Record<string, readonly string[]> = {
  Print: ["Physical"],
  EBook: ["Digital"],
  Audiobook: ["Physical", "Digital"],
};

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? "application/problem+json" : "application/json",
    headers: { "cache-control": "no-store" },
    body: JSON.stringify(body),
  });
}

function problem(route: Route, status: number, code: string) {
  return json(route, status, { status, code, traceId: "trace-e2e" });
}

export const test = base.extend<{
  blockExternalRequests: boolean;
  identity: IdentityController;
  libraries: LibrariesController;
  books: BooksController;
  catalog: CatalogController;
}>({
  blockExternalRequests: [
    async ({ context }, use) => {
      await context.route(/https?:\/\/.*/, async (route) => {
        const requestOrigin = new URL(route.request().url()).origin;

        if (applicationOrigins.includes(requestOrigin)) {
          await route.continue();
          return;
        }

        await route.abort("blockedbyclient");
      });

      await use(true);
    },
    { auto: true },
  ],
  identity: [
    async ({ page }, use) => {
      const controller: IdentityController = {
        me: "authenticated",
        account: { ...account },
        logout: "success",
        requests: [],
        setupRequired: false,
        login: "success",
        setup: "success",
        logoutCsrf: null,
      };

      await page.route("**/api/v1/auth/me", (route) => {
        controller.requests.push("me");
        if (controller.me === "unreachable")
          return route.abort("internetdisconnected");
        return controller.me === "authenticated"
          ? json(route, 200, controller.account)
          : problem(route, 401, "legivum.identity.unauthorized");
      });
      await page.route("**/api/v1/setup/status", (route) =>
        json(route, 200, {
          setupRequired: controller.setupRequired,
          acceptsCode: false,
        }),
      );
      await page.route("**/api/v1/auth/login", (route) => {
        controller.requests.push("login");
        return controller.login === "success"
          ? json(route, 200, controller.account)
          : problem(route, 401, "legivum.identity.unauthorized");
      });
      await page.route("**/api/v1/setup/complete", (route) =>
        controller.setup === "success"
          ? json(route, 200, controller.account)
          : problem(route, 400, "legivum.identity.setup_invalid"),
      );
      await page.route("**/api/v1/auth/logout", (route) => {
        controller.requests.push("logout");
        if (controller.logout === "unreachable")
          return route.abort("internetdisconnected");
        controller.logoutCsrf =
          route.request().headers()["x-csrf-token"] ?? null;
        return route.fulfill({ status: 204 });
      });

      await use(controller);
    },
    { auto: true },
  ],
  libraries: [
    async ({ page }, use) => {
      const controller: LibrariesController = {
        available: true,
        items: [],
        createCsrf: null,
        createIdempotencyKey: null,
      };
      // This in-memory journal belongs only to the fixture. Production cursors
      // remain opaque to the client and authorization comes from the server.
      const rows = new Map<string, PullPage["items"][number]>();
      const cursors = new Map<string, bigint>();
      let version = 0n;
      await page.route("**/api/v1/sync/libraries**", (route) => {
        if (!controller.available) return route.abort("internetdisconnected");
        const current = new Map(
          controller.items.map((item) => [
            item.id,
            {
              ...item,
              isVisibleOnProfile: item.isVisibleOnProfile ?? false,
            },
          ]),
        );
        for (const [id, library] of current) {
          const previous = rows.get(id);
          if (
            previous?.state !== "Upserted" ||
            JSON.stringify(previous.library) !== JSON.stringify(library)
          ) {
            version += 1n;
            rows.set(id, {
              libraryId: id,
              version: version.toString(),
              state: "Upserted",
              library,
            });
          }
        }
        for (const [id, row] of rows) {
          if (!current.has(id) && row.state !== "Removed") {
            version += 1n;
            rows.set(id, {
              libraryId: id,
              version: version.toString(),
              state: "Removed",
            });
          }
        }
        const cursor = new URL(route.request().url()).searchParams.get(
          "cursor",
        );
        const after = cursor === null ? 0n : cursors.get(cursor);
        if (after === undefined)
          return problem(route, 410, "legivum.sync.cursor_stale");
        const pending = [...rows.values()]
          .filter((row) =>
            cursor === null
              ? row.state === "Upserted"
              : BigInt(row.version) > after,
          )
          .sort((a, b) => (BigInt(a.version) < BigInt(b.version) ? -1 : 1));
        if (cursor === null && pending.length > 100)
          throw new Error(
            "Large baseline tests must provide a paged feed fixture.",
          );
        const items = pending.slice(0, 100);
        const hasMore = cursor === null || pending.length > items.length;
        const nextCursor = `fixture_${crypto.randomUUID()}`;
        cursors.set(
          nextCursor,
          cursor === null
            ? 0n
            : BigInt(items.at(-1)?.version ?? after.toString()),
        );
        const response: PullPage = {
          phase: cursor === null ? "Baseline" : "Changes",
          items,
          nextCursor,
          hasMore,
          offlineAccessExpiresAt: hasMore
            ? null
            : new Date(Date.now() + 30 * 86_400_000).toISOString(),
        };
        return json(route, 200, response);
      });
      await page.route("**/api/v1/libraries**", async (route) => {
        const request = route.request();
        if (!controller.available) {
          return route.abort("internetdisconnected");
        }
        const single = /^\/api\/v1\/libraries\/([^/]+)$/.exec(
          new URL(request.url()).pathname,
        );
        if (request.method() === "GET" && single !== null) {
          const library = controller.items.find(
            (item) => item.id === single[1],
          );
          return library === undefined
            ? problem(route, 404, "legivum.libraries.not_found")
            : json(route, 200, {
                ...library,
                isVisibleOnProfile: library.isVisibleOnProfile ?? false,
              });
        }
        if (request.method() === "GET") {
          return json(route, 200, {
            items: controller.items.map((item) => ({
              ...item,
              isVisibleOnProfile: item.isVisibleOnProfile ?? false,
            })),
            nextCursor: null,
          });
        }
        if (request.method() === "POST") {
          controller.createCsrf = request.headers()["x-csrf-token"] ?? null;
          controller.createIdempotencyKey =
            request.headers()["idempotency-key"] ?? null;
          const body = request.postDataJSON() as {
            name: string;
            description: string | null;
          };
          const created = {
            id: `01989d56-e1db-7d8f-8f38-4f4b5ec04de${(
              7 + controller.items.length
            ).toString(16)}`,
            name: body.name,
            description: body.description,
            role: "Owner",
            createdAt: "2026-08-11T15:30:00Z",
            joinedAt: "2026-08-11T15:30:00Z",
          };
          controller.items = [...controller.items, created];
          return json(route, 201, created);
        }
        return problem(route, 405, "legivum.method_not_allowed");
      });

      await use(controller);
    },
    { auto: true },
  ],
  books: [
    async ({ page }, use) => {
      const controller: BooksController = {
        available: true,
        itemsByLibrary: {},
        creates: [],
      };
      // The signed-in home lists readings in progress.
      await page.route("**/api/v1/readings", (route) =>
        route.request().method() === "GET"
          ? json(route, 200, { items: [], nextCursor: null })
          : route.fallback(),
      );
      await page.route("**/api/v1/reading-states**", (route) =>
        json(route, 200, { items: [] }),
      );
      await page.route("**/api/v1/works/*/reading-notes", (route) =>
        json(route, 200, { items: [] }),
      );
      await page.route("**/api/v1/to-read", (route) =>
        json(route, 200, { revision: 0, items: [] }),
      );
      await page.route("**/api/v1/to-read/works", (route) =>
        json(route, 200, { works: [], recentlyFinished: [] }),
      );
      await page.route("**/api/v1/libraries/*/categories", (route) =>
        json(route, 200, { items: [] }),
      );
      await page.route(
        "**/api/v1/libraries/*/catalog-entries/*/categories",
        (route) => json(route, 200, { items: [] }),
      );
      await page.route("**/api/v1/reading-goals/*", (route) =>
        json(route, 200, {
          year: Number(route.request().url().split("/").at(-1)),
          targetBooks: null,
          finishedBooks: 0,
          revision: null,
        }),
      );
      await page.route("**/api/v1/reading-sessions**", (route) =>
        json(route, 200, { active: null, items: [], nextCursor: null }),
      );
      await page.route("**/api/v1/libraries/*/books**", async (route) => {
        const request = route.request();
        if (!controller.available) {
          return route.abort("internetdisconnected");
        }
        const url = new URL(request.url());
        const match = /^\/api\/v1\/libraries\/([^/]+)\/books$/.exec(
          url.pathname,
        );
        if (match === null) {
          return route.fallback();
        }

        const libraryId = match[1];
        if (request.method() === "GET") {
          const requestedState = url.searchParams.get("state") ?? "Active";
          return json(route, 200, {
            items: (controller.itemsByLibrary[libraryId] ?? [])
              .filter((item) => item.state === requestedState)
              .map((item) => ({
                ...item,
                hideFromPublic: item.hideFromPublic ?? false,
                canEditMetadata: item.scope === "Local",
              })),
            nextCursor: null,
          });
        }
        if (request.method() === "POST") {
          const body = request.postDataJSON() as AddBookBody;
          controller.creates.push({
            libraryId,
            csrf: request.headers()["x-csrf-token"] ?? null,
            idempotencyKey: request.headers()["idempotency-key"] ?? null,
            body,
          });
          const ordinal = controller.creates.length;
          const item: BookListItem = {
            id: `01989d56-e1db-7d8f-8f38-${ordinal.toString().padStart(12, "0")}`,
            catalogEntryId: `01989d56-e1db-7d8f-9f38-${ordinal.toString().padStart(12, "0")}`,
            workId: `01989d56-e1db-7d8f-af38-${ordinal.toString().padStart(12, "0")}`,
            title: body.title,
            subtitle: body.subtitle,
            isbn: body.isbn,
            format: body.format,
            medium: body.copyMedium,
            scope: "Local",
            sharedEditionId: null,
            authors: body.authors ?? [],
            translators: body.translators ?? [],
            state: "Active",
            hideFromPublic: false,
            revision: 1,
            createdAt: `2026-08-13T15:30:0${String(ordinal)}Z`,
          };
          controller.itemsByLibrary[libraryId] = [
            item,
            ...(controller.itemsByLibrary[libraryId] ?? []),
          ];
          return json(route, 201, {
            id: item.id,
            libraryId,
            catalogEntryId: item.catalogEntryId,
            format: item.format,
            medium: item.medium,
            state: "Active",
            createdAt: item.createdAt,
          });
        }
        return problem(route, 405, "legivum.method_not_allowed");
      });

      await use(controller);
    },
    { auto: true },
  ],
  // Registered after `libraries` and `books` so its narrower catalog routes win
  // over their broader library globs.
  catalog: [
    async ({ page, libraries, books, browserName }, use) => {
      void libraries;
      if (browserName === "webkit") {
        // WebKit transmits File bodies, but its interception protocol does not
        // expose their bytes. Materialize only cover requests inside the test
        // browser so the route fixture still validates the actual payload.
        await page.addInitScript(() => {
          const originalFetch = window.fetch.bind(window);
          window.fetch = async (input, init) => {
            const request = new Request(input, init);
            if (
              request.method === "PUT" &&
              /^\/api\/v1\/libraries\/[^/]+\/catalog-entries\/[^/]+\/cover$/.test(
                new URL(request.url).pathname,
              )
            ) {
              return originalFetch(
                new Request(request, { body: await request.arrayBuffer() }),
              );
            }
            return originalFetch(request);
          };
        });
      }
      const controller: CatalogController = {
        editions: [],
        searches: [],
        promotions: [],
        reuses: [],
        metadataUpdates: [],
        covers: {},
      };

      await page.route("**/api/v1/catalog/editions**", (route) => {
        const query = (
          new URL(route.request().url()).searchParams.get("query") ?? ""
        ).trim();
        controller.searches.push(query);
        const needle = query.toLowerCase();
        return json(route, 200, {
          items: controller.editions.filter(
            (edition) =>
              edition.title.toLowerCase().includes(needle) ||
              edition.isbn === query,
          ),
        });
      });

      await page.route(
        "**/api/v1/libraries/*/catalog-entries/*",
        async (route) => {
          const request = route.request();
          const match =
            /^\/api\/v1\/libraries\/([^/]+)\/catalog-entries\/([^/]+)$/.exec(
              new URL(request.url()).pathname,
            );
          if (match === null) return route.fallback();
          const [, libraryId, catalogEntryId] = match;
          const item = (books.itemsByLibrary[libraryId] ?? []).find(
            (candidate) => candidate.catalogEntryId === catalogEntryId,
          );
          if (item === undefined || item.scope === "Shared") {
            return problem(route, 404, "legivum.catalog.entry_not_found");
          }
          const response = {
            catalogEntryId,
            editionId: `01989d56-e1db-7d8f-df38-${catalogEntryId.slice(-12)}`,
            workId: item.workId,
            revision: item.revision,
            title: item.title,
            titleLanguage: null,
            originalTitle: null,
            originalTitleLanguage: null,
            subtitle: item.subtitle,
            editionLanguage: null,
            publisher: null,
            publicationYear: null,
            editionNumber: null,
            editionStatement: null,
            isbn: item.isbn,
            pageCount: null,
            durationSeconds: null,
            authors: item.authors,
            translators: item.translators,
            format: item.format,
          };
          if (request.method() === "GET") return json(route, 200, response);
          if (request.method() !== "PUT") return route.fallback();
          const body = request.postDataJSON() as UpdateBookMetadataBody;
          controller.metadataUpdates.push({
            libraryId,
            catalogEntryId,
            csrf: request.headers()["x-csrf-token"] ?? null,
            body,
          });
          Object.assign(item, {
            title: body.title,
            subtitle: body.subtitle,
            isbn: body.isbn,
            authors: body.authors ?? [],
            translators: body.translators ?? [],
            revision: item.revision + 1,
          });
          return json(route, 200, {
            ...response,
            revision: item.revision,
            title: item.title,
            subtitle: item.subtitle,
            isbn: item.isbn,
            authors: item.authors,
            translators: item.translators,
          });
        },
      );

      await page.route(
        "**/api/v1/libraries/*/catalog-entries/*/cover**",
        async (route) => {
          const request = route.request();
          const url = new URL(request.url());
          const match =
            /^\/api\/v1\/libraries\/([^/]+)\/catalog-entries\/([^/]+)\/cover(\/content|\/design)?$/.exec(
              url.pathname,
            );
          if (match === null) return route.fallback();
          const [, libraryId, catalogEntryId] = match;
          const isContent = url.pathname.endsWith("/content");
          const isDesign = url.pathname.endsWith("/design");
          const item = (books.itemsByLibrary[libraryId] ?? []).find(
            (candidate) => candidate.catalogEntryId === catalogEntryId,
          );
          if (item === undefined)
            return problem(route, 404, "legivum.media.cover_not_found");
          const key = `${libraryId}/${catalogEntryId}`;
          const cover = controller.covers[key] ?? { revision: 0, bytes: null };
          const canEdit = libraries.items.some(
            (library) =>
              library.id === libraryId &&
              ["Owner", "Admin", "Editor"].includes(library.role),
          );
          if (request.method() === "GET") {
            if (!isContent) {
              return json(route, 200, {
                revision: cover.revision,
                present: cover.bytes !== null,
                canEdit,
                width: cover.bytes === null ? null : 1,
                height: cover.bytes === null ? null : 1,
                design: cover.design ?? null,
              });
            }
            return cover.bytes === null
              ? problem(route, 404, "legivum.media.cover_not_found")
              : route.fulfill({
                  status: 200,
                  contentType: "image/jpeg",
                  headers: { "cache-control": "no-store" },
                  body: cover.bytes,
                });
          }
          if (!canEdit)
            return problem(route, 403, "legivum.media.cover_forbidden");
          if (
            Number(url.searchParams.get("expectedRevision")) !== cover.revision
          ) {
            return problem(route, 409, "legivum.media.cover_conflict");
          }
          if (request.method() === "PUT" && isDesign) {
            const { design } = request.postDataJSON() as {
              design: string | null;
            };
            controller.covers[key] = {
              ...cover,
              revision: cover.revision + 1,
              design,
            };
            // The book list reports the chosen design, as the API does.
            Object.assign(item, { coverDesign: design });
            return json(route, 200, {
              revision: cover.revision + 1,
              present: cover.bytes !== null,
              design,
            });
          }
          if (request.method() === "PUT" && !isContent) {
            const bytes = request.postDataBuffer();
            if (bytes === null)
              return problem(route, 422, "legivum.media.cover_invalid");
            controller.covers[key] = {
              ...cover,
              revision: cover.revision + 1,
              bytes,
            };
            return json(route, 200, {
              revision: cover.revision + 1,
              present: true,
            });
          }
          if (request.method() === "DELETE" && !isContent) {
            controller.covers[key] = {
              ...cover,
              revision: cover.revision + 1,
              bytes: null,
            };
            return json(route, 200, {
              revision: cover.revision + 1,
              present: false,
            });
          }
          return problem(route, 405, "legivum.method_not_allowed");
        },
      );

      await page.route(
        "**/api/v1/libraries/*/catalog-entries/*/promote",
        (route) => {
          const request = route.request();
          const match =
            /^\/api\/v1\/libraries\/([^/]+)\/catalog-entries\/([^/]+)\/promote$/.exec(
              new URL(request.url()).pathname,
            );
          if (match === null || request.method() !== "POST") {
            return route.fallback();
          }
          const [, libraryId, catalogEntryId] = match;
          controller.promotions.push({
            libraryId,
            catalogEntryId,
            csrf: request.headers()["x-csrf-token"] ?? null,
          });
          const item = (books.itemsByLibrary[libraryId] ?? []).find(
            (candidate) => candidate.catalogEntryId === catalogEntryId,
          );
          if (item === undefined) {
            return problem(route, 404, "legivum.catalog.entry_not_found");
          }
          if (item.sharedEditionId !== null) {
            return json(route, 200, {
              catalogEntryId,
              sharedEditionId: item.sharedEditionId,
              sharedWorkId: `01989d56-e1db-7d8f-af38-${catalogEntryId.slice(-12)}`,
            });
          }
          const ordinal = controller.editions.length + 1;
          const sharedEditionId = `01989d56-e1db-7d8f-9f39-${ordinal.toString().padStart(12, "0")}`;
          controller.editions = [
            ...controller.editions,
            {
              sharedEditionId,
              workId: item.workId,
              title: item.title,
              subtitle: item.subtitle,
              isbn: item.isbn,
              format: item.format,
              authors: item.authors,
              translators: item.translators,
            },
          ];
          books.itemsByLibrary[libraryId] = (
            books.itemsByLibrary[libraryId] ?? []
          ).map((candidate) =>
            candidate.catalogEntryId === catalogEntryId
              ? { ...candidate, sharedEditionId }
              : candidate,
          );
          return json(route, 201, {
            catalogEntryId,
            sharedEditionId,
            sharedWorkId: `01989d56-e1db-7d8f-af38-${ordinal.toString().padStart(12, "0")}`,
          });
        },
      );

      await page.route("**/api/v1/libraries/*/books/from-shared", (route) => {
        const request = route.request();
        const match =
          /^\/api\/v1\/libraries\/([^/]+)\/books\/from-shared$/.exec(
            new URL(request.url()).pathname,
          );
        if (match === null || request.method() !== "POST") {
          return route.fallback();
        }
        const libraryId = match[1];
        const body = request.postDataJSON() as {
          sharedEditionId: string;
          copyMedium: string;
        };
        controller.reuses.push({
          libraryId,
          csrf: request.headers()["x-csrf-token"] ?? null,
          idempotencyKey: request.headers()["idempotency-key"] ?? null,
          body,
        });
        const edition = controller.editions.find(
          (candidate) => candidate.sharedEditionId === body.sharedEditionId,
        );
        if (edition === undefined) {
          return problem(
            route,
            404,
            "legivum.catalog.shared_edition_not_found",
          );
        }
        if (
          !(compatibleMedia[edition.format] ?? []).includes(body.copyMedium)
        ) {
          return problem(route, 400, "legivum.libraries.book_request_invalid");
        }
        const ordinal = controller.reuses.length;
        const item: BookListItem = {
          id: `01989d56-e1db-7d8f-bf38-${ordinal.toString().padStart(12, "0")}`,
          catalogEntryId: `01989d56-e1db-7d8f-cf38-${ordinal.toString().padStart(12, "0")}`,
          workId: edition.workId,
          title: edition.title,
          subtitle: edition.subtitle,
          isbn: edition.isbn,
          format: edition.format,
          medium: body.copyMedium,
          scope: "Shared",
          sharedEditionId: edition.sharedEditionId,
          authors: edition.authors,
          translators: edition.translators,
          state: "Active",
          revision: 1,
          createdAt: `2026-08-13T16:30:0${String(ordinal)}Z`,
        };
        books.itemsByLibrary[libraryId] = [
          item,
          ...(books.itemsByLibrary[libraryId] ?? []),
        ];
        return json(route, 201, {
          id: item.id,
          libraryId,
          catalogEntryId: item.catalogEntryId,
          format: item.format,
          medium: item.medium,
          state: "Active",
          createdAt: item.createdAt,
        });
      });

      await use(controller);
    },
    { auto: true },
  ],
});

/** Wait for committed authority, rather than racing the mandatory catch-up. */
export async function waitForLibrarySync(page: Page): Promise<void> {
  await expect
    .poll(() =>
      page.evaluate(async (accountId) => {
        for (const info of await indexedDB.databases()) {
          if (!info.name?.startsWith("legivum-offline-")) continue;
          const db = await new Promise<IDBDatabase>((resolve, reject) => {
            const request = indexedDB.open(info.name ?? "");
            request.onsuccess = () => {
              resolve(request.result);
            };
            request.onerror = () => {
              reject(
                request.error ?? new Error("IndexedDB fixture request failed."),
              );
            };
          });
          try {
            if (!db.objectStoreNames.contains("librarySync")) continue;
            const transaction = db.transaction(
              ["metadata", "librarySync"],
              "readonly",
            );
            const read = (table: string, key: string): Promise<unknown> =>
              new Promise((resolve, reject) => {
                const request = transaction.objectStore(table).get(key);
                request.onsuccess = () => {
                  resolve(request.result);
                };
                request.onerror = () => {
                  reject(
                    request.error ??
                      new Error("IndexedDB fixture request failed."),
                  );
                };
              });
            const [scope, checkpoint] = await Promise.all([
              read("metadata", "scope"),
              read("librarySync", "libraries"),
            ]);
            if (
              scope &&
              typeof scope === "object" &&
              "accountId" in scope &&
              scope.accountId === accountId &&
              checkpoint &&
              typeof checkpoint === "object" &&
              "hasMore" in checkpoint &&
              !checkpoint.hasMore &&
              "offlineAccessExpiresAt" in checkpoint &&
              typeof checkpoint.offlineAccessExpiresAt === "string" &&
              Date.parse(checkpoint.offlineAccessExpiresAt) > Date.now()
            )
              return true;
          } finally {
            db.close();
          }
        }
        return false;
      }, account.accountId),
    )
    .toBe(true);
}

export { expect };
