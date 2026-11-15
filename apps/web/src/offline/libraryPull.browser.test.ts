import Dexie from "dexie";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createLegivumApiClient } from "../shared/api/apiClient";
import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import { createLibraryPullTransport, drainLibraryPull } from "./libraryPull";
import type {
  IntakeDraftV1,
  LibraryPullPage,
  LocalDataStore,
} from "./localDataStore";
import { createUuidV7 } from "./uuidV7";

const now = Date.parse("2026-11-15T12:00:00Z");
const accountId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de6";
const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const nextLibraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de8";
const library = {
  id: libraryId,
  name: "Shelf",
  description: null,
  isVisibleOnProfile: false,
  role: "Owner",
  createdAt: "2026-01-01T00:00:00Z",
  joinedAt: "2026-01-01T00:00:00Z",
};
const names: string[] = [];
const stores: LocalDataStore[] = [];
afterEach(async () => {
  vi.restoreAllMocks();
  for (const store of stores.splice(0)) store.close();
  await Promise.all(names.splice(0).map((name) => Dexie.delete(name)));
});
async function open(
  name = `legivum-offline-drain-test-${crypto.randomUUID()}`,
) {
  if (!names.includes(name)) names.push(name);
  const store = await openDexieLocalDataStore(
    { accountId, instanceOrigin: "https://library.example" },
    { databaseName: name },
  );
  stores.push(store);
  return { store, name };
}
function baseline(id = libraryId): LibraryPullPage {
  return {
    phase: "Baseline",
    items: [
      {
        libraryId: id,
        version: "1",
        state: "Upserted",
        library: { ...library, id },
      },
    ],
    nextCursor: "baseline_cursor",
    hasMore: true,
    offlineAccessExpiresAt: null,
  };
}
function caughtUp(): LibraryPullPage {
  return {
    phase: "Changes",
    items: [],
    nextCursor: "caught_up_cursor",
    hasMore: false,
    offlineAccessExpiresAt: new Date(now + 60_000).toISOString(),
  };
}
function json(value: unknown, status = 200) {
  return new Response(JSON.stringify(value), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}
function transport(fetch: typeof globalThis.fetch) {
  return createLibraryPullTransport(
    createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
  );
}
async function raw(name: string, table: string): Promise<unknown[]> {
  const db = new Dexie(name);
  await db.open();
  try {
    return await db.table<unknown>(table).toArray();
  } finally {
    db.close();
  }
}
function deferred<T>() {
  let resolve: (value: T) => void = () => {
    throw new Error("Not initialized.");
  };
  const promise = new Promise<T>((complete) => {
    resolve = complete;
  });
  return { promise, resolve };
}
async function publish(store: LocalDataStore) {
  const checkpoint = await store.initializeLibrarySync(now);
  await store.applyLibraryPullPage(checkpoint.revision, baseline(), now);
  const staged = await store.readLibrarySyncCheckpoint();
  if (staged === null) throw new Error("Expected staged checkpoint.");
  await store.applyLibraryPullPage(staged.revision, caughtUp(), now);
}

async function personalWrites(store: LocalDataStore, name: string) {
  const states = [
    "Pending",
    "Retryable",
    "Conflict",
    "Rejected",
    "InterventionRequired",
  ];
  const db = new Dexie(name);
  await db.open();
  for (const [index, state] of states.entries()) {
    const operationId = createUuidV7(now + index);
    await store.enqueueReadingProgress({
      operationId,
      readingId: `reading_${index.toString()}`,
      readingAttemptId: `attempt_${index.toString()}`,
      expectedRevision: "9007199254740993",
      unit: "Page",
      value: index,
      observedAt: null,
      createdAt: now,
    });
    await db.table("readingProgressOutbox").update(operationId, { state });
  }
  for (const status of ["Ready", "Added"] as const) {
    const draft: IntakeDraftV1 = {
      id: createUuidV7(now),
      version: 1,
      libraryId,
      idempotencyKey: createUuidV7(now),
      source: "Manual",
      status,
      failureKind: null,
      createdAt: now,
      updatedAt: now,
      book: {
        title: "Pending personal draft",
        authors: [],
        isbn: null,
        format: "Print",
        copyMedium: "Physical",
        hideFromPublic: false,
        locationId: null,
      },
    };
    await store.putIntakeDraft(draft);
  }
  db.close();
}

describe("library pull integration", () => {
  it("persists baseline and empty Changes backlog without publishing until catch-up", async () => {
    const { store } = await open();
    let request = 0;
    const cursors: (string | null)[] = [];
    const fetch: typeof globalThis.fetch = async (input, init) => {
      const url = new URL(new Request(input, init).url);
      cursors.push(url.searchParams.get("cursor"));
      request += 1;
      expect(await store.readLibraryPage(null, now)).toBeNull();
      if (request === 1) return json(baseline());
      if (request === 2)
        return json({
          ...caughtUp(),
          nextCursor: "empty_backlog",
          hasMore: true,
          offlineAccessExpiresAt: null,
        });
      return json(caughtUp());
    };
    expect(
      await drainLibraryPull({
        store,
        transport: transport(fetch),
        now: () => now,
      }),
    ).toMatchObject({
      status: "caught-up",
      requests: 3,
      applied: 3,
      visibleChanged: true,
    });
    expect(cursors).toEqual([null, "baseline_cursor", "empty_backlog"]);
    expect((await store.readLibraryPage(null, now))?.items).toEqual([library]);
  });

  it("resets a stale cursor without changing pending, retryable, terminal or intake records", async () => {
    const { store, name } = await open();
    await personalWrites(store, name);
    await publish(store);
    const beforeOperations = await raw(name, "readingProgressOutbox");
    const beforeDrafts = await raw(name, "intakeDrafts");
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValueOnce(json({ code: "legivum.sync.cursor_stale" }, 410))
      .mockResolvedValueOnce(json(baseline(nextLibraryId)))
      .mockResolvedValueOnce(json(caughtUp()));
    expect(
      await drainLibraryPull({
        store,
        transport: transport(fetch),
        now: () => now,
      }),
    ).toMatchObject({ status: "caught-up", requests: 3, applied: 2 });
    expect(
      (await store.readLibraryPage(null, now))?.items.map((item) => item.id),
    ).toEqual([nextLibraryId]);
    expect(await raw(name, "readingProgressOutbox")).toEqual(beforeOperations);
    expect(await raw(name, "intakeDrafts")).toEqual(beforeDrafts);
  });

  it("resumes the committed cursor after a network failure and actual store reopen", async () => {
    const first = await open();
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValueOnce(json(baseline()))
      .mockResolvedValueOnce(json({ code: "unavailable" }, 503));
    expect(
      await drainLibraryPull({
        store: first.store,
        transport: transport(fetch),
        now: () => now,
      }),
    ).toMatchObject({ status: "retryable", applied: 1, requests: 2 });
    expect(await first.store.readLibraryPage(null, now)).toBeNull();
    first.store.close();
    const { store } = await open(first.name);
    const resumedFetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(json(caughtUp()));
    expect(
      await drainLibraryPull({
        store,
        transport: transport(resumedFetch),
        now: () => now,
      }),
    ).toMatchObject({ status: "caught-up", requests: 1 });
    const input = resumedFetch.mock.calls[0]?.[0];
    if (!(input instanceof Request))
      throw new Error("Expected generated request.");
    expect(new URL(input.url).searchParams.get("cursor")).toBe(
      "baseline_cursor",
    );
    expect((await store.readLibraryPage(null, now))?.items).toEqual([library]);
  });

  it("does not apply an old network response after another tab resets the checkpoint", async () => {
    const { store, name } = await open();
    const checkpoint = await store.initializeLibrarySync(now);
    const entered = deferred<undefined>();
    const response = deferred<Response>();
    const run = drainLibraryPull({
      store,
      now: () => now,
      transport: transport(() => {
        entered.resolve(undefined);
        return response.promise;
      }),
    });
    await entered.promise;
    const other = await open(name);
    expect(await other.store.resetLibrarySync(checkpoint.revision, now)).toBe(
      true,
    );
    response.resolve(json(baseline()));
    expect(await run).toMatchObject({ status: "more", applied: 0 });
    expect((await store.readLibrarySyncCheckpoint())?.cursor).toBeNull();
    expect(await raw(name, "librarySyncItems")).toEqual([]);
  });

  it("does not commit a page received after cancellation", async () => {
    const { store, name } = await open();
    const entered = deferred<undefined>();
    const response = deferred<Response>();
    const controller = new AbortController();
    const run = drainLibraryPull({
      store,
      now: () => now,
      signal: controller.signal,
      transport: transport(() => {
        entered.resolve(undefined);
        return response.promise;
      }),
    });
    await entered.promise;
    controller.abort();
    response.resolve(json(baseline()));
    expect(await run).toMatchObject({ status: "cancelled", applied: 0 });
    expect((await store.readLibrarySyncCheckpoint())?.cursor).toBeNull();
    expect(await raw(name, "librarySyncItems")).toEqual([]);
  });

  it("keeps the real cursor and projection unchanged after a quota failure", async () => {
    const { store, name } = await open();
    const before = await store.initializeLibrarySync(now);
    // eslint-disable-next-line @typescript-eslint/unbound-method -- Called below with the actual IDBObjectStore receiver.
    const original = IDBObjectStore.prototype.put;
    vi.spyOn(IDBObjectStore.prototype, "put").mockImplementation(function (
      this: IDBObjectStore,
      ...args: Parameters<IDBObjectStore["put"]>
    ) {
      if (this.name === "librarySync")
        throw new DOMException("Simulated quota", "QuotaExceededError");
      return original.apply(this, args);
    });
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(json(baseline()));
    expect(
      await drainLibraryPull({
        store,
        transport: transport(fetch),
        now: () => now,
      }),
    ).toMatchObject({ status: "storage-error", applied: 0, requests: 1 });
    vi.restoreAllMocks();
    expect(await store.readLibrarySyncCheckpoint()).toEqual(before);
    expect(await raw(name, "librarySyncItems")).toEqual([]);
  });

  it("withdraws published access on a real 401 response while retaining personal writes", async () => {
    const { store, name } = await open();
    await personalWrites(store, name);
    await publish(store);
    const operations = await raw(name, "readingProgressOutbox");
    const drafts = await raw(name, "intakeDrafts");
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(json({ code: "unauthorized" }, 401));
    expect(
      await drainLibraryPull({
        store,
        transport: transport(fetch),
        now: () => now,
      }),
    ).toMatchObject({
      status: "unauthorized",
      requests: 1,
      visibleChanged: true,
    });
    expect(await store.readLibraryPage(null, now)).toBeNull();
    expect(await raw(name, "readingProgressOutbox")).toEqual(operations);
    expect(await raw(name, "intakeDrafts")).toEqual(drafts);
  });
  it("withdraws on 401 despite same-session cursor progress", async () => {
    const first = await open();
    await personalWrites(first.store, first.name);
    await publish(first.store);
    const operations = await raw(first.name, "readingProgressOutbox");
    const drafts = await raw(first.name, "intakeDrafts");
    const entered = deferred<undefined>();
    const response = deferred<Response>();
    const run = drainLibraryPull({
      store: first.store,
      now: () => now,
      transport: transport(() => {
        entered.resolve(undefined);
        return response.promise;
      }),
    });
    await entered.promise;
    const other = await open(first.name);
    const checkpoint = await other.store.initializeLibrarySync(now);
    expect(
      await other.store.applyLibraryPullPage(
        checkpoint.revision,
        { ...caughtUp(), nextCursor: "other_tab_progress" },
        now,
      ),
    ).toBe(true);
    response.resolve(json({ code: "unauthorized" }, 401));
    const outcome = await run;
    expect(await first.store.readLibraryPage(null, now)).toBeNull();
    expect(outcome).toMatchObject({
      status: "unauthorized",
      visibleChanged: true,
    });
    expect(await raw(first.name, "readingProgressOutbox")).toEqual(operations);
    expect(await raw(first.name, "intakeDrafts")).toEqual(drafts);
  });
  it("keeps a newer login's authority when an old request returns 401", async () => {
    const first = await open();
    await personalWrites(first.store, first.name);
    await publish(first.store);
    const operations = await raw(first.name, "readingProgressOutbox");
    const drafts = await raw(first.name, "intakeDrafts");
    const previous = await first.store.readLibrarySyncCheckpoint();
    const entered = deferred<undefined>();
    const response = deferred<Response>();
    const run = drainLibraryPull({
      store: first.store,
      now: () => now,
      transport: transport(() => {
        entered.resolve(undefined);
        return response.promise;
      }),
    });
    await entered.promise;
    const other = await open(first.name);
    const fresh = await other.store.beginLibrarySyncSession(now + 1);
    expect(fresh.authorityGeneration).not.toBe(previous?.authorityGeneration);
    expect(fresh.cursor).toBe(previous?.cursor);
    const renewed = {
      ...caughtUp(),
      nextCursor: "new_login_cursor",
      offlineAccessExpiresAt: new Date(now + 120_000).toISOString(),
    };
    expect(
      await other.store.applyLibraryPullPage(fresh.revision, renewed, now + 1),
    ).toBe(true);
    const beforeOldResponse = await other.store.readLibrarySyncCheckpoint();
    response.resolve(json({ code: "unauthorized" }, 401));
    expect(await run).toMatchObject({
      status: "unauthorized",
      visibleChanged: false,
    });
    expect(await first.store.readLibrarySyncCheckpoint()).toEqual(
      beforeOldResponse,
    );
    expect((await first.store.readLibraryPage(null, now + 1))?.items).toEqual([
      library,
    ]);
    expect(await raw(first.name, "readingProgressOutbox")).toEqual(operations);
    expect(await raw(first.name, "intakeDrafts")).toEqual(drafts);
  });

  it.each(["<html>sign in</html>", ""])(
    "withdraws on raw non-JSON 401",
    async (body) => {
      const { store } = await open();
      await publish(store);
      const fetch = vi
        .fn<typeof globalThis.fetch>()
        .mockResolvedValue(new Response(body, { status: 401 }));
      expect(
        await drainLibraryPull({
          store,
          transport: transport(fetch),
          now: () => now,
        }),
      ).toMatchObject({ status: "unauthorized", visibleChanged: true });
      expect(await store.readLibraryPage(null, now)).toBeNull();
    },
  );

  it("notifies cache reset before the next network request", async () => {
    const { store } = await open();
    await publish(store);
    const changed = vi.fn();
    let calls = 0;
    const fetch: typeof globalThis.fetch = async () => {
      calls += 1;
      if (calls === 1) return json({ code: "legivum.sync.cursor_stale" }, 410);
      expect(changed).toHaveBeenCalledTimes(1);
      expect(await store.readLibraryPage(null, now)).toBeNull();
      return json({ code: "unavailable" }, 503);
    };
    expect(
      await drainLibraryPull({
        store,
        transport: transport(fetch),
        now: () => now,
        onVisibleChange: changed,
      }),
    ).toMatchObject({ status: "retryable", requests: 2, visibleChanged: true });
  });
  it("does not let an older client withdraw a newer login's fence", async () => {
    const first = await open();
    const oldSession = await first.store.beginLibrarySyncSession(now);
    await publish(first.store);
    const other = await open(first.name);
    await other.store.beginLibrarySyncSession(now);
    const current = await other.store.readLibrarySyncCheckpoint();
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(json({ code: "unauthorized" }, 401));
    expect(
      await drainLibraryPull({
        store: first.store,
        transport: transport(fetch),
        now: () => now,
        authorityGeneration: oldSession.authorityGeneration,
      }),
    ).toMatchObject({ status: "unauthorized", visibleChanged: false });
    expect(await other.store.readLibrarySyncCheckpoint()).toEqual(current);
    expect((await other.store.readLibraryPage(null, now))?.items).toEqual([
      library,
    ]);
  });
});
