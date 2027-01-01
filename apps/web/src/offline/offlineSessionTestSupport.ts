import {
  deriveLocalPartitionName,
  openDexieLocalDataStore,
} from "./dexieLocalDataStore";
import type { LocalDataScope } from "./localDataStore";
import type { StoredChange } from "../local/localData";

export const offlineLibraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
export const readingOperation = {
  operationId: "01989d56-e1db-7d8f-8f38-4f4b5ec04f01",
  readingId: "01989d56-e1db-7d8f-8f38-4f4b5ec04f02",
  readingAttemptId: "01989d56-e1db-7d8f-8f38-4f4b5ec04f03",
  expectedRevision: 1,
  unit: "Page",
  value: 12,
  observedAt: null,
  createdAt: 1,
} as const;

/** A partition as a finished library sync leaves it, plus one unsent write. */
export async function seedPartition(
  scope: LocalDataScope,
  { expiresAt = Date.now() + 3_600_000, at = Date.now() } = {},
): Promise<string> {
  const store = await openDexieLocalDataStore(scope);
  try {
    let checkpoint = await store.initializeLibrarySync(at);
    await store.applyLibraryPullPage(
      checkpoint.revision,
      {
        phase: "Baseline",
        items: [
          {
            libraryId: offlineLibraryId,
            state: "Upserted",
            version: "1",
            library: {
              id: offlineLibraryId,
              name: "Saved shelf",
              description: null,
              isVisibleOnProfile: false,
              role: "Owner",
              createdAt: "2026-01-01T00:00:00Z",
              joinedAt: "2026-01-01T00:00:00Z",
            },
          },
        ],
        nextCursor: "seed_baseline",
        hasMore: true,
        offlineAccessExpiresAt: null,
      },
      at,
    );
    const next = await store.readLibrarySyncCheckpoint();
    if (next === null) throw new Error("Missing seeded checkpoint.");
    checkpoint = next;
    await store.applyLibraryPullPage(
      checkpoint.revision,
      {
        phase: "Changes",
        items: [],
        nextCursor: "seed_changes",
        hasMore: false,
        offlineAccessExpiresAt: new Date(expiresAt).toISOString(),
      },
      at,
    );
    await store.writeLayer([waitingChange(readingOperation)]);
  } finally {
    store.close();
  }
  return deriveLocalPartitionName(scope);
}

/** A refused change in the layer's queue: it waits for the person. */
export const waitingChange = ({
  operationId,
}: {
  readonly operationId: string;
}) => ({
  collection: "change" as const,
  id: operationId,
  body: JSON.stringify({
    id: operationId,
    operation: "applySyncReadingProgress",
    about: [`reading ${readingOperation.readingId}`],
    title: null,
    method: "PUT",
    path: `/sync/operations/${operationId}/reading-progress`,
    body: {},
    createdAt: new Date(readingOperation.createdAt).toISOString(),
    state: "conflict",
    attempts: 1,
    nextAttemptAt: new Date(readingOperation.createdAt).toISOString(),
    refusal: "409 legivum.sync.revision_conflict",
    before: [],
    after: [],
  } satisfies StoredChange),
});

/** Every stored outbox and draft row, exactly as IndexedDB holds it. */
export async function readPendingInput(name: string): Promise<string> {
  const database = await new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(name);
    request.onsuccess = () => {
      resolve(request.result);
    };
    request.onerror = () => {
      reject(request.error ?? new Error("IndexedDB open failed."));
    };
  });
  try {
    const rows = await Promise.all(
      ["layer", "intakeDrafts"].map(
        (table) =>
          new Promise<unknown>((resolve, reject) => {
            const request = database
              .transaction(table)
              .objectStore(table)
              .getAll();
            request.onsuccess = () => {
              resolve(request.result);
            };
            request.onerror = () => {
              reject(request.error ?? new Error("IndexedDB read failed."));
            };
          }),
      ),
    );
    return JSON.stringify(rows);
  } finally {
    database.close();
  }
}

export async function partitionNames(): Promise<string[]> {
  return (await indexedDB.databases())
    .map((database) => database.name ?? "")
    .filter((name) => name.startsWith("legivum-offline-"));
}

export async function deletePartitions(): Promise<void> {
  await Promise.all(
    (await partitionNames()).map(
      (name) =>
        new Promise<void>((resolve) => {
          const request = indexedDB.deleteDatabase(name);
          request.onsuccess = () => {
            resolve();
          };
          request.onerror = () => {
            resolve();
          };
        }),
    ),
  );
}

export function deferred<T = void>() {
  let resolve: (value: T) => void = () => undefined;
  const promise = new Promise<T>((complete) => {
    resolve = complete;
  });
  return { promise, resolve };
}
