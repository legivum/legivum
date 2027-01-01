import Dexie from "dexie";
import { afterEach, describe, expect, it, vi } from "vitest";

import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import type {
  IntakeDraftV1,
  LibraryPullPage,
  LocalDataStore,
} from "./localDataStore";
import { waitingChange } from "./offlineSessionTestSupport";

const accountId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de6";
const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const otherLibraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de8";
const now = Date.parse("2026-11-14T12:00:00Z");
const scope = { accountId, instanceOrigin: "https://library.example" };
const names: string[] = [];
const stores: LocalDataStore[] = [];
const library = {
  id: libraryId,
  name: "Shelf",
  description: null,
  isVisibleOnProfile: false,
  role: "Owner",
  createdAt: "2026-01-01T00:00:00Z",
  joinedAt: "2026-01-01T00:00:00Z",
};
const operation = {
  operationId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
  readingId: "reading",
  readingAttemptId: "attempt",
  expectedRevision: "9007199254740993",
  unit: "Page" as const,
  value: 14,
  observedAt: null,
  createdAt: now,
  state: "Pending" as const,
  attemptCount: 0,
  nextAttemptAt: now,
  failureCode: null,
  leaseOwner: null,
  leaseExpiresAt: 0,
};
const draft: IntakeDraftV1 = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
  version: 1,
  libraryId,
  idempotencyKey: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
  source: "Manual",
  status: "Ready",
  failureKind: null,
  createdAt: now,
  updatedAt: now,
  book: {
    title: "Personal draft",
    authors: [],
    isbn: null,
    format: "Print",
    copyMedium: "Physical",
    hideFromPublic: false,
    locationId: null,
  },
};

afterEach(async () => {
  vi.restoreAllMocks();
  for (const store of stores.splice(0)) store.close();
  await Promise.all(names.splice(0).map((name) => Dexie.delete(name)));
});

async function open(name = `legivum-offline-sync-test-${crypto.randomUUID()}`) {
  if (!names.includes(name)) names.push(name);
  const store = await openDexieLocalDataStore(scope, { databaseName: name });
  stores.push(store);
  return { store, name };
}
function page(overrides: Partial<LibraryPullPage> = {}): LibraryPullPage {
  return {
    phase: "Baseline",
    items: [
      { libraryId, version: "9007199254740993", state: "Upserted", library },
    ],
    nextCursor: "opaque_baseline",
    hasMore: true,
    offlineAccessExpiresAt: null,
    ...overrides,
  };
}
function caughtUp(overrides: Partial<LibraryPullPage> = {}): LibraryPullPage {
  return page({
    phase: "Changes",
    items: [],
    nextCursor: "opaque_caught_up",
    hasMore: false,
    offlineAccessExpiresAt: new Date(now + 60_000).toISOString(),
    ...overrides,
  });
}
async function apply(store: LocalDataStore, value: LibraryPullPage, at = now) {
  const state = await store.readLibrarySyncCheckpoint();
  if (state === null) throw new Error("Expected initialized checkpoint.");
  return store.applyLibraryPullPage(state.revision, value, at);
}
async function raw<T>(name: string, table: string): Promise<T[]> {
  const db = new Dexie(name);
  await db.open();
  try {
    return await db.table<T>(table).toArray();
  } finally {
    db.close();
  }
}
async function seedLegacy(name: string, version: number) {
  names.push(name);
  const db = new Dexie(name);
  db.version(version).stores({
    metadata: "key",
    libraries: "id",
    libraryPages: "key",
    books: "id",
    bookPages: "key",
    ...(version >= 2
      ? {
          readingProgressOutbox:
            "operationId,&readingAttemptId,[state+nextAttemptAt],leaseExpiresAt",
        }
      : {}),
    ...(version >= 3
      ? {
          intakeDrafts: "[libraryId+id],libraryId,[libraryId+status],updatedAt",
        }
      : {}),
    // What 0.1.0 leaves on a device.
    ...(version >= 4
      ? {
          books: "id,libraryId",
          bookPages: "key,libraryId",
          librarySync: "key",
          librarySyncItems: "libraryId",
        }
      : {}),
  });
  await db.open();
  await db
    .table("metadata")
    .put({ key: "scope", ...scope, schemaVersion: version });
  await db.table("libraries").put(library);
  await db.table("libraryPages").put({
    key: "first",
    itemIds: [libraryId],
    nextCursor: null,
    fetchedAt: new Date(now).toISOString(),
  });
  if (version >= 2) await db.table("readingProgressOutbox").put(operation);
  if (version >= 3) await db.table("intakeDrafts").put(draft);
  db.close();
}

describe("durable library pull application", () => {
  it.each([1, 2, 3, 4])(
    "upgrades schema %i without losing pending writes or draft identities",
    async (version) => {
      const name = `legivum-offline-sync-upgrade-${crypto.randomUUID()}`;
      await seedLegacy(name, version);
      const { store } = await open(name);
      await store.initializeLibrarySync(now);
      expect(await store.readLibraryPage(null, now)).toBeNull();
      if (version >= 2)
        expect(await raw(name, "readingProgressOutbox")).toEqual([operation]);
      if (version >= 3)
        expect(await raw(name, "intakeDrafts")).toEqual([draft]);
      expect(
        (await raw<{ schemaVersion: number }>(name, "metadata"))[0]
          ?.schemaVersion,
      ).toBe(6);
    },
  );

  it("rejects change publication before any baseline response", async () => {
    const { store } = await open();
    const checkpoint = await store.initializeLibrarySync(now);
    await expect(apply(store, caughtUp())).rejects.toThrow();
    expect(await store.readLibrarySyncCheckpoint()).toEqual(checkpoint);
    expect(await store.readLibraryPage(null, now)).toBeNull();
  });

  it("stages baseline until mandatory catch-up and resumes its exact cursor after reopen", async () => {
    const first = await open();
    await first.store.initializeLibrarySync(now);
    expect(await apply(first.store, page())).toBe(true);
    expect(await first.store.readLibraryPage(null, now)).toBeNull();
    const saved = await first.store.readLibrarySyncCheckpoint();
    first.store.close();
    const { store } = await open(first.name);
    expect(await store.readLibrarySyncCheckpoint()).toEqual(saved);
    expect(await apply(store, caughtUp())).toBe(true);
    expect(await store.readLibraryPage(null, now)).toMatchObject({
      items: [library],
    });
  });

  it("allows only one competing handle to commit the same checkpoint", async () => {
    const first = await open();
    const second = await open(first.name);
    const checkpoint = await first.store.initializeLibrarySync(now);
    const outcomes = await Promise.all([
      first.store.applyLibraryPullPage(checkpoint.revision, page(), now),
      second.store.applyLibraryPullPage(
        checkpoint.revision,
        page({ nextCursor: "other_response" }),
        now,
      ),
    ]);
    expect(outcomes.sort()).toEqual([false, true]);
    expect(await raw(first.name, "librarySyncItems")).toHaveLength(1);
  });

  it("resets only server cache and refuses a response captured before that reset", async () => {
    const { store, name } = await open();
    await store.writeLayer([waitingChange(operation)]);
    await store.putIntakeDraft(draft);
    const beforeOperations = await raw(name, "layer");
    const beforeDrafts = await raw(name, "intakeDrafts");
    const checkpoint = await store.initializeLibrarySync(now);
    await store.resetLibrarySync(checkpoint.revision, now);
    expect(
      await store.applyLibraryPullPage(checkpoint.revision, page(), now),
    ).toBe(false);
    expect(await raw(name, "librarySyncItems")).toEqual([]);
    expect(await raw(name, "layer")).toEqual(beforeOperations);
    expect(await raw(name, "intakeDrafts")).toEqual(beforeDrafts);
  });

  it("rolls back real page writes when the checkpoint put hits a quota failure", async () => {
    const { store, name } = await open();
    const checkpoint = await store.initializeLibrarySync(now);
    // eslint-disable-next-line @typescript-eslint/unbound-method -- Invoked below with the native IDBObjectStore receiver via apply.
    const original = IDBObjectStore.prototype.put;
    vi.spyOn(IDBObjectStore.prototype, "put").mockImplementation(function (
      this: IDBObjectStore,
      ...args: Parameters<IDBObjectStore["put"]>
    ) {
      if (this.name === "librarySync")
        throw new DOMException("Simulated quota", "QuotaExceededError");
      return original.apply(this, args);
    });
    await expect(
      store.applyLibraryPullPage(checkpoint.revision, page(), now),
    ).rejects.toThrow();
    vi.restoreAllMocks();
    expect(await raw(name, "librarySyncItems")).toEqual([]);
    expect(await store.readLibrarySyncCheckpoint()).toEqual(checkpoint);
  });

  it("expires access exactly at the server lease and rejects a backward clock", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    expect(await store.readLibraryPage(null, now + 59_999)).not.toBeNull();
    expect(await store.readLibraryPage(null, now + 59_998)).toBeNull();
    expect(await store.readLibraryPage(null, now + 60_000)).toBeNull();
  });

  it("keeps high-water-only reads from invalidating an in-flight cursor CAS", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    const state = await store.readLibrarySyncCheckpoint();
    if (state === null) throw new Error("Expected checkpoint.");
    await Promise.all([
      store.readLibraryPage(null, now + 10),
      store.applyLibraryPullPage(
        state.revision,
        caughtUp({ nextCursor: "next_poll" }),
        now + 5,
      ),
    ]);
    const after = await store.readLibrarySyncCheckpoint();
    expect(after?.cursor).toBe("next_poll");
    expect(after?.highWaterAt).toBe(now + 10);
    expect(await store.readLibraryPage(null, now + 9)).toBeNull();
  });

  it("accepts empty Changes backlog without inventing a lease", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    expect(
      await apply(
        store,
        page({ phase: "Changes", items: [], nextCursor: "empty_backlog" }),
      ),
    ).toBe(true);
    expect(await store.readLibraryPage(null, now)).toBeNull();
    await apply(store, caughtUp());
    expect(await store.readLibraryPage(null, now)).not.toBeNull();
  });

  it("applies ordered exact bigint removals and will not resurrect an older version", async () => {
    const { store, name } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    await apply(
      store,
      caughtUp({
        items: [{ libraryId, version: "9007199254740994", state: "Removed" }],
      }),
    );
    expect((await store.readLibraryPage(null, now))?.items).toEqual([]);
    await expect(
      apply(
        store,
        caughtUp({
          items: [
            {
              libraryId,
              version: "9007199254740993",
              state: "Upserted",
              library,
            },
          ],
        }),
      ),
    ).rejects.toThrow();
    expect(await raw(name, "librarySyncItems")).toEqual([]);
    await apply(
      store,
      caughtUp({
        items: [
          {
            libraryId,
            version: "9007199254740995",
            state: "Upserted",
            library: { ...library, role: "Viewer" },
          },
        ],
      }),
    );
    expect((await store.readLibraryPage(null, now))?.items[0]?.role).toBe(
      "Viewer",
    );
  });

  it("does not let a successful older HTTP cache write restore membership", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page({ items: [] }));
    await apply(store, caughtUp());
    await store.replaceLibraryPage({
      cursor: null,
      items: [{ ...library, id: otherLibraryId }],
      nextCursor: null,
      fetchedAt: new Date(now).toISOString(),
    });
    expect((await store.readLibraryPage(null, now))?.items).toEqual([]);
  });
  it("removes only the revoked library's cached books in the page transaction", async () => {
    const { store, name } = await open();
    await store.initializeLibrarySync(now);
    await apply(
      store,
      page({
        items: [
          { libraryId, version: "1", state: "Upserted", library },
          {
            libraryId: otherLibraryId,
            version: "2",
            state: "Upserted",
            library: { ...library, id: otherLibraryId },
          },
        ],
      }),
    );
    await apply(store, caughtUp());
    for (const id of [libraryId, otherLibraryId]) {
      await store.replaceBookPage({
        libraryId: id,
        state: "Active",
        cursor: null,
        fetchedAt: new Date(now).toISOString(),
        nextCursor: null,
        items: [
          {
            id,
            catalogEntryId: id,
            workId: id,
            title: "Cached book",
            subtitle: null,
            isbn: null,
            format: "Print",
            medium: "Physical",
            scope: "Local",
            sharedEditionId: null,
            authors: [],
            translators: [],
            state: "Active",
            hideFromPublic: false,
            canEditMetadata: false,
            revision: "1",
            createdAt: new Date(now).toISOString(),
          },
        ],
      });
    }
    expect(
      await store.readBookPage(libraryId, "Active", null, now),
    ).not.toBeNull();
    await apply(
      store,
      caughtUp({ items: [{ libraryId, version: "3", state: "Removed" }] }),
    );
    expect(await store.readBookPage(libraryId, "Active", null, now)).toBeNull();
    expect(
      await store.readBookPage(otherLibraryId, "Active", null, now),
    ).not.toBeNull();
    expect(
      (await raw<{ libraryId: string }>(name, "books")).map(
        (row) => row.libraryId,
      ),
    ).toEqual([otherLibraryId]);
    expect(
      (await raw<{ libraryId: string }>(name, "bookPages")).map(
        (row) => row.libraryId,
      ),
    ).toEqual([otherLibraryId]);
  });

  it("preserves the previous lease through a legitimate empty backlog without renewing it", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    await apply(
      store,
      page({
        phase: "Changes",
        items: [],
        nextCursor: "backlog_after_publish",
      }),
      now + 1_000,
    );
    expect(
      (await store.readLibrarySyncCheckpoint())?.offlineAccessExpiresAt,
    ).toBe(new Date(now + 60_000).toISOString());
    expect(await store.readLibraryPage(null, now + 59_999)).not.toBeNull();
    expect(await store.readLibraryPage(null, now + 60_000)).toBeNull();
  });

  it("rolls back a removal when a later item violates ordered progress", async () => {
    const { store, name } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    const checkpoint = await store.readLibrarySyncCheckpoint();
    await expect(
      apply(
        store,
        caughtUp({
          items: [
            { libraryId, version: "9007199254740995", state: "Removed" },
            {
              libraryId: otherLibraryId,
              version: "9007199254740994",
              state: "Upserted",
              library: { ...library, id: otherLibraryId },
            },
          ],
        }),
      ),
    ).rejects.toThrow();
    expect(await store.readLibrarySyncCheckpoint()).toEqual(checkpoint);
    expect(await raw(name, "librarySyncItems")).toHaveLength(1);
    expect((await store.readLibraryPage(null, now))?.items).toEqual([library]);
  });

  it("fails closed on a malformed durable checkpoint without wiping personal writes", async () => {
    const { store, name } = await open();
    await store.writeLayer([waitingChange(operation)]);
    await store.putIntakeDraft(draft);
    const originalDrafts = await raw(name, "intakeDrafts");
    await store.initializeLibrarySync(now);
    const db = new Dexie(name);
    await db.open();
    await db
      .table("librarySync")
      .update("libraries", { highWaterAt: "tampered" });
    db.close();
    await expect(store.initializeLibrarySync(now)).rejects.toThrow();
    await expect(store.readLibraryPage(null, now)).rejects.toThrow();
    expect(await raw(name, "layer")).toEqual([waitingChange(operation)]);
    expect(await raw(name, "intakeDrafts")).toEqual(originalDrafts);
  });

  it("keeps schema three and pending personal writes when upgrade aborts", async () => {
    const name = `legivum-offline-sync-upgrade-failure-${crypto.randomUUID()}`;
    await seedLegacy(name, 3);
    // eslint-disable-next-line @typescript-eslint/unbound-method -- The captured native method is explicitly applied with its actual store receiver.
    const original = IDBObjectStore.prototype.put;
    vi.spyOn(IDBObjectStore.prototype, "put").mockImplementation(function (
      this: IDBObjectStore,
      ...args: Parameters<IDBObjectStore["put"]>
    ) {
      if (this.name === "metadata")
        throw new DOMException("Simulated upgrade quota", "QuotaExceededError");
      return original.apply(this, args);
    });
    await expect(open(name)).rejects.toThrow();
    vi.restoreAllMocks();
    expect(
      (await raw<{ schemaVersion: number }>(name, "metadata"))[0]
        ?.schemaVersion,
    ).toBe(3);
    expect(await raw(name, "readingProgressOutbox")).toEqual([operation]);
    expect(await raw(name, "intakeDrafts")).toEqual([draft]);
    const { store } = await open(name);
    await store.initializeLibrarySync(now);
    expect(await raw(name, "readingProgressOutbox")).toEqual([operation]);
  });

  it("does not reset a completed snapshot when another handle initializes", async () => {
    const first = await open();
    await first.store.initializeLibrarySync(now);
    await apply(first.store, page());
    await apply(first.store, caughtUp());
    const checkpoint = await first.store.readLibrarySyncCheckpoint();
    const { store } = await open(first.name);
    expect(await store.initializeLibrarySync(now + 1)).toEqual(checkpoint);
    expect((await store.readLibraryPage(null, now + 1))?.items).toEqual([
      library,
    ]);
  });
  it("accepts server-valid Unicode scalar boundaries for library text", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    const unicodeLibrary = {
      ...library,
      name: "😀".repeat(120),
      description: "📚".repeat(2_000),
    };
    expect(
      await apply(
        store,
        page({
          items: [
            {
              libraryId,
              version: "1",
              state: "Upserted",
              library: unicodeLibrary,
            },
          ],
        }),
      ),
    ).toBe(true);
    await apply(store, caughtUp());
    expect((await store.readLibraryPage(null, now))?.items[0]).toEqual(
      unicodeLibrary,
    );
  });

  it.each([
    { name: "😀".repeat(121), description: null },
    { name: "Shelf", description: "📚".repeat(2_001) },
  ])(
    "rejects text exceeding Unicode scalar bounds without advancing the checkpoint",
    async (text) => {
      const { store } = await open();
      const checkpoint = await store.initializeLibrarySync(now);
      await expect(
        apply(
          store,
          page({
            items: [
              {
                libraryId,
                version: "1",
                state: "Upserted",
                library: { ...library, ...text },
              },
            ],
          }),
        ),
      ).rejects.toThrow();
      expect(await store.readLibrarySyncCheckpoint()).toEqual(checkpoint);
    },
  );
  it("observes clock high-water without changing the protocol revision or fence", async () => {
    const { store } = await open();
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    const previous = await store.readLibrarySyncCheckpoint();
    if (previous === null) throw new Error("Expected checkpoint.");
    const observed = await store.readLibrarySyncCheckpoint(now + 10);
    expect(observed).toEqual({ ...previous, highWaterAt: now + 10 });
    expect(
      await store.applyLibraryPullPage(
        previous.revision,
        caughtUp({ nextCursor: "after_clock_observation" }),
        now + 5,
      ),
    ).toBe(true);
    const after = await store.readLibrarySyncCheckpoint();
    expect(after?.authorityGeneration).toBe(previous.authorityGeneration);
    expect(after?.highWaterAt).toBe(now + 10);
    expect(await store.readLibraryPage(null, now + 9)).toBeNull();
  });

  it("starts an authenticated session without discarding committed progress or personal writes", async () => {
    const { store, name } = await open();
    await store.writeLayer([waitingChange(operation)]);
    await store.putIntakeDraft(draft);
    await store.initializeLibrarySync(now);
    await apply(store, page());
    await apply(store, caughtUp());
    const previous = await store.readLibrarySyncCheckpoint();
    const operations = await raw(name, "layer");
    const drafts = await raw(name, "intakeDrafts");
    const started = await store.beginLibrarySyncSession(now);
    expect(started.revision).not.toBe(previous?.revision);
    expect(started.authorityGeneration).not.toBe(previous?.authorityGeneration);
    expect(started.cursor).toBe(previous?.cursor);
    expect(started.offlineAccessExpiresAt).toBe(
      previous?.offlineAccessExpiresAt,
    );
    expect((await store.readLibraryPage(null, now))?.items).toEqual([library]);
    expect(await raw(name, "layer")).toEqual(operations);
    expect(await raw(name, "intakeDrafts")).toEqual(drafts);
  });
});
