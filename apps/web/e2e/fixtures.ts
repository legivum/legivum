import { expect, test as base, type Route } from "@playwright/test";

const applicationOrigin = "http://127.0.0.1:4173";

const account = {
  accountId: "00000000-0000-0000-0000-0000000000a1",
  username: "FirstAdmin",
  isInstanceAdmin: true,
  csrfToken: "csrf-token-value",
} as const;

export interface IdentityController {
  me: "authenticated" | "unauthenticated";
  setupRequired: boolean;
  login: "success" | "invalid";
  setup: "success" | "rejected";
  logoutCsrf: string | null;
}

export interface LibrariesController {
  items: {
    id: string;
    name: string;
    description: string | null;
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

interface BookListItem {
  id: string;
  catalogEntryId: string;
  title: string;
  subtitle: string | null;
  isbn: string | null;
  format: string;
  medium: string;
  authors: string[];
  translators: string[];
  createdAt: string;
}

export interface BooksController {
  itemsByLibrary: Record<string, BookListItem[]>;
  creates: {
    libraryId: string;
    csrf: string | null;
    idempotencyKey: string | null;
    body: AddBookBody;
  }[];
}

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
}>({
  blockExternalRequests: [
    async ({ context }, use) => {
      await context.route(/https?:\/\/.*/, async (route) => {
        const requestOrigin = new URL(route.request().url()).origin;

        if (requestOrigin === applicationOrigin) {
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
        setupRequired: false,
        login: "success",
        setup: "success",
        logoutCsrf: null,
      };

      await page.route("**/api/v1/auth/me", (route) =>
        controller.me === "authenticated"
          ? json(route, 200, account)
          : problem(route, 401, "legivum.identity.unauthorized"),
      );
      await page.route("**/api/v1/setup/status", (route) =>
        json(route, 200, { setupRequired: controller.setupRequired }),
      );
      await page.route("**/api/v1/auth/login", (route) =>
        controller.login === "success"
          ? json(route, 200, account)
          : problem(route, 401, "legivum.identity.unauthorized"),
      );
      await page.route("**/api/v1/setup/complete", (route) =>
        controller.setup === "success"
          ? json(route, 200, account)
          : problem(route, 400, "legivum.identity.setup_invalid"),
      );
      await page.route("**/api/v1/auth/logout", (route) => {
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
        items: [],
        createCsrf: null,
        createIdempotencyKey: null,
      };
      await page.route("**/api/v1/libraries**", async (route) => {
        const request = route.request();
        if (request.method() === "GET") {
          return json(route, 200, {
            items: controller.items,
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
            id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
            name: body.name,
            description: body.description,
            role: "Owner",
            createdAt: "2026-08-11T15:30:00Z",
            joinedAt: "2026-08-11T15:30:00Z",
          };
          controller.items = [created];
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
        itemsByLibrary: {},
        creates: [],
      };
      await page.route("**/api/v1/libraries/*/books**", async (route) => {
        const request = route.request();
        const url = new URL(request.url());
        const match = /^\/api\/v1\/libraries\/([^/]+)\/books$/.exec(
          url.pathname,
        );
        if (match === null) {
          return route.fallback();
        }

        const libraryId = match[1];
        if (request.method() === "GET") {
          return json(route, 200, {
            items: controller.itemsByLibrary[libraryId] ?? [],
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
            title: body.title,
            subtitle: body.subtitle,
            isbn: body.isbn,
            format: body.format,
            medium: body.copyMedium,
            authors: body.authors ?? [],
            translators: body.translators ?? [],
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
});

export { expect };
