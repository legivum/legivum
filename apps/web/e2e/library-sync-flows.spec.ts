import type { Page, Route } from "@playwright/test";
import type { components } from "../src/shared/api/generated/schema";
import { expect, test, waitForLibrarySync } from "./fixtures";
import { openBookActions } from "./ui";

type PullPage = components["schemas"]["LibraryPullResponse"];
interface FixtureCheckpoint {
  cursor: string;
  phase: PullPage["phase"];
  hasMore: boolean;
  offlineAccessExpiresAt: string | null;
}
const library = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
  name: "Private reading shelf",
  description: null,
  isVisibleOnProfile: false,
  role: "Owner",
  createdAt: "2026-08-11T15:30:00Z",
  joinedAt: "2026-08-11T15:30:00Z",
};
function baseline(name = library.name): PullPage {
  return {
    phase: "Baseline",
    items: [
      {
        libraryId: library.id,
        version: "1",
        state: "Upserted",
        library: { ...library, name },
      },
    ],
    nextCursor: "script_baseline",
    hasMore: true,
    offlineAccessExpiresAt: null,
  };
}
function caughtUp(): PullPage {
  return {
    phase: "Changes",
    items: [],
    nextCursor: "script_caught_up",
    hasMore: false,
    offlineAccessExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
  };
}
function fulfill(route: Route, body: PullPage) {
  return route.fulfill({
    status: 200,
    contentType: "application/json",
    headers: { "cache-control": "no-store" },
    body: JSON.stringify(body),
  });
}
function barrier() {
  let resolve: () => void = () => undefined;
  const promise = new Promise<void>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}
async function localState(page: Page) {
  return page.evaluate(async () => {
    const info = (await indexedDB.databases()).find((entry) =>
      entry.name?.startsWith("legivum-offline-"),
    );
    if (!info?.name) throw new Error("Missing fixture partition.");
    const db = await new Promise<IDBDatabase>((resolve, reject) => {
      const request = indexedDB.open(info.name ?? "");
      request.onsuccess = () => {
        resolve(request.result);
      };
      request.onerror = () => {
        reject(request.error ?? new Error("IndexedDB fixture request failed."));
      };
    });
    try {
      const tables = [
        "librarySync",
        "librarySyncItems",
        "books",
        "bookPages",
        "readingProgressOutbox",
        "intakeDrafts",
      ];
      const transaction = db.transaction(tables, "readonly");
      const read = (table: string): Promise<unknown[]> =>
        new Promise((resolve, reject) => {
          const request = transaction.objectStore(table).getAll();
          request.onsuccess = () => {
            resolve(request.result as unknown[]);
          };
          request.onerror = () => {
            reject(
              request.error ?? new Error("IndexedDB fixture request failed."),
            );
          };
        });
      const [checkpoints, libraries, books, bookPages, pending, drafts] =
        await Promise.all(tables.map(read));
      return {
        checkpoint: checkpoints[0] as FixtureCheckpoint,
        libraries,
        books,
        bookPages,
        pending,
        drafts,
      };
    } finally {
      db.close();
    }
  });
}

test("publishes a mounted offline list only after mandatory catch-up", async ({
  page,
  libraries,
}) => {
  libraries.available = false;
  const entered = barrier();
  const release = barrier();
  await page.route("**/api/v1/sync/libraries**", async (route) => {
    const cursor = new URL(route.request().url()).searchParams.get("cursor");
    if (cursor === null) return fulfill(route, baseline());
    entered.resolve();
    await release.promise;
    return fulfill(route, caughtUp());
  });
  try {
    await page.goto("/libraries");
    await entered.promise;
    await expect(
      page.getByRole("heading", {
        name: "No saved libraries are available offline",
      }),
    ).toBeVisible();
    await expect(page.getByRole("heading", { name: library.name })).toHaveCount(
      0,
    );
    expect(
      (await localState(page)).checkpoint.offlineAccessExpiresAt,
    ).toBeNull();
    release.resolve();
    await expect(page.getByText("Offline saved copy")).toBeVisible();
    await expect(
      page.getByRole("heading", { name: library.name }),
    ).toBeVisible();
    await expect(
      page.getByRole("heading", { name: "Create a library" }),
    ).toHaveCount(0);
  } finally {
    release.resolve();
  }
});

test("resumes the committed opaque cursor after an online authenticated reload", async ({
  page,
  libraries,
}) => {
  libraries.items = [library];
  await page.goto("/libraries");
  await waitForLibrarySync(page);
  const saved = (await localState(page)).checkpoint;
  const request = page.waitForRequest(
    (request) => new URL(request.url()).pathname === "/api/v1/sync/libraries",
  );
  await page.reload();
  expect(new URL((await request).url()).searchParams.get("cursor")).toBe(
    saved.cursor,
  );
  await expect(page.getByRole("heading", { name: library.name })).toBeVisible();
  await expect
    .poll(async () => (await localState(page)).checkpoint.cursor)
    .not.toBe(saved.cursor);
  expect((await localState(page)).checkpoint.phase).toBe("Changes");
});

test("removes a mounted offline book list and its private header after membership removal", async ({
  page,
  libraries,
  books,
}) => {
  libraries.items = [library];
  books.itemsByLibrary[library.id] = [
    {
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
      catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
      workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
      title: "Private cached book",
      subtitle: null,
      isbn: null,
      format: "Print",
      medium: "Physical",
      scope: "Local",
      sharedEditionId: null,
      authors: [],
      translators: [],
      state: "Active",
      revision: 1,
      createdAt: library.createdAt,
    },
  ];
  await page.goto("/libraries");
  await waitForLibrarySync(page);
  await page.getByRole("link", { name: library.name, exact: true }).click();
  await expect(
    page.getByRole("article", { name: "Private cached book" }),
  ).toBeVisible();
  await expect.poll(async () => (await localState(page)).books.length).toBe(1);
  books.available = false;
  await page.getByRole("button", { name: "Archived" }).click();
  await page.getByRole("button", { name: "Active", exact: true }).click();
  await expect(page.getByText("Offline saved copy")).toBeVisible();
  await expect(
    page.getByRole("heading", { name: library.name, exact: true }),
  ).toBeVisible();
  libraries.items = [];
  await page.evaluate(() => window.dispatchEvent(new Event("focus")));
  await expect(
    page.getByRole("article", { name: "Private cached book" }),
  ).toHaveCount(0);
  await expect(
    page.getByRole("heading", { name: library.name, exact: true }),
  ).toHaveCount(0);
  await expect(
    page.getByRole("heading", { name: "No saved books are available offline" }),
  ).toBeVisible();
  const state = await localState(page);
  expect(state.books).toEqual([]);
  expect(state.bookPages).toEqual([]);
  expect(state.libraries).toEqual([]);
});

test("keeps an open cover editor while a background sync refreshes the list", async ({
  page,
  libraries,
  books,
}) => {
  libraries.items = [library];
  books.itemsByLibrary[library.id] = [
    {
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
      catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
      workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
      title: "The Republic",
      subtitle: null,
      isbn: null,
      format: "Print",
      medium: "Physical",
      scope: "Local",
      sharedEditionId: null,
      authors: [],
      translators: [],
      state: "Active",
      revision: 1,
      createdAt: library.createdAt,
    },
  ];
  const synced = barrier();
  const refreshing = barrier();
  const answered = barrier();
  await page.route("**/api/v1/sync/libraries**", async (route) => {
    const cursor = new URL(route.request().url()).searchParams.get("cursor");
    if (cursor === null) return fulfill(route, baseline());
    await synced.promise;
    return fulfill(route, { ...caughtUp(), items: baseline().items });
  });
  let editing = false;
  await page.route("**/api/v1/libraries/*/books**", async (route) => {
    if (editing) {
      refreshing.resolve();
      await answered.promise;
    }
    return route.fallback();
  });
  try {
    await page.goto(`/libraries/${library.id}/books`);
    const card = await openBookActions(page, "The Republic");
    await card.getByRole("menuitem", { name: "Change cover" }).click();
    const design = page.getByRole("button", { name: "Teal" });
    await design.click();
    editing = true;
    synced.resolve();
    await refreshing.promise;
    // The list is being read again; what is being edited stays.
    await expect(design).toHaveAttribute("aria-pressed", "true");
    await expect(card).toHaveCount(1);
    answered.resolve();
    await expect(design).toHaveAttribute("aria-pressed", "true");
  } finally {
    synced.resolve();
    answered.resolve();
  }
});

test("preserves pending operation and intake identities during a mounted stale-cursor resync", async ({
  page,
  libraries,
}) => {
  libraries.items = [library];
  await page.goto("/libraries");
  await waitForLibrarySync(page);
  await page.evaluate(async (libraryId) => {
    const name = (await indexedDB.databases()).find((info) =>
      info.name?.startsWith("legivum-offline-"),
    )?.name;
    if (!name) throw new Error("Missing fixture partition.");
    const db = await new Promise<IDBDatabase>((resolve, reject) => {
      const request = indexedDB.open(name);
      request.onsuccess = () => {
        resolve(request.result);
      };
      request.onerror = () => {
        reject(request.error ?? new Error("IndexedDB fixture request failed."));
      };
    });
    try {
      await new Promise<void>((resolve, reject) => {
        const transaction = db.transaction(
          ["readingProgressOutbox", "intakeDrafts"],
          "readwrite",
        );
        const at = Date.now();
        transaction.objectStore("readingProgressOutbox").put({
          operationId: "01989d56-e1db-7d8f-8f38-4f4b5ec04d11",
          readingId: "fixture-reading",
          readingAttemptId: "fixture-attempt",
          expectedRevision: "9007199254740993",
          unit: "Page",
          value: 14,
          observedAt: null,
          createdAt: at,
          state: "Pending",
          attemptCount: 0,
          nextAttemptAt: at + 86_400_000,
          failureCode: null,
          leaseOwner: null,
          leaseExpiresAt: 0,
        });
        transaction.objectStore("intakeDrafts").put({
          id: "01989d56-e1db-7d8f-8f38-4f4b5ec04d12",
          version: 1,
          libraryId,
          idempotencyKey: "01989d56-e1db-7d8f-8f38-4f4b5ec04d13",
          source: "Manual",
          status: "Ready",
          failureKind: null,
          createdAt: at,
          updatedAt: at,
          book: {
            title: "Personal pending draft",
            authors: [],
            translators: [],
            isbn: null,
            format: "Print",
            copyMedium: "Physical",
            hideFromPublic: false,
            locationId: null,
          },
        });
        transaction.oncomplete = () => {
          resolve();
        };
        transaction.onerror = () => {
          reject(
            transaction.error ??
              new Error("IndexedDB fixture transaction failed."),
          );
        };
        transaction.onabort = () => {
          reject(
            transaction.error ??
              new Error("IndexedDB fixture transaction failed."),
          );
        };
      });
    } finally {
      db.close();
    }
  }, library.id);
  const before = await localState(page);
  const entered = barrier();
  const release = barrier();
  let stale = 0;
  await page.route("**/api/v1/sync/libraries**", async (route) => {
    const cursor = new URL(route.request().url()).searchParams.get("cursor");
    if (cursor === before.checkpoint.cursor) {
      stale += 1;
      return route.fulfill({
        status: 410,
        contentType: "application/problem+json",
        body: JSON.stringify({ code: "legivum.sync.cursor_stale" }),
      });
    }
    if (cursor === null)
      return fulfill(route, baseline("Restored current shelf"));
    entered.resolve();
    await release.promise;
    return fulfill(route, caughtUp());
  });
  libraries.available = false;
  try {
    await page.evaluate(() => window.dispatchEvent(new Event("focus")));
    await entered.promise;
    await expect(page.getByRole("heading", { name: library.name })).toHaveCount(
      0,
    );
    expect(
      (await localState(page)).checkpoint.offlineAccessExpiresAt,
    ).toBeNull();
    release.resolve();
    await expect(
      page.getByRole("heading", { name: "Restored current shelf" }),
    ).toBeVisible();
    const after = await localState(page);
    expect(stale).toBe(1);
    expect(after.pending).toEqual(before.pending);
    expect(after.drafts).toEqual(before.drafts);
    expect(after.checkpoint.hasMore).toBe(false);
  } finally {
    release.resolve();
  }
});

test("closes a mounted offline list when focus observes an expired lease", async ({
  page,
  context,
  libraries,
}) => {
  // Install the clock before the session captures its Date.now dependency.
  await page.clock.setFixedTime(new Date());
  libraries.items = [library];
  await page.goto("/libraries");
  await waitForLibrarySync(page);
  libraries.available = false;
  await context.setOffline(true);
  await expect(page.getByText("Offline saved copy")).toBeVisible();
  await expect(page.getByRole("heading", { name: library.name })).toBeVisible();
  await page.clock.setFixedTime(new Date(Date.now() + 31 * 86_400_000));
  await page.evaluate(() => window.dispatchEvent(new Event("focus")));
  await expect(page.getByRole("heading", { name: library.name })).toHaveCount(
    0,
  );
  await expect(
    page.getByRole("heading", {
      name: "No saved libraries are available offline",
    }),
  ).toBeVisible();
});

test("does not expose a previous account's snapshot after authentication changes", async ({
  page,
  libraries,
}) => {
  libraries.items = [library];
  await page.goto("/libraries");
  await waitForLibrarySync(page);
  await expect(page.getByRole("heading", { name: library.name })).toBeVisible();
  const previous = await localState(page);
  await page.route("**/api/v1/auth/me", (route) =>
    route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        accountId: "00000000-0000-0000-0000-0000000000b2",
        username: "SecondAccount",
        isInstanceAdmin: false,
        csrfToken: "fixture-second-account-csrf",
      }),
    }),
  );
  libraries.available = false;
  await page.reload();
  await expect(
    page.getByRole("heading", {
      name: "No saved libraries are available offline",
    }),
  ).toBeVisible();
  await expect(page.getByRole("heading", { name: library.name })).toHaveCount(
    0,
  );
  const scopes = await page.evaluate(async () => {
    const result: unknown[] = [];
    for (const info of await indexedDB.databases()) {
      const name = info.name;
      if (!name?.startsWith("legivum-offline-")) continue;
      const db = await new Promise<IDBDatabase>((resolve, reject) => {
        const request = indexedDB.open(name);
        request.onsuccess = () => {
          resolve(request.result);
        };
        request.onerror = () => {
          reject(
            request.error ?? new Error("Could not inspect fixture partition."),
          );
        };
      });
      try {
        const transaction = db.transaction(
          ["metadata", "librarySyncItems"],
          "readonly",
        );
        const read = (table: string): Promise<unknown[]> =>
          new Promise((resolve, reject) => {
            const request = transaction.objectStore(table).getAll();
            request.onsuccess = () => {
              resolve(request.result as unknown[]);
            };
            request.onerror = () => {
              reject(
                request.error ?? new Error("Could not read fixture partition."),
              );
            };
          });
        const [metadata, items] = await Promise.all([
          read("metadata"),
          read("librarySyncItems"),
        ]);
        result.push({ metadata: metadata[0], items });
      } finally {
        db.close();
      }
    }
    return result;
  });
  expect(scopes).toHaveLength(2);
  expect(scopes).toContainEqual({
    metadata: expect.objectContaining({
      accountId: "00000000-0000-0000-0000-0000000000a1",
    }),
    items: previous.libraries,
  });
  expect(scopes).toContainEqual({
    metadata: expect.objectContaining({
      accountId: "00000000-0000-0000-0000-0000000000b2",
    }),
    items: [],
  });
});
