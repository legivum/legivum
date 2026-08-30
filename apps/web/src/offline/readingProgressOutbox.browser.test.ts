import Dexie, { type Table } from "dexie";
import { afterEach, describe, expect, it } from "vitest";

import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import {
  LOCAL_READING_PROGRESS_OUTBOX_LIMIT,
  type OfflineLibraryProjection,
  type ReadingProgressOutboxIntent,
  type ReadingProgressOutboxOperation,
} from "./localDataStore";

const accountId = "00000000-0000-0000-0000-0000000000a1";
const instanceOrigin = "https://library.example";
const now = Date.parse("2026-08-30T10:00:00.000Z");
const openedStores: Awaited<ReturnType<typeof openDexieLocalDataStore>>[] = [];
const databaseNames: string[] = [];

afterEach(async () => {
  for (const store of openedStores.splice(0)) store.close();
  await Promise.all(databaseNames.splice(0).map((name) => Dexie.delete(name)));
});

describe("reading progress outbox", () => {
  it("upgrades version one without losing cached projections", async () => {
    const databaseName = createDatabaseName();
    await seedVersionOne(databaseName);

    const store = await openStore(databaseName);

    await expect(store.readLibraryPage(null)).resolves.toMatchObject({
      items: [{ id: "library-1", name: "Library one" }],
    });
    await expect(store.listReadingProgressOutbox()).resolves.toEqual([]);
  });

  it("patches the unreleased version-two preview index before claiming", async () => {
    const databaseName = createDatabaseName();
    await seedLegacyVersionTwo(databaseName);

    const store = await openStore(databaseName);

    await expect(
      store.claimDueReadingProgress({
        leaseDurationMs: 30_000,
        limit: 1,
        now,
        workerId: "preview-upgrade-worker",
      }),
    ).resolves.toMatchObject([{ readingAttemptId: "preview-attempt" }]);
  });

  it("enqueues an immutable sanitized intent and rejects a second unresolved intent for the same attempt", async () => {
    const store = await openStore(createDatabaseName());
    const intent = progressIntent(1, "attempt-1");

    await expect(store.enqueueReadingProgress(intent)).resolves.toMatchObject({
      kind: "enqueued",
      operation: {
        ...intent,
        attemptCount: 0,
        failureCode: null,
        leaseOwner: null,
        state: "Pending",
      },
    });
    await expect(
      store.enqueueReadingProgress(progressIntent(2, "attempt-1")),
    ).resolves.toMatchObject({ kind: "already-unresolved" });

    const stored = await store.listReadingProgressOutbox("attempt-1");
    expect(stored).toHaveLength(1);
    expect(JSON.stringify(stored)).not.toContain("csrf");
    expect(JSON.stringify(stored)).not.toContain("cookie");
  });

  it("allows only one tab to claim an operation and recovers it after lease expiry", async () => {
    const databaseName = createDatabaseName();
    const first = await openStore(databaseName);
    const second = await openStore(databaseName);
    await first.enqueueReadingProgress(progressIntent(1, "attempt-1"));

    const [firstClaims, secondClaims] = await Promise.all([
      first.claimDueReadingProgress({
        leaseDurationMs: 30_000,
        limit: 20,
        now,
        workerId: "worker-a",
      }),
      second.claimDueReadingProgress({
        leaseDurationMs: 30_000,
        limit: 20,
        now,
        workerId: "worker-b",
      }),
    ]);

    expect(firstClaims.length + secondClaims.length).toBe(1);
    await expect(
      first.claimDueReadingProgress({
        leaseDurationMs: 30_000,
        limit: 20,
        now: now + 29_999,
        workerId: "worker-c",
      }),
    ).resolves.toEqual([]);
    await expect(
      first.claimDueReadingProgress({
        leaseDurationMs: 30_000,
        limit: 20,
        now: now + 30_000,
        workerId: "worker-c",
      }),
    ).resolves.toMatchObject([{ leaseOwner: "worker-c" }]);
  });

  it("prevents a stale lease owner from deleting or changing an operation", async () => {
    const store = await openStore(createDatabaseName());
    const intent = progressIntent(1, "attempt-1");
    await store.enqueueReadingProgress(intent);
    await store.claimDueReadingProgress({
      leaseDurationMs: 30_000,
      limit: 20,
      now,
      workerId: "current-worker",
    });

    await expect(
      store.completeReadingProgress(intent.operationId, "stale-worker"),
    ).resolves.toBe(false);
    await expect(
      store.recordReadingProgressFailure(intent.operationId, "stale-worker", {
        failureCode: "network",
        nextAttemptAt: now + 5_000,
        state: "Retryable",
      }),
    ).resolves.toBe(false);
    await expect(store.listReadingProgressOutbox()).resolves.toMatchObject([
      { leaseOwner: "current-worker", state: "Pending" },
    ]);

    await expect(
      store.recordReadingProgressFailure(intent.operationId, "current-worker", {
        failureCode: "legivum.sync.revision_conflict",
        nextAttemptAt: now,
        state: "Conflict",
      }),
    ).resolves.toBe(true);
    await expect(store.listReadingProgressOutbox()).resolves.toMatchObject([
      {
        attemptCount: 1,
        failureCode: "legivum.sync.revision_conflict",
        leaseOwner: null,
        state: "Conflict",
      },
    ]);
  });

  it("retries recoverable failures and atomically replaces terminal operations", async () => {
    const store = await openStore(createDatabaseName());
    const first = progressIntent(1, "attempt-1");
    await store.enqueueReadingProgress(first);
    await store.claimDueReadingProgress({
      leaseDurationMs: 30_000,
      limit: 1,
      now,
      workerId: "worker-a",
    });
    await store.recordReadingProgressFailure(first.operationId, "worker-a", {
      failureCode: "network",
      nextAttemptAt: now + 5_000,
      state: "Retryable",
    });

    await expect(
      store.retryReadingProgress(first.operationId, now + 1_000),
    ).resolves.toBe(true);
    await expect(store.listReadingProgressOutbox()).resolves.toMatchObject([
      {
        attemptCount: 0,
        failureCode: null,
        nextAttemptAt: now + 1_000,
        state: "Pending",
      },
    ]);

    await store.claimDueReadingProgress({
      leaseDurationMs: 30_000,
      limit: 1,
      now: now + 1_000,
      workerId: "worker-b",
    });
    await store.recordReadingProgressFailure(first.operationId, "worker-b", {
      failureCode: "legivum.sync.revision_conflict",
      nextAttemptAt: now + 1_000,
      state: "Conflict",
    });
    const replacement = {
      ...progressIntent(2, "attempt-1"),
      expectedRevision: "9",
    };

    await expect(
      store.replaceTerminalReadingProgress(first.operationId, replacement),
    ).resolves.toMatchObject({ kind: "replaced" });
    await expect(store.listReadingProgressOutbox()).resolves.toMatchObject([
      {
        expectedRevision: "9",
        operationId: replacement.operationId,
        state: "Pending",
      },
    ]);
    await expect(
      store.removeTerminalReadingProgress(replacement.operationId),
    ).resolves.toBe(false);
  });

  it("clears cached projections without silently deleting pending personal data", async () => {
    const store = await openStore(createDatabaseName());
    const intent = progressIntent(1, "attempt-1");
    await store.enqueueReadingProgress(intent);
    await store.replaceLibraryPage({
      cursor: null,
      fetchedAt: new Date(now).toISOString(),
      items: [library()],
      nextCursor: null,
    });

    await store.clear();

    await expect(store.readLibraryPage(null)).resolves.toBeNull();
    await expect(store.listReadingProgressOutbox()).resolves.toMatchObject([
      { operationId: intent.operationId },
    ]);
  });

  it("does not claim or expose a locally tampered operation", async () => {
    const databaseName = createDatabaseName();
    const store = await openStore(databaseName);
    const intent = progressIntent(1, "attempt-1");
    await store.enqueueReadingProgress(intent);

    const database = new VersionTwoDatabase(databaseName);
    await database.open();
    await database.table("readingProgressOutbox").update(intent.operationId, {
      value: "credential-canary-not-a-number",
    });
    database.close();

    await expect(
      store.claimDueReadingProgress({
        leaseDurationMs: 30_000,
        limit: 20,
        now,
        workerId: "bounded-worker",
      }),
    ).resolves.toEqual([]);
    await expect(store.listReadingProgressOutbox()).resolves.toEqual([]);

    const replacement = progressIntent(2, "attempt-1");
    await expect(
      store.enqueueReadingProgress(replacement),
    ).resolves.toMatchObject({
      kind: "enqueued",
      operation: { operationId: replacement.operationId },
    });
    await expect(store.listReadingProgressOutbox()).resolves.toMatchObject([
      { operationId: replacement.operationId, value: replacement.value },
    ]);
  });

  it("fails loudly at 10,000 records and repeatedly claims without scanning terminal debt", async () => {
    const databaseName = createDatabaseName();
    const store = await openStore(databaseName);
    await seedVersionTwoOutbox(
      databaseName,
      LOCAL_READING_PROGRESS_OUTBOX_LIMIT - 1,
      19,
    );

    const enqueueStartedAt = performance.now();
    await expect(
      store.enqueueReadingProgress(
        progressIntent(
          LOCAL_READING_PROGRESS_OUTBOX_LIMIT,
          `attempt-${LOCAL_READING_PROGRESS_OUTBOX_LIMIT.toString()}`,
        ),
      ),
    ).resolves.toMatchObject({ kind: "enqueued" });
    const enqueueDurationMs = performance.now() - enqueueStartedAt;

    await expect(
      store.enqueueReadingProgress(
        progressIntent(
          LOCAL_READING_PROGRESS_OUTBOX_LIMIT + 1,
          `attempt-${(LOCAL_READING_PROGRESS_OUTBOX_LIMIT + 1).toString()}`,
        ),
      ),
    ).resolves.toEqual({ kind: "full" });

    const claimStartedAt = performance.now();
    const claimed: ReadingProgressOutboxOperation[] = [];
    for (let index = 0; index < 20; index += 1) {
      claimed.push(
        ...(await store.claimDueReadingProgress({
          leaseDurationMs: 30_000,
          limit: 1,
          now,
          workerId: `bounded-worker-${index.toString()}`,
        })),
      );
    }
    const repeatedClaimDurationMs = performance.now() - claimStartedAt;

    expect(claimed).toHaveLength(20);
    expect(enqueueDurationMs).toBeLessThan(1_000);
    expect(repeatedClaimDurationMs).toBeLessThan(2_000);
    console.info(
      `M2-OUT-001 baseline: 10,000 records (9,980 terminal) enqueue=${enqueueDurationMs.toFixed(1)}ms repeatedClaim20=${repeatedClaimDurationMs.toFixed(1)}ms`,
    );
  });
});

function createDatabaseName(): string {
  const name = `legivum-offline-test-${crypto.randomUUID()}`;
  databaseNames.push(name);
  return name;
}

async function openStore(databaseName: string) {
  const store = await openDexieLocalDataStore(
    { accountId, instanceOrigin },
    { databaseName },
  );
  openedStores.push(store);
  return store;
}

function progressIntent(
  sequence: number,
  readingAttemptId: string,
): ReadingProgressOutboxIntent {
  return {
    createdAt: now,
    expectedRevision: "3",
    observedAt: "2026-08-30T10:00:00.000Z",
    operationId: `018f1e3a-7a00-7000-8000-${sequence.toString(16).padStart(12, "0")}`,
    readingId: "reading-1",
    readingAttemptId,
    unit: "Page",
    value: 42 + sequence,
  };
}

function library(): OfflineLibraryProjection {
  return {
    createdAt: "2026-08-30T09:00:00.000Z",
    description: null,
    id: "library-1",
    isVisibleOnProfile: false,
    joinedAt: "2026-08-30T09:00:00.000Z",
    name: "Library one",
    role: "Owner",
  };
}

interface VersionOneMetadata {
  readonly key: string;
  readonly accountId: string;
  readonly instanceOrigin: string;
  readonly schemaVersion: number;
}

interface VersionOnePage {
  readonly key: string;
  readonly itemIds: readonly string[];
  readonly nextCursor: string | null;
  readonly fetchedAt: string;
}

class VersionOneDatabase extends Dexie {
  readonly metadata!: Table<VersionOneMetadata, string>;
  readonly libraries!: Table<OfflineLibraryProjection, string>;
  readonly libraryPages!: Table<VersionOnePage, string>;

  constructor(name: string) {
    super(name);
    this.version(1).stores({
      metadata: "key",
      libraries: "id",
      libraryPages: "key",
      books: "id",
      bookPages: "key",
    });
  }
}

class VersionTwoDatabase extends Dexie {
  readonly readingProgressOutbox!: Table<
    ReadingProgressOutboxOperation,
    string
  >;

  constructor(name: string) {
    super(name);
    this.version(2).stores({
      metadata: "key",
      libraries: "id",
      libraryPages: "key",
      books: "id",
      bookPages: "key",
      readingProgressOutbox:
        "operationId,&readingAttemptId,[state+nextAttemptAt],leaseExpiresAt",
    });
  }
}

class LegacyVersionTwoDatabase extends Dexie {
  readonly metadata!: Table<VersionOneMetadata, string>;
  readonly readingProgressOutbox!: Table<
    ReadingProgressOutboxOperation,
    string
  >;

  constructor(name: string) {
    super(name);
    this.version(2).stores({
      metadata: "key",
      libraries: "id",
      libraryPages: "key",
      books: "id",
      bookPages: "key",
      readingProgressOutbox:
        "operationId,&readingAttemptId,nextAttemptAt,leaseExpiresAt,state",
    });
  }
}

async function seedVersionOne(databaseName: string): Promise<void> {
  const database = new VersionOneDatabase(databaseName);
  await database.open();
  await database.transaction(
    "rw",
    database.metadata,
    database.libraries,
    database.libraryPages,
    async () => {
      await database.metadata.add({
        accountId,
        instanceOrigin,
        key: "scope",
        schemaVersion: 1,
      });
      await database.libraries.add(library());
      await database.libraryPages.add({
        fetchedAt: new Date(now).toISOString(),
        itemIds: ["library-1"],
        key: "first",
        nextCursor: null,
      });
    },
  );
  database.close();
}

async function seedLegacyVersionTwo(databaseName: string): Promise<void> {
  const database = new LegacyVersionTwoDatabase(databaseName);
  await database.open();
  const intent = progressIntent(1, "preview-attempt");
  await database.transaction(
    "rw",
    database.metadata,
    database.readingProgressOutbox,
    async () => {
      await database.metadata.add({
        accountId,
        instanceOrigin,
        key: "scope",
        schemaVersion: 2,
      });
      await database.readingProgressOutbox.add({
        ...intent,
        attemptCount: 0,
        expectedRevision: String(intent.expectedRevision),
        failureCode: null,
        leaseExpiresAt: 0,
        leaseOwner: null,
        nextAttemptAt: now,
        state: "Pending",
      });
    },
  );
  database.close();
}

async function seedVersionTwoOutbox(
  databaseName: string,
  count: number,
  pendingCount = count,
): Promise<void> {
  const database = new VersionTwoDatabase(databaseName);
  await database.open();
  const operations = Array.from({ length: count }, (_, index) => {
    const intent = progressIntent(
      index + 1,
      `seed-attempt-${index.toString()}`,
    );
    const pending = index >= count - pendingCount;
    return {
      ...intent,
      attemptCount: 0,
      expectedRevision: String(intent.expectedRevision),
      failureCode: pending ? null : "legivum.sync.revision_conflict",
      leaseExpiresAt: 0,
      leaseOwner: null,
      nextAttemptAt: now,
      state: pending ? ("Pending" as const) : ("Conflict" as const),
    };
  });
  await database.readingProgressOutbox.bulkAdd(operations);
  database.close();
}
