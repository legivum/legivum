import {
  deriveLocalPartitionName,
  openDexieLocalDataStore,
} from "./dexieLocalDataStore";
import type { LocalDataScope } from "./localDataStore";
import {
  browserLocalStorage,
  createSessionRecords,
  erasedMarkerBlocks,
} from "./sessionHint";
import { SESSION_HOLD_LIMIT_MS, withSessionLock } from "./sessionLock";

/** `undefined` where the browser cannot list its databases. */
export async function localPartitionExists(
  name: string,
): Promise<boolean | undefined> {
  // Missing in older browsers, whatever the DOM types say.
  const list = (indexedDB as { databases?: IDBFactory["databases"] }).databases;
  if (list === undefined) return undefined;
  const databases = await list.call(indexedDB);
  // An aborted creation may leave a version 0 entry behind: it holds nothing.
  return databases.some(
    (database) => database.name === name && database.version !== 0,
  );
}

/**
 * Whether this device may open the account's partition without the server:
 * it exists, it was not deleted, and its access lease is still valid.
 * Never creates a partition.
 */
export async function probeOfflineAccess(
  scope: LocalDataScope,
  now: () => number,
): Promise<boolean> {
  try {
    const records = createSessionRecords(
      browserLocalStorage,
      scope.instanceOrigin,
    );
    const name = await deriveLocalPartitionName(scope);
    return await withSessionLock(
      "shared",
      async () => {
        if (erasedMarkerBlocks(records.readErased(), name)) return false;
        if ((await localPartitionExists(name)) !== true) return false;
        const store = await openDexieLocalDataStore(scope, {
          databaseName: name,
          createIfMissing: false,
          now,
        });
        try {
          return (
            (await store.readOfflineAccess(now())) &&
            !erasedMarkerBlocks(records.readErased(), name)
          );
        } finally {
          store.close();
        }
      },
      SESSION_HOLD_LIMIT_MS,
    );
  } catch {
    return false;
  }
}

/** Whether the erased marker covers this account's partition. */
export async function isPartitionErased(
  scope: LocalDataScope,
): Promise<boolean> {
  try {
    const name = await deriveLocalPartitionName(scope);
    return erasedMarkerBlocks(
      createSessionRecords(
        browserLocalStorage,
        scope.instanceOrigin,
      ).readErased(),
      name,
    );
  } catch {
    return true;
  }
}
