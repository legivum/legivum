import { waitFor } from "@testing-library/react";
import Dexie from "dexie";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { createLegivumApiClient } from "../shared/api/apiClient";
import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import {
  LocalAccessExpiredError,
  LocalStorePausedError,
  type IntakeDraftV1,
  type LocalDataStore,
} from "./localDataStore";
import { probeOfflineAccess } from "./offlineAccessProbe";
import { OfflineDatabase } from "./offlineDatabase";
import {
  deferred,
  deletePartitions,
  offlineLibraryId,
  partitionNames,
  readPendingInput,
  readingOperation,
  seedPartition,
} from "./offlineSessionTestSupport";
import {
  startPartitionSession,
  type PartitionSession,
  type PartitionSessionOptions,
  type PartitionState,
} from "./partitionSession";
import { createSessionRecords, LOCAL_DATA_ERASED_KEY } from "./sessionHint";
import { withSessionLock } from "./sessionLock";

const origin = window.location.origin;
const scopeA = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
  instanceOrigin: origin,
};
const scopeB = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04002",
  instanceOrigin: origin,
};
const records = createSessionRecords(window.localStorage, origin);
const secondOperation = {
  ...readingOperation,
  operationId: "01989d56-e1db-7d8f-8f38-4f4b5ec04f11",
  readingId: "01989d56-e1db-7d8f-8f38-4f4b5ec04f12",
  readingAttemptId: "01989d56-e1db-7d8f-8f38-4f4b5ec04f13",
};
const draft: IntakeDraftV1 = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04f21",
  version: 1,
  libraryId: offlineLibraryId,
  idempotencyKey: "01989d56-e1db-7d8f-8f38-4f4b5ec04f22",
  source: "Manual",
  status: "Ready",
  failureKind: null,
  createdAt: 1,
  updatedAt: 1,
  book: {
    title: "Draft",
    authors: ["Writer"],
    isbn: null,
    format: "Print",
    copyMedium: "Physical",
    hideFromPublic: false,
    locationId: null,
  },
};

interface Tab {
  readonly session: PartitionSession;
  readonly states: PartitionState[];
  readonly fetch: ReturnType<typeof vi.fn<typeof globalThis.fetch>>;
  readonly onLost: ReturnType<
    typeof vi.fn<NonNullable<PartitionSessionOptions["onLost"]>>
  >;
  readonly kind: () => string;
  readonly erasure: () => string | undefined;
  readonly store: () => LocalDataStore;
}
const tabs: Tab[] = [];
const extraHandles: { close: () => void }[] = [];

/** One browser tab: its own controller, channel and database handle. */
function openTab(options: Partial<PartitionSessionOptions> = {}): Tab {
  const states: PartitionState[] = [];
  // Never answers, so the pull has no effect of its own on the partition.
  const fetch = vi.fn<typeof globalThis.fetch>(
    () => new Promise<Response>(() => undefined),
  );
  const onLost = vi.fn<NonNullable<PartitionSessionOptions["onLost"]>>(
    options.onLost ?? (() => Promise.resolve("closed")),
  );
  const session = startPartitionSession({
    scope: scopeA,
    client: createLegivumApiClient({ baseUrl: origin, fetch }),
    verified: true,
    now: Date.now,
    onState: (state) => states.push(state),
    holdLimitMs: 2_000,
    ...options,
    onLost,
  });
  const last = () => states.at(-1);
  const tab: Tab = {
    session,
    states,
    fetch,
    onLost,
    kind: () => last()?.kind ?? "opening",
    erasure: () => {
      const state = last();
      return state?.kind === "erased" ? state.erasure : undefined;
    },
    store: () => {
      const state = last();
      if (state?.kind !== "ready") throw new Error("The store is not open.");
      return state.store;
    },
  };
  tabs.push(tab);
  return tab;
}

async function becomes(tab: Tab, kind: string) {
  await waitFor(() => {
    expect(tab.kind()).toBe(kind);
  });
}

/** Browser-owned connections, to simulate a close nobody here asked for. */
function trackConnections() {
  const connections: IDBDatabase[] = [];
  const open = indexedDB.open.bind(indexedDB);
  vi.spyOn(indexedDB, "open").mockImplementation((name, version) => {
    const request = open(name, version);
    request.addEventListener("success", () => {
      connections.push(request.result);
    });
    return request;
  });
  return {
    connections,
    forceClose: () => {
      const connection = connections.at(-1);
      connection?.close();
      connection?.dispatchEvent(new Event("close"));
    },
  };
}

/** A handle from another tab that ignores the request to close. */
async function blockingHandle(name: string) {
  const handle = await new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(name);
    request.onsuccess = () => {
      resolve(request.result);
    };
    request.onerror = () => {
      reject(request.error ?? new Error("IndexedDB open failed."));
    };
  });
  extraHandles.push(handle);
  return handle;
}

function hint(accountId = scopeA.accountId) {
  records.writeHint({ accountId, username: "Reader", verifiedAt: 1 });
}

function leavePage() {
  window.dispatchEvent(
    new PageTransitionEvent("pagehide", { persisted: true }),
  );
}
function returnToPage() {
  window.dispatchEvent(
    new PageTransitionEvent("pageshow", { persisted: true }),
  );
}
const lockIsFree = () =>
  withSessionLock("exclusive", () => Promise.resolve(true));

beforeEach(async () => {
  // Files share one origin, and other suites leave their partitions behind.
  await deletePartitions();
  hint();
});
afterEach(async () => {
  for (const tab of tabs.splice(0)) tab.session.stop();
  for (const handle of extraHandles.splice(0)) handle.close();
  vi.restoreAllMocks();
  await deletePartitions();
});

describe("opening without creating", () => {
  it("leaves nothing behind when the partition is missing", async () => {
    await expect(
      openDexieLocalDataStore(scopeA, { createIfMissing: false }),
    ).rejects.toMatchObject({ name: "LocalPartitionMissingError" });
    // Chromium keeps no version 0 entry after the aborted creation either.
    expect(await partitionNames()).toEqual([]);
    expect(await probeOfflineAccess(scopeA, Date.now)).toBe(false);
    expect(await partitionNames()).toEqual([]);
  });

  it("asks no other connection to close", async () => {
    const name = await seedPartition(scopeA);
    const other = await blockingHandle(name);
    const versionChange = vi.fn();
    other.onversionchange = versionChange;
    expect(await probeOfflineAccess(scopeA, Date.now)).toBe(true);
    expect(versionChange).not.toHaveBeenCalled();
  });

  it.each([
    [
      "has no checkpoint",
      async () => {
        (await openDexieLocalDataStore(scopeA)).close();
      },
    ],
    [
      "is still in its first download",
      async () => {
        const store = await openDexieLocalDataStore(scopeA);
        await store.initializeLibrarySync(Date.now());
        store.close();
      },
    ],
    [
      "has an ended lease",
      async () => {
        await seedPartition(scopeA, { at: 1_000, expiresAt: 2_000 });
      },
    ],
    [
      "was last used later than the clock says",
      async () => {
        await seedPartition(scopeA, {
          at: Date.now() + 60_000,
          expiresAt: Date.now() + 120_000,
        });
      },
    ],
    [
      "was deleted by the reader",
      async () => {
        records.writeErased({
          partitionName: await seedPartition(scopeA),
          state: "deleting",
          nonce: "n",
          updatedAt: 1,
        });
      },
    ],
    [
      "has an unreadable deletion marker",
      async () => {
        await seedPartition(scopeA);
        window.localStorage.setItem(LOCAL_DATA_ERASED_KEY, "{");
      },
    ],
  ])("denies a partition that %s", async (_, prepare) => {
    await prepare();
    expect(await probeOfflineAccess(scopeA, Date.now)).toBe(false);
  });

  it("does not recreate a partition deleted after the probe", async () => {
    await seedPartition(scopeA);
    expect(await probeOfflineAccess(scopeA, Date.now)).toBe(true);
    await deletePartitions();
    const tab = openTab({ verified: false });
    await waitFor(() => {
      expect(tab.onLost).toHaveBeenCalledTimes(1);
    });
    expect(tab.kind()).toBe("error");
    expect(await partitionNames()).toEqual([]);
  });
});

describe("an offline session", () => {
  it("reads and queues, but sends and claims nothing", async () => {
    const name = await seedPartition(scopeA);
    const before = await readPendingInput(name);
    const tab = openTab({ verified: false });
    await becomes(tab, "ready");
    expect(
      (await tab.store().readLibraryPage(null))?.items.map((item) => item.name),
    ).toEqual(["Saved shelf"]);
    window.dispatchEvent(new Event("online"));
    window.dispatchEvent(new Event("focus"));
    await tab.store().countUnsyncedInput();
    expect(tab.fetch).not.toHaveBeenCalled();
    expect(await readPendingInput(name)).toBe(before);
    await tab.store().putIntakeDraft(draft);
    expect(await tab.store().countUnsyncedInput()).toBe(2);
  });

  it("refuses every write once the lease has ended", async () => {
    let at = Date.now();
    const name = await seedPartition(scopeA, { at, expiresAt: at + 60_000 });
    const tab = openTab({ verified: false, now: () => at });
    await becomes(tab, "ready");
    const store = tab.store();
    await store.putIntakeDraft(draft);
    const before = await readPendingInput(name);
    at += 60_000;
    const writes = [
      () => store.putIntakeDraft({ ...draft, updatedAt: 2 }),
      () => store.removeIntakeDraft(draft.libraryId, draft.id),
      () => store.enqueueReadingProgress(secondOperation),
      () => store.retryReadingProgress(readingOperation.operationId, at),
      () =>
        store.replaceTerminalReadingProgress(
          readingOperation.operationId,
          secondOperation,
        ),
      () => store.removeTerminalReadingProgress(readingOperation.operationId),
    ];
    for (const write of writes)
      await expect(write()).rejects.toBeInstanceOf(LocalAccessExpiredError);
    expect(await readPendingInput(name)).toBe(before);
  });

  it("keeps its open store when the server confirms it", async () => {
    let at = Date.now();
    await seedPartition(scopeA, { at, expiresAt: at + 60_000 });
    const tab = openTab({ verified: false, now: () => at });
    await becomes(tab, "ready");
    const store = tab.store();
    const queued = store.enqueueReadingProgress(secondOperation);
    tab.session.setVerified(true);
    expect(await queued).toMatchObject({ kind: "enqueued" });
    await waitFor(() => {
      expect(tab.fetch).toHaveBeenCalled();
    });
    expect(tab.store()).toBe(store);
    // Confirmed sessions write without a lease again.
    at += 60_000;
    await store.putIntakeDraft(draft);
  });

  it("ends when its data is deleted", async () => {
    const name = await seedPartition(scopeA);
    const tab = openTab({ verified: false });
    await becomes(tab, "ready");
    expect(await tab.session.erase(1)).toEqual({ kind: "erased" });
    expect(tab.erasure()).toBe("complete");
    expect(tab.onLost).toHaveBeenCalledTimes(1);
    expect(records.readHint()).toBeNull();
    expect(await partitionNames()).not.toContain(name);
  });
});

describe("deleting local data", () => {
  it("removes the partition for good and nothing else", async () => {
    const name = await seedPartition(scopeA);
    const nameB = await seedPartition(scopeB);
    const beforeB = await readPendingInput(nameB);
    records.writePendingRevocation({
      accountId: scopeB.accountId,
      requestedAt: 7,
    });
    const tab = openTab();
    await becomes(tab, "ready");
    const oldStore = tab.store();
    expect(await oldStore.countUnsyncedInput()).toBe(1);
    tab.fetch.mockClear();
    expect(await tab.session.erase(1)).toEqual({ kind: "erased" });
    expect(tab.erasure()).toBe("complete");
    expect(records.readErased()).toMatchObject({
      partitionName: name,
      state: "erased",
    });
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).toEqual({
      accountId: scopeB.accountId,
      requestedAt: 7,
    });
    expect(await partitionNames()).toEqual([nameB]);
    expect(await readPendingInput(nameB)).toBe(beforeB);
    // Neither a late write, nor another open, nor a wake-up recreates it.
    await expect(
      (async () => oldStore.enqueueReadingProgress(secondOperation))(),
    ).rejects.toThrow();
    const reloaded = openTab();
    await becomes(reloaded, "erased");
    leavePage();
    returnToPage();
    window.dispatchEvent(new Event("focus"));
    await lockIsFree();
    expect(reloaded.erasure()).toBe("complete");
    expect(tab.fetch).not.toHaveBeenCalled();
    expect(reloaded.fetch).not.toHaveBeenCalled();
    expect(await partitionNames()).toEqual([nameB]);
  });

  it("asks again when unsent input was added meanwhile", async () => {
    const name = await seedPartition(scopeA);
    const tab = openTab();
    const other = openTab();
    await becomes(tab, "ready");
    await becomes(other, "ready");
    await other.store().putIntakeDraft(draft);
    const before = await readPendingInput(name);
    expect(await tab.session.erase(1)).toEqual({ kind: "changed", count: 2 });
    expect(records.readErased()).toBeNull();
    expect(records.readHint()).not.toBeNull();
    expect(await readPendingInput(name)).toBe(before);
    await becomes(tab, "ready");
    await becomes(other, "ready");
    // Both tabs continue where they were.
    await other.store().enqueueReadingProgress(secondOperation);
    expect(await tab.store().countUnsyncedInput()).toBe(3);
  });

  it("pauses writes in every tab while it counts", async () => {
    const name = await seedPartition(scopeA);
    const before = await readPendingInput(name);
    const tab = openTab();
    const other = openTab();
    await becomes(tab, "ready");
    await becomes(other, "ready");
    const otherStore = other.store();
    const counting = deferred();
    const store = tab.store();
    const count = store.countUnsyncedInput.bind(store);
    vi.spyOn(store, "countUnsyncedInput").mockImplementation(async () => {
      await counting.promise;
      return (await count()) + 1;
    });
    const erasing = tab.session.erase(1);
    await becomes(other, "opening");
    for (const write of [
      () => otherStore.enqueueReadingProgress(secondOperation),
      () => otherStore.putIntakeDraft(draft),
      () => store.putIntakeDraft(draft),
    ])
      await expect(write()).rejects.toBeInstanceOf(LocalStorePausedError);
    expect(await readPendingInput(name)).toBe(before);
    counting.resolve();
    expect(await erasing).toEqual({ kind: "changed", count: 2 });
    await becomes(other, "ready");
    await otherStore.putIntakeDraft(draft);
  });

  it("closes other tabs and lets them reopen after a sign-in", async () => {
    await seedPartition(scopeA);
    const tab = openTab();
    const other = openTab();
    await becomes(tab, "ready");
    await becomes(other, "ready");
    expect(await tab.session.erase(1)).toEqual({ kind: "erased" });
    await becomes(other, "erased");
    await waitFor(() => {
      expect(other.erasure()).toBe("complete");
    });
    // What a sign-in elsewhere does.
    records.clearErased();
    hint();
    const channel = new BroadcastChannel("legivum-session");
    channel.postMessage("erasure-changed");
    channel.close();
    await becomes(other, "ready");
    expect(await other.store().countUnsyncedInput()).toBe(0);
  });

  it("reports success only once a blocking tab has closed", async () => {
    const name = await seedPartition(scopeA);
    const blocker = await blockingHandle(name);
    const tab = openTab({ holdLimitMs: 50 });
    await becomes(tab, "ready");
    expect(await tab.session.erase(1)).toEqual({ kind: "blocked" });
    expect(tab.erasure()).toBe("pending");
    expect(records.readErased()).toMatchObject({ state: "deleting" });
    // Signing out does not wait for the deletion.
    expect(await lockIsFree()).toBe(true);
    blocker.close();
    await waitFor(() => {
      expect(tab.erasure()).toBe("complete");
    });
    expect(records.readErased()).toMatchObject({ state: "erased" });
    expect(await partitionNames()).toEqual([]);
  });

  it("does not restore the marker after a later sign-in", async () => {
    const name = await seedPartition(scopeA);
    const blocker = await blockingHandle(name);
    const tab = openTab({ holdLimitMs: 50 });
    await becomes(tab, "ready");
    expect(await tab.session.erase(1)).toEqual({ kind: "blocked" });
    tab.session.stop();
    // The sign-in holds the lock while the queued deletion finishes.
    const gone = deferred();
    const signIn = withSessionLock("exclusive", async () => {
      blocker.close();
      await waitFor(async () => {
        expect(await partitionNames()).toEqual([]);
      });
      records.clearErased();
      hint();
      gone.resolve();
    });
    await gone.promise;
    await signIn;
    await lockIsFree();
    await lockIsFree();
    expect(records.readErased()).toBeNull();
    const next = openTab();
    await becomes(next, "ready");
  });

  it("does not keep the lock while an open waits for a deletion", async () => {
    const name = await seedPartition(scopeA);
    const blocker = await blockingHandle(name);
    const deletion = Dexie.delete(name);
    const tab = openTab({ holdLimitMs: 50 });
    expect(await lockIsFree()).toBe(true);
    expect(tab.kind()).toBe("opening");
    records.writeErased({
      partitionName: name,
      state: "deleting",
      nonce: "n",
      updatedAt: 1,
    });
    blocker.close();
    await deletion;
    // The late open sees the marker and never publishes its store.
    await becomes(tab, "erased");
    expect(tab.states.map((state) => state.kind)).not.toContain("ready");
  });

  it("never publishes a store that raced a deletion", async () => {
    await seedPartition(scopeA);
    const first = openTab();
    await becomes(first, "ready");
    const erasing = first.session.erase(1);
    const second = openTab();
    expect(await erasing).toEqual({ kind: "erased" });
    await becomes(second, "erased");
    expect(second.states.map((state) => state.kind)).not.toContain("ready");
    expect(await partitionNames()).toEqual([]);
  });

  it("closes a raw handle permanently", async () => {
    const name = await seedPartition(scopeA);
    const raw = new OfflineDatabase(name);
    await raw.open();
    await Dexie.delete(name);
    await expect(raw.metadata.toArray()).rejects.toMatchObject({
      name: "DatabaseClosedError",
    });
    expect(await partitionNames()).toEqual([]);
  });
});

describe("the deletion marker after a reload", () => {
  it("corrects a finished deletion", async () => {
    const name = await seedPartition(scopeA);
    await deletePartitions();
    records.writeErased({
      partitionName: name,
      state: "deleting",
      nonce: "n",
      updatedAt: 1,
    });
    const tab = openTab();
    await waitFor(() => {
      expect(records.readErased()).toMatchObject({ state: "erased" });
    });
    expect(tab.erasure()).toBe("complete");
    expect(await partitionNames()).toEqual([]);
  });

  it("finishes a confirmed deletion", async () => {
    records.writeErased({
      partitionName: await seedPartition(scopeA),
      state: "deleting",
      nonce: "n",
      updatedAt: 1,
    });
    const tab = openTab();
    await waitFor(() => {
      expect(tab.erasure()).toBe("complete");
    });
    expect(await partitionNames()).toEqual([]);
  });

  it("never deletes for a marker it cannot read", async () => {
    const name = await seedPartition(scopeA);
    const before = await readPendingInput(name);
    window.localStorage.setItem(LOCAL_DATA_ERASED_KEY, "{");
    const tab = openTab();
    await waitFor(() => {
      expect(tab.erasure()).toBe("unknown");
    });
    expect(await tab.session.erase(1)).toEqual({ kind: "failed" });
    expect(await readPendingInput(name)).toBe(before);
  });

  it("does not know the state where databases cannot be listed", async () => {
    const name = await seedPartition(scopeA);
    records.writeErased({
      partitionName: name,
      state: "deleting",
      nonce: "n",
      updatedAt: 1,
    });
    const list = vi
      .spyOn(indexedDB, "databases")
      .mockRejectedValue(new Error("not listed"));
    const tab = openTab();
    await waitFor(() => {
      expect(tab.erasure()).toBe("unknown");
    });
    list.mockRestore();
    expect(await partitionNames()).toEqual([name]);
  });

  it("leaves another account's partition alone", async () => {
    const nameA = await seedPartition(scopeA);
    const nameB = await seedPartition(scopeB);
    const before = await readPendingInput(nameB);
    records.writeErased({
      partitionName: nameA,
      state: "deleting",
      nonce: "n",
      updatedAt: 1,
    });
    const tab = openTab({ scope: scopeB });
    await becomes(tab, "ready");
    expect(await readPendingInput(nameB)).toBe(before);
    expect(records.readErased()).toMatchObject({ partitionName: nameA });
    expect(await partitionNames()).toEqual(
      expect.arrayContaining([nameA, nameB]),
    );
  });
});

describe("a store the browser closed", () => {
  it("reopens after returning from the page cache", async () => {
    await seedPartition(scopeA);
    const tab = openTab();
    await becomes(tab, "ready");
    const store = tab.store();
    leavePage();
    await expect((async () => store.countUnsyncedInput())()).rejects.toThrow();
    // Nothing is opened while the page is in the cache.
    const opened = vi.spyOn(OfflineDatabase.prototype, "open");
    await new Promise((resolve) => setTimeout(resolve, 20));
    await lockIsFree();
    expect(opened).not.toHaveBeenCalled();
    returnToPage();
    await waitFor(() => {
      expect(tab.kind()).toBe("ready");
      expect(tab.store()).not.toBe(store);
    });
    await tab.store().enqueueReadingProgress(secondOperation);
    expect(await tab.store().countUnsyncedInput()).toBe(2);
  });

  it("reopens once after a forced close", async () => {
    const tracked = trackConnections();
    await seedPartition(scopeA);
    const tab = openTab();
    await becomes(tab, "ready");
    const store = tab.store();
    tracked.forceClose();
    await waitFor(() => {
      expect(tab.kind()).toBe("ready");
      expect(tab.store()).not.toBe(store);
    });
    await tab.store().putIntakeDraft(draft);
    expect(tab.onLost).not.toHaveBeenCalled();
  });

  it("stops after one failed reopen", async () => {
    const tracked = trackConnections();
    await seedPartition(scopeA);
    const tab = openTab();
    await becomes(tab, "ready");
    const open = vi
      .spyOn(OfflineDatabase.prototype, "open")
      .mockImplementation(() =>
        Dexie.Promise.reject(new Error("The disk is gone.")),
      );
    tracked.forceClose();
    await becomes(tab, "error");
    await lockIsFree();
    expect(open).toHaveBeenCalledTimes(1);
  });

  it.each(["forced close", "page cache"])(
    "does not recreate cleared site data after a %s",
    async (cause) => {
      const tracked = trackConnections();
      await seedPartition(scopeA);
      const tab = openTab();
      await becomes(tab, "ready");
      if (cause === "page cache") leavePage();
      // Clearing site data closes the connection, then removes everything.
      else tracked.connections.at(-1)?.close();
      await deletePartitions();
      window.localStorage.clear();
      if (cause === "page cache") returnToPage();
      else tracked.connections.at(-1)?.dispatchEvent(new Event("close"));
      await waitFor(() => {
        expect(tab.onLost).toHaveBeenCalledTimes(1);
      });
      await becomes(tab, "error");
      expect(await partitionNames()).toEqual([]);
    },
  );

  it("starts over once the server confirms the session again", async () => {
    const tracked = trackConnections();
    await seedPartition(scopeA);
    // Storage stays blocked, so no hint can be written: still no loop.
    const tab = openTab({ onLost: () => Promise.resolve("reopen") });
    await becomes(tab, "ready");
    tracked.connections.at(-1)?.close();
    await deletePartitions();
    window.localStorage.clear();
    tracked.connections.at(-1)?.dispatchEvent(new Event("close"));
    await waitFor(() => {
      expect(tab.onLost).toHaveBeenCalledTimes(1);
      expect(tab.kind()).toBe("ready");
    });
    expect(await tab.store().countUnsyncedInput()).toBe(0);
    await lockIsFree();
    expect(tab.onLost).toHaveBeenCalledTimes(1);
  });

  it("stays closed when this app closed it", async () => {
    const opened = vi.spyOn(OfflineDatabase.prototype, "open");
    await seedPartition(scopeA);
    const rejected = vi.fn<typeof globalThis.fetch>(() =>
      Promise.resolve(new Response("unauthorized", { status: 401 })),
    );
    opened.mockClear();
    const tab = openTab({
      client: createLegivumApiClient({ baseUrl: origin, fetch: rejected }),
    });
    await becomes(tab, "error");
    await lockIsFree();
    expect(opened).toHaveBeenCalledTimes(1);
    expect(tab.onLost).not.toHaveBeenCalled();
  });

  it("reports a schema upgrade by another tab without touching the marker", async () => {
    const name = await seedPartition(scopeA);
    const tab = openTab();
    await becomes(tab, "ready");
    const upgraded = await new Promise<IDBDatabase>((resolve, reject) => {
      const request = indexedDB.open(name, 9_999);
      request.onsuccess = () => {
        resolve(request.result);
      };
      request.onerror = () => {
        reject(request.error ?? new Error("Upgrade failed."));
      };
    });
    extraHandles.push(upgraded);
    await becomes(tab, "error");
    expect(records.readErased()).toBeNull();
    expect(tab.onLost).not.toHaveBeenCalled();
  });

  it.each([0, 1, 2, 4, 6, 10, 15, 25])(
    "recovers when the page leaves %i ms into opening",
    async (wait) => {
      await seedPartition(scopeA);
      const tab = openTab();
      await new Promise((resolve) => setTimeout(resolve, wait));
      leavePage();
      await new Promise((resolve) => setTimeout(resolve, 20));
      returnToPage();
      await becomes(tab, "ready");
      await waitFor(async () => {
        expect(await tab.store().countUnsyncedInput()).toBe(1);
      });
      expect(tab.onLost).not.toHaveBeenCalled();
    },
  );

  it("ends an offline session whose site data was cleared", async () => {
    const tracked = trackConnections();
    await seedPartition(scopeA);
    const tab = openTab({ verified: false });
    await becomes(tab, "ready");
    tracked.connections.at(-1)?.close();
    await deletePartitions();
    window.localStorage.clear();
    tracked.connections.at(-1)?.dispatchEvent(new Event("close"));
    await waitFor(() => {
      expect(tab.onLost).toHaveBeenCalledTimes(1);
    });
    expect(tab.kind()).toBe("error");
    expect(await partitionNames()).toEqual([]);
  });

  it("asks about the session no more once it was stopped", async () => {
    const blocker = await blockingHandle(await seedPartition(scopeA));
    const tab = openTab({ verified: false });
    await becomes(tab, "ready");
    const erasing = tab.session.erase(1);
    // Past the point of no return, but before the deletion has finished.
    await waitFor(() => {
      expect(records.readErased()).toMatchObject({ state: "deleting" });
    });
    tab.session.stop();
    blocker.close();
    expect(await erasing).toEqual({ kind: "erased" });
    await lockIsFree();
    expect(tab.onLost).not.toHaveBeenCalled();
  });
});

describe("without Web Locks", () => {
  beforeEach(() => {
    vi.spyOn(Navigator.prototype, "locks", "get").mockReturnValue(
      undefined as never,
    );
  });

  it("reopens a paused tab after a deletion and a new sign-in", async () => {
    await seedPartition(scopeA);
    const tab = openTab();
    const other = openTab();
    await becomes(tab, "ready");
    await becomes(other, "ready");
    expect(await tab.session.erase(1)).toEqual({ kind: "erased" });
    await becomes(other, "erased");
    records.clearErased();
    hint();
    const channel = new BroadcastChannel("legivum-session");
    channel.postMessage("erasure-changed");
    channel.close();
    await becomes(other, "ready");
    await other.store().putIntakeDraft(draft);
  });

  it("stops waiting for a tab that never finished deleting", async () => {
    await seedPartition(scopeA);
    const tab = openTab({ holdLimitMs: 50 });
    await becomes(tab, "ready");
    const channel = new BroadcastChannel("legivum-session");
    channel.postMessage("partition-closing");
    channel.close();
    await becomes(tab, "opening");
    await becomes(tab, "ready");
    await tab.store().putIntakeDraft(draft);
  });
});
