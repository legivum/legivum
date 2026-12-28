import type { OfflineDatabase, StoredSyncedLibrary } from "./offlineDatabase";
import type {
  LibraryPullPage,
  LibrarySyncCheckpoint,
  OfflineLibraryProjection,
  OfflinePage,
} from "./localDataStore";
import {
  assertSyncClock,
  isRecord,
  isSyncVersion,
  LibraryPullProtocolError,
  parseLibraryPullPage,
  parseLibrarySyncCheckpoint,
  parseSyncLibrary,
} from "./libraryPullProtocol";
import { createRandomId } from "../shared/platform/randomId";

/** All mutation methods keep the opaque cursor and its read projection atomic. */
export class DexieLibrarySync {
  constructor(private readonly database: OfflineDatabase) {}

  async readCheckpoint(): Promise<LibrarySyncCheckpoint | null> {
    const stored: unknown = await this.database.librarySync.get("libraries");
    return stored === undefined ? null : parseLibrarySyncCheckpoint(stored);
  }

  async initialize(now: number): Promise<LibrarySyncCheckpoint> {
    assertSyncClock(now);
    return this.database.transaction("rw", this.mutationTables(), async () => {
      const current = await this.readCheckpoint();
      return current ?? this.resetWithinTransaction(now);
    });
  }

  async beginSession(now: number): Promise<LibrarySyncCheckpoint> {
    assertSyncClock(now);
    return this.database.transaction("rw", this.mutationTables(), async () => {
      const current = await this.readCheckpoint();
      if (current === null) return this.resetWithinTransaction(now);
      const checkpoint: LibrarySyncCheckpoint = {
        ...current,
        revision: createRandomId(),
        authorityGeneration: createRandomId(),
        highWaterAt: Math.max(current.highWaterAt, now),
      };
      await this.database.librarySync.put(checkpoint);
      return checkpoint;
    });
  }

  async withdrawAuthority(
    expectedAuthorityGeneration: string,
    now: number,
  ): Promise<boolean> {
    assertSyncClock(now);
    return this.database.transaction("rw", this.mutationTables(), async () => {
      const current = await this.readCheckpoint();
      if (current?.authorityGeneration !== expectedAuthorityGeneration)
        return false;
      // Page progress cannot defeat a 401; a newer authenticated session can.
      await this.resetWithinTransaction(now, current.authorityGeneration);
      return true;
    });
  }

  async observeCheckpoint(now: number): Promise<LibrarySyncCheckpoint | null> {
    assertSyncClock(now);
    return this.database.transaction("rw", this.database.librarySync, () =>
      this.observeWithinTransaction(now),
    );
  }

  async reset(expectedRevision: string, now: number): Promise<boolean> {
    assertSyncClock(now);
    return this.database.transaction("rw", this.mutationTables(), async () => {
      const current = await this.readCheckpoint();
      if (current?.revision !== expectedRevision) return false;
      await this.resetWithinTransaction(now, current.authorityGeneration);
      return true;
    });
  }

  async apply(
    expectedRevision: string,
    input: LibraryPullPage,
    now: number,
  ): Promise<boolean> {
    assertSyncClock(now);
    const page = parseLibraryPullPage(input);
    return this.database.transaction("rw", this.mutationTables(), async () => {
      const current = await this.readCheckpoint();
      if (current?.revision !== expectedRevision) return false;
      if (current.cursor === null && page.phase !== "Baseline")
        throw new LibraryPullProtocolError();
      if (current.phase === "Changes" && page.phase === "Baseline")
        throw new LibraryPullProtocolError();
      if (page.hasMore && page.nextCursor === current.cursor)
        throw new LibraryPullProtocolError();
      if (
        page.offlineAccessExpiresAt !== null &&
        Date.parse(page.offlineAccessExpiresAt) <= now
      )
        throw new LibraryPullProtocolError();
      let maxChangeVersion = current.maxChangeVersion;
      for (const item of page.items) {
        if (page.phase === "Changes") {
          if (BigInt(item.version) <= BigInt(maxChangeVersion))
            throw new LibraryPullProtocolError();
          maxChangeVersion = item.version;
        }
        if (item.state === "Removed") {
          await this.database.librarySyncItems.delete(item.libraryId);
          await this.database.libraries.delete(item.libraryId);
          await this.database.libraryPages.clear();
          await this.database.books
            .where("libraryId")
            .equals(item.libraryId)
            .delete();
          await this.database.bookPages
            .where("libraryId")
            .equals(item.libraryId)
            .delete();
        } else {
          const library = parseSyncLibrary(item.library);
          const previous: unknown = await this.database.librarySyncItems.get(
            item.libraryId,
          );
          if (
            previous !== undefined &&
            BigInt(parseStoredLibrary(previous).version) > BigInt(item.version)
          )
            throw new LibraryPullProtocolError();
          await this.database.librarySyncItems.put({
            libraryId: item.libraryId,
            version: item.version,
            library,
          });
        }
      }
      if (!page.hasMore) await this.dropForeignPictures();
      await this.database.librarySync.put({
        key: "libraries",
        revision: createRandomId(),
        authorityGeneration: current.authorityGeneration,
        cursor: page.nextCursor,
        phase: page.phase,
        hasMore: page.hasMore,
        offlineAccessExpiresAt: page.hasMore
          ? current.offlineAccessExpiresAt
          : page.offlineAccessExpiresAt,
        highWaterAt: Math.max(current.highWaterAt, now),
        maxChangeVersion,
        fetchedAt: new Date(now).toISOString(),
      });
      return true;
    });
  }

  /** Called inside the adapter's transaction, including its legacy cache tables. */
  async readPage(
    cursor: string | null,
    now: number,
  ): Promise<OfflinePage<OfflineLibraryProjection> | null | undefined> {
    const checkpoint = await this.authorize(now);
    if (checkpoint === undefined) return undefined;
    if (checkpoint === null || cursor !== null) return null;
    const stored: readonly unknown[] = await this.database.librarySyncItems
      .orderBy("libraryId")
      .limit(100)
      .toArray();
    const items = stored.map((row) => parseStoredLibrary(row).library);
    return {
      items,
      nextCursor: null,
      fetchedAt: checkpoint.fetchedAt ?? new Date(now).toISOString(),
    };
  }

  async canReadBooks(libraryId: string, now: number): Promise<boolean> {
    const checkpoint = await this.authorize(now);
    if (checkpoint === undefined) return true;
    if (checkpoint === null) return false;
    const stored: unknown = await this.database.librarySyncItems.get(libraryId);
    if (stored === undefined) return false;
    return parseStoredLibrary(stored).libraryId === libraryId;
  }

  /** Unlike cached reads, a partition without a checkpoint is denied. */
  async hasOfflineAccess(now: number): Promise<boolean> {
    return ((await this.authorize(now)) ?? null) !== null;
  }

  private async authorize(
    now: number,
  ): Promise<LibrarySyncCheckpoint | null | undefined> {
    assertSyncClock(now);
    const current = await this.observeWithinTransaction(now);
    if (current === null) return undefined; // Legacy callers; the app initializes before publishing its store.
    if (
      now < current.highWaterAt ||
      current.offlineAccessExpiresAt === null ||
      Date.parse(current.offlineAccessExpiresAt) <= now ||
      current.phase !== "Changes"
    )
      return null;
    return current;
  }

  private async observeWithinTransaction(
    now: number,
  ): Promise<LibrarySyncCheckpoint | null> {
    const current = await this.readCheckpoint();
    if (current === null || now <= current.highWaterAt) return current;
    // Observing the clock is not cursor progress and must not invalidate page CAS.
    await this.database.librarySync.update("libraries", { highWaterAt: now });
    return { ...current, highWaterAt: now };
  }

  // Photos outlive a new start of the sync, or all would be fetched again. Once
  // the list of libraries is whole, those of a library that is gone go too.
  private async dropForeignPictures(): Promise<void> {
    // Not a cursor over unique keys: WebKit gives up the transaction for it.
    const holders = new Set(
      (await this.database.pictures.toArray()).map((item) => item.libraryId),
    );
    for (const libraryId of holders) {
      if ((await this.database.librarySyncItems.get(libraryId)) !== undefined)
        continue;
      const foreign = await this.database.pictures
        .where("libraryId")
        .equals(libraryId)
        .primaryKeys();
      await this.database.pictures.bulkDelete(foreign);
      await this.database.pictureBytes.bulkDelete(foreign);
    }
  }

  private mutationTables() {
    // Pending personal writes deliberately never belong to this transaction.
    return [
      this.database.librarySync,
      this.database.librarySyncItems,
      this.database.libraries,
      this.database.libraryPages,
      this.database.books,
      this.database.bookPages,
      this.database.pictures,
      this.database.pictureBytes,
    ];
  }

  private async resetWithinTransaction(
    now: number,
    authorityGeneration: string = createRandomId(),
  ): Promise<LibrarySyncCheckpoint> {
    await Promise.all([
      this.database.librarySyncItems.clear(),
      this.database.libraries.clear(),
      this.database.libraryPages.clear(),
      this.database.books.clear(),
      this.database.bookPages.clear(),
    ]);
    const checkpoint: LibrarySyncCheckpoint = {
      key: "libraries",
      revision: createRandomId(),
      authorityGeneration,
      cursor: null,
      phase: "Baseline",
      hasMore: true,
      offlineAccessExpiresAt: null,
      highWaterAt: now,
      maxChangeVersion: "0",
      fetchedAt: null,
    };
    await this.database.librarySync.put(checkpoint);
    return checkpoint;
  }
}

function parseStoredLibrary(value: unknown): StoredSyncedLibrary {
  if (!isRecord(value) || !isSyncVersion(value.version))
    throw new LibraryPullProtocolError();
  const library = parseSyncLibrary(value.library);
  if (value.libraryId !== library.id) throw new LibraryPullProtocolError();
  return { libraryId: library.id, version: value.version, library };
}
