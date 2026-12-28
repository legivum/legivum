import Dexie, { type Table } from "dexie";
import {
  OfflineDatabase,
  LOCAL_SCHEMA_VERSION,
  type StoredBook,
  type StoredLibraryPage,
} from "./offlineDatabase";
import { DexieLibrarySync } from "./dexieLibrarySync";

import {
  LOCAL_BOOK_LIST_LIMIT,
  LOCAL_PICTURE_BYTES_LIMIT,
  LOCAL_BOOK_PAGE_LIMIT,
  LOCAL_INTAKE_DRAFT_LIMIT,
  LOCAL_LIBRARY_PAGE_LIMIT,
  LOCAL_PAGE_LIMIT,
  LOCAL_READING_PROGRESS_DRAIN_LIMIT,
  LOCAL_READING_PROGRESS_OUTBOX_LIMIT,
  type BookListWrite,
  type PictureKey,
  type SavedPicture,
  type BookPageWrite,
  type ClaimReadingProgressOptions,
  type EnqueueReadingProgressOutcome,
  type LibraryPageWrite,
  type LibraryPullPage,
  type LibrarySyncCheckpoint,
  type LocalDataScope,
  type LocalDataStore,
  type IntakeDraftV1,
  type OfflineBookProjection,
  type OfflineCopyState,
  type OfflineLibraryProjection,
  type OfflinePage,
  type ReadingProgressFailure,
  type ReadingProgressOutboxIntent,
  type ReadingProgressOutboxOperation,
  type ReplaceTerminalReadingProgressOutcome,
  type LocalWriteGate,
  LocalAccessExpiredError,
  LocalStorePausedError,
} from "./localDataStore";

const FIRST_PAGE_KEY = "first";
const MAX_KEY_LENGTH = 2_048;
const MAX_FAILURE_CODE_LENGTH = 128;
const MAX_WORKER_ID_LENGTH = 128;
const readingProgressUnits = new Set<string>([
  "Page",
  "Percent",
  "Location",
  "Seconds",
]);
const readingProgressStates = new Set<string>([
  "Pending",
  "Retryable",
  "Conflict",
  "Rejected",
  "InterventionRequired",
]);
const intakeVersions = new Set<unknown>([1]);
const intakeStatuses = new Set<unknown>(["Ready", "Added"]);
const intakeSources = new Set<unknown>(["Manual", "SharedCatalog"]);
const intakeMedia = new Set<unknown>(["Physical", "Digital"]);
const intakeFormats = new Set<unknown>(["Print", "EBook", "Audiobook"]);
const canonicalAccountId =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/u;

export interface OpenDexieLocalDataStoreOptions {
  readonly databaseName?: string;
  /** `false` rejects with `LocalPartitionMissingError` instead of creating. */
  readonly createIfMissing?: boolean;
  readonly writeGate?: "open" | "lease";
  readonly now?: () => number;
  /**
   * The browser or another tab closed the partition. `lost` may be reopened;
   * after `deleted` or `upgraded` this handle's data is not ours to reopen.
   */
  readonly onClosed?: (reason: "lost" | "deleted" | "upgraded") => void;
}

export class LocalPartitionMissingError extends Error {
  override readonly name = "LocalPartitionMissingError";
}

/** Resolves once the browser has really removed the partition. */
export async function deleteLocalPartition(name: string): Promise<void> {
  await Dexie.delete(name);
}

export async function deriveLocalPartitionName(
  scope: LocalDataScope,
): Promise<string> {
  const canonical = normalizeScope(scope);
  const source = new TextEncoder().encode(
    `${canonical.instanceOrigin}\n${canonical.accountId}`,
  );
  const digest = await crypto.subtle.digest("SHA-256", source);
  const suffix = [...new Uint8Array(digest)]
    .map((value) => value.toString(16).padStart(2, "0"))
    .join("");
  return `legivum-offline-${suffix}`;
}

export async function openDexieLocalDataStore(
  scope: LocalDataScope,
  options: OpenDexieLocalDataStoreOptions = {},
): Promise<LocalDataStore> {
  const canonical = normalizeScope(scope);
  const databaseName =
    options.databaseName ?? (await deriveLocalPartitionName(canonical));
  if (
    !databaseName.startsWith("legivum-offline-") ||
    databaseName.length > 200 ||
    /[\0\r\n]/u.test(databaseName)
  ) {
    throw new Error("Invalid local database name.");
  }

  const database = new OfflineDatabase(databaseName);
  const creation = { missing: false };
  if (options.createIfMissing === false)
    // Runs only while a new database is being created: failing here aborts the
    // creation, so checking and opening are one request.
    database.on("populate", () => {
      creation.missing = true;
      throw new LocalPartitionMissingError();
    });
  try {
    await database.open();
  } catch (error) {
    database.retire();
    if (creation.missing) throw new LocalPartitionMissingError();
    throw error;
  }
  try {
    await database.transaction("rw", database.metadata, async () => {
      const stored = await database.metadata.get("scope");
      if (stored === undefined) {
        await database.metadata.add({
          key: "scope",
          accountId: canonical.accountId,
          instanceOrigin: canonical.instanceOrigin,
          schemaVersion: LOCAL_SCHEMA_VERSION,
        });
        return;
      }
      if (
        stored.accountId !== canonical.accountId ||
        stored.instanceOrigin !== canonical.instanceOrigin ||
        stored.schemaVersion !== LOCAL_SCHEMA_VERSION
      ) {
        throw new Error("Local data partition scope mismatch.");
      }
    });
  } catch (error) {
    database.retire();
    throw error;
  }

  const { onClosed } = options;
  if (onClosed !== undefined) {
    database.onRetired = onClosed;
    // Dexie reports every close; only one nobody here asked for is a loss.
    database.on("close", () => {
      if (!database.retired) onClosed("lost");
    });
  }
  return new DexieLocalDataStore(
    database,
    options.writeGate ?? "open",
    options.now ?? Date.now,
  );
}

class DexieLocalDataStore implements LocalDataStore {
  #paused = false;

  private readonly librarySync: DexieLibrarySync;

  constructor(
    private readonly database: OfflineDatabase,
    private writeGate: "open" | "lease",
    private readonly now: () => number,
  ) {
    this.librarySync = new DexieLibrarySync(database);
  }

  readOfflineAccess(now: number): Promise<boolean> {
    this.ensureOpen();
    return this.database.transaction("rw", this.database.librarySync, () =>
      this.librarySync.hasOfflineAccess(now),
    );
  }

  countUnsyncedInput(): Promise<number> {
    this.ensureOpen();
    return this.database.transaction(
      "r",
      this.database.readingProgressOutbox,
      this.database.intakeDrafts,
      async () =>
        (await this.database.readingProgressOutbox.count()) +
        (await this.database.intakeDrafts
          .filter((draft) => draft.status === "Ready")
          .count()),
    );
  }

  setWriteGate(mode: LocalWriteGate): void {
    if (mode === "closing") this.#paused = true;
    else if (mode === "resume") this.#paused = false;
    else this.writeGate = mode;
  }

  /** Checks the lease in the same transaction as the write it guards. */
  private async guardedWrite<T>(
    table: Table,
    write: () => Promise<T>,
  ): Promise<T> {
    this.ensureOpen();
    if (this.#paused) throw new LocalStorePausedError();
    if (this.writeGate === "open")
      return this.database.transaction("rw", table, write);
    return this.database.transaction(
      "rw",
      table,
      this.database.librarySync,
      async () => {
        if (!(await this.librarySync.hasOfflineAccess(this.now())))
          throw new LocalAccessExpiredError();
        return write();
      },
    );
  }

  initializeLibrarySync(now: number): Promise<LibrarySyncCheckpoint> {
    this.ensureOpen();
    return this.librarySync.initialize(now);
  }

  beginLibrarySyncSession(now: number): Promise<LibrarySyncCheckpoint> {
    this.ensureOpen();
    return this.librarySync.beginSession(now);
  }

  readLibrarySyncCheckpoint(
    now?: number,
  ): Promise<LibrarySyncCheckpoint | null> {
    this.ensureOpen();
    return now === undefined
      ? this.librarySync.readCheckpoint()
      : this.librarySync.observeCheckpoint(now);
  }

  withdrawLibrarySyncAuthority(
    expectedAuthorityGeneration: string,
    now: number,
  ): Promise<boolean> {
    this.ensureOpen();
    return this.librarySync.withdrawAuthority(expectedAuthorityGeneration, now);
  }

  resetLibrarySync(expectedRevision: string, now: number): Promise<boolean> {
    this.ensureOpen();
    return this.librarySync.reset(expectedRevision, now);
  }

  applyLibraryPullPage(
    expectedRevision: string,
    page: LibraryPullPage,
    now: number,
  ): Promise<boolean> {
    this.ensureOpen();
    return this.librarySync.apply(expectedRevision, page, now);
  }

  async replaceLibraryPage(page: LibraryPageWrite): Promise<void> {
    this.ensureOpen();
    validatePage(page);
    const items = page.items.map(sanitizeLibrary);
    await this.database.transaction(
      "rw",
      this.database.libraries,
      this.database.libraryPages,
      async () => {
        const key = pageKey(page.cursor);
        const previousPage = await this.database.libraryPages.get(key);
        await this.database.libraries.bulkPut(items);
        await this.database.libraryPages.put({
          key,
          itemIds: items.map((item) => item.id),
          nextCursor: page.nextCursor,
          fetchedAt: page.fetchedAt,
        });
        const evictedPages = await prunePages(
          this.database.libraryPages,
          LOCAL_LIBRARY_PAGE_LIMIT,
        );
        await deleteUnreferencedItems(
          this.database.libraries,
          this.database.libraryPages,
          [previousPage, ...evictedPages],
        );
      },
    );
  }

  async readLibraryPage(
    cursor: string | null,
    now = this.now(),
  ): Promise<OfflinePage<OfflineLibraryProjection> | null> {
    this.ensureOpen();
    validateCursor(cursor);
    return this.database.transaction(
      "rw",
      this.database.librarySync,
      this.database.librarySyncItems,
      this.database.libraries,
      this.database.libraryPages,
      async () => {
        const synced = await this.librarySync.readPage(cursor, now);
        if (synced !== undefined) return synced;
        const page = await this.database.libraryPages.get(pageKey(cursor));
        if (page === undefined) {
          return null;
        }
        const items = await this.database.libraries.bulkGet([...page.itemIds]);
        if (items.some((item) => item === undefined)) {
          return null;
        }
        return {
          items: items.filter(isDefined),
          nextCursor: page.nextCursor,
          fetchedAt: page.fetchedAt,
        };
      },
    );
  }

  async replaceBookPage(page: BookPageWrite): Promise<void> {
    this.ensureOpen();
    validatePage(page);
    validateKey(page.libraryId, "library ID");
    const items = page.items.map((item): StoredBook => ({
      id: item.id,
      libraryId: page.libraryId,
      state: page.state,
      item: sanitizeBook(item),
    }));
    await this.database.transaction(
      "rw",
      this.database.books,
      this.database.bookPages,
      async () => {
        const key = bookPageKey(page.libraryId, page.state, page.cursor);
        const previousPage = await this.database.bookPages.get(key);
        await this.database.books.bulkPut(items);
        await this.database.bookPages.put({
          key,
          itemIds: items.map((item) => item.id),
          nextCursor: page.nextCursor,
          fetchedAt: page.fetchedAt,
          libraryId: page.libraryId,
          state: page.state,
        });
        const evictedPages = await prunePages(
          this.database.bookPages,
          LOCAL_BOOK_PAGE_LIMIT,
        );
        await deleteUnreferencedItems(
          this.database.books,
          this.database.bookPages,
          [previousPage, ...evictedPages],
        );
      },
    );
  }

  async readBookPage(
    libraryId: string,
    state: OfflineCopyState,
    cursor: string | null,
    now = this.now(),
  ): Promise<OfflinePage<OfflineBookProjection> | null> {
    this.ensureOpen();
    validateKey(libraryId, "library ID");
    validateCursor(cursor);
    return this.database.transaction(
      "rw",
      this.database.librarySync,
      this.database.librarySyncItems,
      this.database.books,
      this.database.bookPages,
      async () => {
        if (!(await this.librarySync.canReadBooks(libraryId, now))) return null;
        const page = await this.database.bookPages.get(
          bookPageKey(libraryId, state, cursor),
        );
        if (page === undefined) {
          return null;
        }
        const storedItems = await this.database.books.bulkGet([
          ...page.itemIds,
        ]);
        if (
          storedItems.some(
            (item) => item?.libraryId !== libraryId || item.state !== state,
          )
        ) {
          return null;
        }
        return {
          items: storedItems.filter(isDefined).map((stored) => stored.item),
          nextCursor: page.nextCursor,
          fetchedAt: page.fetchedAt,
        };
      },
    );
  }

  async replaceBookList(
    list: BookListWrite,
    now = this.now(),
  ): Promise<boolean> {
    this.ensureOpen();
    validateKey(list.libraryId, "library ID");
    if (
      list.items.length > LOCAL_BOOK_LIST_LIMIT ||
      !Number.isFinite(Date.parse(list.fetchedAt))
    )
      throw new Error("Invalid local book list.");
    const items = list.items.map((item): StoredBook => ({
      id: item.id,
      libraryId: list.libraryId,
      state: list.state,
      item: sanitizeBook(item),
    }));
    return this.database.transaction(
      "rw",
      this.database.librarySync,
      this.database.librarySyncItems,
      this.database.books,
      this.database.bookPages,
      async () => {
        // A membership that ended during the download has just been cleaned up.
        if (!(await this.librarySync.canReadBooks(list.libraryId, now)))
          return false;
        // A page visited while the list was on its way knows more than it.
        const former = (
          await this.database.bookPages
            .where("libraryId")
            .equals(list.libraryId)
            .toArray()
        ).filter(
          (page) =>
            page.state === list.state &&
            Date.parse(page.fetchedAt) <= Date.parse(list.fetchedAt),
        );
        await this.database.bookPages.bulkDelete(former.map(({ key }) => key));
        await this.database.books.bulkPut(items);
        await this.database.bookPages.put({
          key: bookListKey(list.libraryId, list.state),
          itemIds: items.map((item) => item.id),
          nextCursor: null,
          fetchedAt: list.fetchedAt,
          libraryId: list.libraryId,
          state: list.state,
        });
        await deleteUnreferencedItems(
          this.database.books,
          this.database.bookPages,
          former,
        );
        return true;
      },
    );
  }

  async readBookListTime(
    libraryId: string,
    state: OfflineCopyState,
  ): Promise<string | null> {
    this.ensureOpen();
    const list = await this.database.bookPages.get(
      bookListKey(libraryId, state),
    );
    return list?.fetchedAt ?? null;
  }

  async readBookList(
    libraryId: string,
    state: OfflineCopyState,
    now = this.now(),
  ): Promise<OfflinePage<OfflineBookProjection> | null> {
    this.ensureOpen();
    validateKey(libraryId, "library ID");
    const list = await this.database.transaction(
      "rw",
      this.database.librarySync,
      this.database.librarySyncItems,
      this.database.books,
      this.database.bookPages,
      async () => {
        if (!(await this.librarySync.canReadBooks(libraryId, now))) return null;
        const pages = await this.database.bookPages
          .where("libraryId")
          .equals(libraryId)
          .toArray();
        const whole = pages.find(
          (page) => page.key === bookListKey(libraryId, state),
        );
        if (whole === undefined) return null;
        const ids = new Set(
          pages
            .filter((page) => page.state === state)
            .flatMap((page) => page.itemIds),
        );
        const stored = await this.database.books.bulkGet([...ids]);
        return {
          // A book archived since is saved under its new state.
          items: stored
            .filter(isDefined)
            .filter(
              (book) => book.libraryId === libraryId && book.state === state,
            )
            .map((book) => book.item)
            .sort(newestFirst),
          nextCursor: null,
          fetchedAt: whole.fetchedAt,
        };
      },
    );
    return list ?? this.readBookPage(libraryId, state, null, now);
  }

  async readPicture(
    key: PictureKey,
    now = this.now(),
  ): Promise<SavedPicture | null> {
    this.ensureOpen();
    const id = pictureKey(key);
    return this.database.transaction(
      "rw",
      this.database.librarySync,
      this.database.librarySyncItems,
      this.database.pictures,
      this.database.pictureBytes,
      async () => {
        if (!(await this.librarySync.canReadBooks(key.libraryId, now)))
          return null;
        const [known, stored] = await Promise.all([
          this.database.pictures.get(id),
          this.database.pictureBytes.get(id),
        ]);
        if (known === undefined || stored === undefined) return null;
        // Once a day is enough to know what is still looked at.
        if (Math.abs(now - known.usedAt) > 86_400_000)
          await this.database.pictures.update(id, { usedAt: now });
        return { revision: known.revision, bytes: stored.bytes };
      },
    );
  }

  async savePicture(
    picture: PictureKey & SavedPicture,
    now = this.now(),
  ): Promise<boolean> {
    this.ensureOpen();
    const key = pictureKey(picture);
    validateKey(picture.revision, "picture revision");
    const size = picture.bytes.byteLength;
    if (this.#paused || size === 0) return false;
    try {
      return await this.database.transaction(
        "rw",
        this.database.librarySync,
        this.database.librarySyncItems,
        this.database.pictures,
        this.database.pictureBytes,
        async () => {
          if (!(await this.librarySync.canReadBooks(picture.libraryId, now)))
            return false;
          await this.database.pictures.put({
            key,
            libraryId: picture.libraryId,
            revision: picture.revision,
            size,
            usedAt: now,
          });
          await this.database.pictureBytes.put({ key, bytes: picture.bytes });
          const all = await this.database.pictures.orderBy("usedAt").toArray();
          let total = all.reduce((sum, item) => sum + item.size, 0);
          const dropped: string[] = [];
          for (const item of all) {
            if (total <= LOCAL_PICTURE_BYTES_LIMIT) break;
            if (item.key === key) continue;
            dropped.push(item.key);
            total -= item.size;
          }
          await this.database.pictures.bulkDelete(dropped);
          await this.database.pictureBytes.bulkDelete(dropped);
          return true;
        },
      );
    } catch {
      // Usually a full disk. The page has its picture anyway.
      return false;
    }
  }

  async removePicture(picture: PictureKey): Promise<void> {
    this.ensureOpen();
    const key = pictureKey(picture);
    await this.database.transaction(
      "rw",
      this.database.pictures,
      this.database.pictureBytes,
      async () => {
        await this.database.pictures.delete(key);
        await this.database.pictureBytes.delete(key);
      },
    );
  }

  async listPictures(libraryId: string): Promise<ReadonlyMap<string, string>> {
    this.ensureOpen();
    const pictures = await this.database.pictures
      .where("libraryId")
      .equals(libraryId)
      .toArray();
    return new Map(
      pictures.map(({ key, revision }) => [
        key.slice(libraryId.length + 1),
        revision,
      ]),
    );
  }

  async listIntakeDrafts(libraryId: string): Promise<readonly IntakeDraftV1[]> {
    this.ensureOpen();
    validateUuid(libraryId, "library ID");
    return this.database.transaction(
      "rw",
      this.database.intakeDrafts,
      async () => {
        const drafts = await this.database.intakeDrafts
          .where("libraryId")
          .equals(libraryId)
          .toArray();
        const valid: IntakeDraftV1[] = [];
        const malformedKeys: [string, string][] = [];
        for (const draft of drafts) {
          if (isValidStoredIntakeDraft(draft)) valid.push(draft);
          else malformedKeys.push([draft.libraryId, draft.id]);
        }
        if (malformedKeys.length > 0) {
          await this.database.intakeDrafts.bulkDelete(malformedKeys);
        }
        return valid.sort(
          (left, right) =>
            left.createdAt - right.createdAt || left.id.localeCompare(right.id),
        );
      },
    );
  }

  async putIntakeDraft(draft: IntakeDraftV1): Promise<void> {
    this.ensureOpen();
    const sanitized = sanitizeIntakeDraft(draft);
    await this.guardedWrite(this.database.intakeDrafts, async () => {
      const key: [string, string] = [sanitized.libraryId, sanitized.id];
      const exists = (await this.database.intakeDrafts.get(key)) !== undefined;
      const libraryDrafts = await this.database.intakeDrafts
        .where("libraryId")
        .equals(sanitized.libraryId)
        .toArray();
      const malformedKeys = libraryDrafts
        .filter((stored) => !isValidStoredIntakeDraft(stored))
        .map((stored): [string, string] => [stored.libraryId, stored.id]);
      if (malformedKeys.length > 0) {
        await this.database.intakeDrafts.bulkDelete(malformedKeys);
      }
      if (
        !exists &&
        libraryDrafts.length - malformedKeys.length >= LOCAL_INTAKE_DRAFT_LIMIT
      ) {
        throw new Error("Local intake draft limit reached.");
      }
      await this.database.intakeDrafts.put(sanitized);
    });
  }

  async removeIntakeDraft(
    libraryId: string,
    draftId: string,
  ): Promise<boolean> {
    this.ensureOpen();
    validateUuid(libraryId, "library ID");
    validateUuid(draftId, "intake draft ID");
    const key: [string, string] = [libraryId, draftId];
    return this.guardedWrite(this.database.intakeDrafts, async () => {
      if ((await this.database.intakeDrafts.get(key)) === undefined) {
        return false;
      }
      await this.database.intakeDrafts.delete(key);
      return true;
    });
  }

  async enqueueReadingProgress(
    intent: ReadingProgressOutboxIntent,
  ): Promise<EnqueueReadingProgressOutcome> {
    this.ensureOpen();
    const operation = sanitizeReadingProgressIntent(intent);
    return this.guardedWrite(this.database.readingProgressOutbox, async () => {
      const existing = await this.database.readingProgressOutbox
        .where("readingAttemptId")
        .equals(operation.readingAttemptId)
        .first();
      if (
        existing !== undefined &&
        isValidStoredReadingProgressOperation(existing)
      ) {
        return { kind: "already-unresolved", operation: existing };
      }
      if (existing !== undefined) {
        await this.database.readingProgressOutbox
          .where("readingAttemptId")
          .equals(operation.readingAttemptId)
          .delete();
      }
      if (
        (await this.database.readingProgressOutbox.count()) >=
        LOCAL_READING_PROGRESS_OUTBOX_LIMIT
      ) {
        return { kind: "full" };
      }
      await this.database.readingProgressOutbox.add(operation);
      return { kind: "enqueued", operation };
    });
  }

  async claimDueReadingProgress(
    options: ClaimReadingProgressOptions,
  ): Promise<readonly ReadingProgressOutboxOperation[]> {
    this.ensureOpen();
    validateClaimOptions(options);
    return this.database.transaction(
      "rw",
      this.database.readingProgressOutbox,
      async () => {
        const dueByState = await Promise.all(
          (["Pending", "Retryable"] as const).map((state) =>
            this.database.readingProgressOutbox
              .where("[state+nextAttemptAt]")
              .between([state, 0], [state, options.now], true, true)
              .filter(
                (operation) =>
                  isValidStoredReadingProgressOperation(operation) &&
                  operation.leaseExpiresAt <= options.now,
              )
              .limit(options.limit)
              .toArray(),
          ),
        );
        const due = dueByState
          .flat()
          .sort(
            (left, right) =>
              left.nextAttemptAt - right.nextAttemptAt ||
              left.createdAt - right.createdAt ||
              left.operationId.localeCompare(right.operationId),
          )
          .slice(0, options.limit);
        const claimed: ReadingProgressOutboxOperation[] = [];
        for (const operation of due) {
          const claimedOperation: ReadingProgressOutboxOperation = {
            ...operation,
            leaseOwner: options.workerId,
            leaseExpiresAt: options.now + options.leaseDurationMs,
          };
          await this.database.readingProgressOutbox.put(claimedOperation);
          claimed.push(claimedOperation);
        }
        return claimed;
      },
    );
  }

  async completeReadingProgress(
    operationId: string,
    leaseOwner: string,
  ): Promise<boolean> {
    this.ensureOpen();
    validateOperationId(operationId);
    validateWorkerId(leaseOwner);
    return this.database.transaction(
      "rw",
      this.database.readingProgressOutbox,
      async () => {
        const operation =
          await this.database.readingProgressOutbox.get(operationId);
        if (operation?.leaseOwner !== leaseOwner) return false;
        await this.database.readingProgressOutbox.delete(operationId);
        return true;
      },
    );
  }

  async recordReadingProgressFailure(
    operationId: string,
    leaseOwner: string,
    failure: ReadingProgressFailure,
  ): Promise<boolean> {
    this.ensureOpen();
    validateOperationId(operationId);
    validateWorkerId(leaseOwner);
    validateFailure(failure);
    return this.database.transaction(
      "rw",
      this.database.readingProgressOutbox,
      async () => {
        const operation =
          await this.database.readingProgressOutbox.get(operationId);
        if (operation?.leaseOwner !== leaseOwner) return false;
        await this.database.readingProgressOutbox.put({
          ...operation,
          attemptCount: operation.attemptCount + 1,
          failureCode: failure.failureCode,
          leaseExpiresAt: 0,
          leaseOwner: null,
          nextAttemptAt: failure.nextAttemptAt,
          state: failure.state,
        });
        return true;
      },
    );
  }

  async listReadingProgressOutbox(
    readingAttemptId?: string,
  ): Promise<readonly ReadingProgressOutboxOperation[]> {
    this.ensureOpen();
    if (readingAttemptId !== undefined) {
      validateKey(readingAttemptId, "reading attempt ID");
    }
    const operations =
      readingAttemptId === undefined
        ? await this.database.readingProgressOutbox.toArray()
        : await this.database.readingProgressOutbox
            .where("readingAttemptId")
            .equals(readingAttemptId)
            .toArray();
    return operations
      .filter(isValidStoredReadingProgressOperation)
      .sort(
        (left, right) =>
          left.createdAt - right.createdAt ||
          left.operationId.localeCompare(right.operationId),
      );
  }

  async retryReadingProgress(
    operationId: string,
    now: number,
  ): Promise<boolean> {
    this.ensureOpen();
    validateOperationId(operationId);
    validateLocalTimestamp(now, "retry time");
    return this.guardedWrite(this.database.readingProgressOutbox, async () => {
      const operation =
        await this.database.readingProgressOutbox.get(operationId);
      if (operation === undefined) return false;
      const retryable =
        operation.state === "Retryable" ||
        (operation.state === "InterventionRequired" &&
          operation.failureCode === "retry_exhausted");
      if (!retryable || operation.leaseOwner !== null) return false;
      await this.database.readingProgressOutbox.put({
        ...operation,
        attemptCount: 0,
        failureCode: null,
        leaseExpiresAt: 0,
        nextAttemptAt: now,
        state: "Pending",
      });
      return true;
    });
  }

  async removeTerminalReadingProgress(operationId: string): Promise<boolean> {
    this.ensureOpen();
    validateOperationId(operationId);
    return this.guardedWrite(this.database.readingProgressOutbox, async () => {
      const operation =
        await this.database.readingProgressOutbox.get(operationId);
      if (operation === undefined) return false;
      if (
        operation.leaseOwner !== null ||
        operation.state === "Pending" ||
        operation.state === "Retryable"
      ) {
        return false;
      }
      await this.database.readingProgressOutbox.delete(operationId);
      return true;
    });
  }

  async replaceTerminalReadingProgress(
    operationId: string,
    replacement: ReadingProgressOutboxIntent,
  ): Promise<ReplaceTerminalReadingProgressOutcome> {
    this.ensureOpen();
    validateOperationId(operationId);
    const sanitizedReplacement = sanitizeReadingProgressIntent(replacement);
    if (operationId === sanitizedReplacement.operationId) {
      throw new Error("A recovered reading progress operation needs a new ID.");
    }
    return this.guardedWrite(this.database.readingProgressOutbox, async () => {
      const operation =
        await this.database.readingProgressOutbox.get(operationId);
      if (operation === undefined) return { kind: "unavailable" };
      if (
        operation.readingAttemptId !== sanitizedReplacement.readingAttemptId ||
        operation.leaseOwner !== null ||
        operation.state === "Pending" ||
        operation.state === "Retryable"
      ) {
        return { kind: "unavailable" };
      }
      await this.database.readingProgressOutbox.delete(operationId);
      await this.database.readingProgressOutbox.add(sanitizedReplacement);
      return { kind: "replaced", operation: sanitizedReplacement };
    });
  }

  async clear(): Promise<void> {
    this.ensureOpen();
    await this.database.transaction(
      "rw",
      [
        this.database.librarySync,
        this.database.librarySyncItems,
        this.database.libraries,
        this.database.libraryPages,
        this.database.books,
        this.database.bookPages,
        this.database.pictures,
        this.database.pictureBytes,
        this.database.intakeDrafts,
      ],
      async () => {
        await Promise.all([
          this.database.librarySync.clear(),
          this.database.librarySyncItems.clear(),
          this.database.libraries.clear(),
          this.database.libraryPages.clear(),
          this.database.books.clear(),
          this.database.bookPages.clear(),
          this.database.pictures.clear(),
          this.database.pictureBytes.clear(),
          this.database.intakeDrafts.clear(),
        ]);
      },
    );
  }

  close(): void {
    if (!this.database.retired) this.database.retire();
  }

  async deletePartition(): Promise<void> {
    const databaseName = this.database.name;
    this.close();
    await deleteLocalPartition(databaseName);
  }

  private ensureOpen(): void {
    if (this.database.retired) {
      throw new Error("Local data store is closed.");
    }
  }
}

function sanitizeIntakeDraft(draft: IntakeDraftV1): IntakeDraftV1 {
  validateUuid(draft.libraryId, "library ID");
  validateUuid(draft.id, "intake draft ID");
  validateUuid(draft.idempotencyKey, "intake idempotency key");
  if (
    !intakeVersions.has(draft.version) ||
    !intakeStatuses.has(draft.status) ||
    !intakeSources.has(draft.source) ||
    !Number.isSafeInteger(draft.createdAt) ||
    draft.createdAt < 0 ||
    !Number.isSafeInteger(draft.updatedAt) ||
    draft.updatedAt < draft.createdAt ||
    (draft.failureKind !== null &&
      (typeof draft.failureKind !== "string" ||
        draft.failureKind.length === 0 ||
        draft.failureKind.length > 128 ||
        /[\0\r\n]/u.test(draft.failureKind)))
  ) {
    throw new Error("Invalid local intake draft.");
  }
  const book = sanitizeIntakeBook(draft);
  return { ...draft, book } as IntakeDraftV1;
}

function sanitizeIntakeBook(draft: IntakeDraftV1): IntakeDraftV1["book"] {
  const { book } = draft;
  if (typeof book.hideFromPublic !== "boolean") {
    throw new Error("Invalid local intake visibility.");
  }
  validateBoundedText(book.title, "intake title", 500, false);
  if (book.authors.length > 16) {
    throw new Error("Invalid local intake authors.");
  }
  const authors = book.authors.map((author) => {
    validateBoundedText(author, "intake author", 300, false);
    return author;
  });
  const translators = (book.translators ?? []).map((translator) => {
    validateBoundedText(translator, "intake translator", 300, false);
    return translator;
  });
  if (translators.length > 16) {
    throw new Error("Invalid local intake translators.");
  }
  if (book.isbn !== null) {
    validateBoundedText(book.isbn, "intake ISBN", 32, false);
  }
  validateOptionalBoundedText(book.subtitle, "intake subtitle", 500);
  validateOptionalBoundedText(book.titleLanguage, "intake title language", 35);
  validateOptionalBoundedText(
    book.editionLanguage,
    "intake edition language",
    35,
  );
  validateOptionalBoundedText(book.publisher, "intake publisher", 300);
  validateOptionalBoundedText(
    book.publicationPlace,
    "intake publication place",
    200,
  );
  validateOptionalPositiveInteger(
    book.publicationYear,
    "intake publication year",
    9_999,
  );
  validateOptionalPositiveInteger(
    book.editionNumber,
    "intake edition number",
    1_000_000,
  );
  validateOptionalBoundedText(
    book.editionStatement,
    "intake edition statement",
    120,
  );
  validateOptionalPositiveInteger(
    book.pageCount,
    "intake page count",
    10_000_000,
  );
  validateOptionalBoundedText(book.seriesTitle, "intake series", 300);
  validateOptionalBoundedText(book.seriesNumber, "intake series number", 40);
  validateOptionalPositiveInteger(
    book.heightMillimetres,
    "intake height",
    2_000,
  );
  if (!intakeMedia.has(book.copyMedium)) {
    throw new Error("Invalid local intake medium.");
  }
  const locationId = normalizeIntakeLocationId(book.locationId);
  validateOptionalBoundedText(book.binding, "intake binding", 32);
  validateOptionalBoundedText(book.condition, "intake condition", 120);
  validateOptionalBoundedText(
    book.acquisitionSource,
    "intake acquisition source",
    200,
  );
  if (
    book.acquiredOn != null &&
    !/^\d{4}-\d{2}-\d{2}$/u.test(book.acquiredOn)
  ) {
    throw new Error("Invalid local intake acquisition date.");
  }
  // A note may have several lines.
  validateOptionalBoundedText(
    book.note?.replace(/[\r\n]/gu, " "),
    "intake note",
    2_000,
  );
  if (draft.source === "Manual") {
    if (!intakeFormats.has(book.format)) {
      throw new Error("Invalid local intake format.");
    }
    return { ...book, authors, translators, locationId };
  }
  validateUuid(draft.book.sharedEditionId, "shared edition ID");
  validateBoundedText(draft.book.format, "intake format", 32, false);
  return { ...draft.book, authors, translators, locationId };
}

// A durable draft written before locations existed has no location field; a
// missing value is a valid "no location" rather than corruption.
function normalizeIntakeLocationId(value: unknown): string | null {
  if (value === undefined || value === null) {
    return null;
  }
  validateUuid(value as string, "intake location ID");
  return value as string;
}

function isValidStoredIntakeDraft(draft: IntakeDraftV1): boolean {
  try {
    sanitizeIntakeDraft(draft);
    return true;
  } catch {
    return false;
  }
}

function validateUuid(value: string, name: string): void {
  if (
    typeof value !== "string" ||
    !/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/iu.test(
      value,
    )
  ) {
    throw new Error(`Invalid local ${name}.`);
  }
}

function validateBoundedText(
  value: string,
  name: string,
  maximum: number,
  allowEmpty: boolean,
): void {
  if (
    typeof value !== "string" ||
    (!allowEmpty && value.length === 0) ||
    Array.from(value).length > maximum ||
    /[\0\r\n]/u.test(value)
  ) {
    throw new Error(`Invalid local ${name}.`);
  }
}

function validateOptionalBoundedText(
  value: string | null | undefined,
  name: string,
  maximum: number,
): void {
  if (value !== undefined && value !== null) {
    validateBoundedText(value, name, maximum, false);
  }
}

function validateOptionalPositiveInteger(
  value: number | null | undefined,
  name: string,
  maximum: number,
): void {
  if (
    value !== undefined &&
    value !== null &&
    (!Number.isSafeInteger(value) || value <= 0 || value > maximum)
  ) {
    throw new Error(`Invalid local ${name}.`);
  }
}

function normalizeScope(scope: LocalDataScope): LocalDataScope {
  try {
    const url = new URL(scope.instanceOrigin);
    // This is a storage partition identity, not transport authorization. Native
    // onboarding separately requires consent before configuring LAN HTTP.
    const localHttp =
      url.protocol === "http:" &&
      (url.hostname === "localhost" ||
        url.hostname === "127.0.0.1" ||
        url.hostname === "[::1]" ||
        isPrivateIpv4(url.hostname) ||
        isHomeName(url.hostname));
    if (
      (url.protocol !== "https:" && !localHttp) ||
      url.pathname !== "/" ||
      url.search.length > 0 ||
      url.hash.length > 0 ||
      url.username.length > 0 ||
      url.password.length > 0 ||
      !canonicalAccountId.test(scope.accountId.toLowerCase())
    ) {
      throw new Error();
    }
    return {
      accountId: scope.accountId.toLowerCase(),
      instanceOrigin: url.origin.toLowerCase(),
    };
  } catch {
    throw new Error("Invalid local data scope.");
  }
}

// The names HomeNetworkAddress.cs accepts on the server.
function isHomeName(hostname: string): boolean {
  return /^(?:[a-z0-9-]+|.+\.(?:local|lan|home|home\.arpa|internal))$/u.test(
    hostname,
  );
}

function isPrivateIpv4(hostname: string): boolean {
  if (!/^\d+\.\d+\.\d+\.\d+$/u.test(hostname)) return false;
  const octets = hostname.split(".").map(Number);
  if (octets.some((octet) => octet > 255)) return false;
  const [first, second] = octets;
  return (
    first === 10 ||
    (first === 172 && second !== undefined && second >= 16 && second <= 31) ||
    (first === 192 && second === 168)
  );
}

function validatePage(page: {
  readonly cursor: string | null;
  readonly fetchedAt: string;
  readonly items: readonly unknown[];
  readonly nextCursor: string | null;
}): void {
  if (page.items.length > LOCAL_PAGE_LIMIT) {
    throw new Error("Local page exceeds the bounded limit.");
  }
  validateCursor(page.cursor);
  validateCursor(page.nextCursor);
  if (!Number.isFinite(Date.parse(page.fetchedAt))) {
    throw new Error("Invalid local page timestamp.");
  }
}

function validateCursor(cursor: string | null): void {
  if (cursor !== null) {
    validateKey(cursor, "cursor");
  }
}

function validateKey(value: string, name: string): void {
  if (
    typeof value !== "string" ||
    value.length === 0 ||
    value.length > MAX_KEY_LENGTH ||
    /[\0\r\n]/u.test(value)
  ) {
    throw new Error(`Invalid local ${name}.`);
  }
}

function sanitizeReadingProgressIntent(
  intent: ReadingProgressOutboxIntent,
): ReadingProgressOutboxOperation {
  validateOperationId(intent.operationId);
  validateKey(intent.readingId, "reading ID");
  validateKey(intent.readingAttemptId, "reading attempt ID");
  const expectedRevision = normalizeRevision(intent.expectedRevision);
  if (!Number.isSafeInteger(intent.createdAt) || intent.createdAt < 0) {
    throw new Error("Invalid reading progress creation time.");
  }
  if (
    intent.observedAt !== null &&
    (typeof intent.observedAt !== "string" ||
      !Number.isFinite(Date.parse(intent.observedAt)))
  ) {
    throw new Error("Invalid reading progress observation time.");
  }
  validateProgressValue(intent.unit, intent.value);
  return {
    attemptCount: 0,
    createdAt: intent.createdAt,
    expectedRevision,
    failureCode: null,
    leaseExpiresAt: 0,
    leaseOwner: null,
    nextAttemptAt: intent.createdAt,
    observedAt: intent.observedAt,
    operationId: intent.operationId,
    readingId: intent.readingId,
    readingAttemptId: intent.readingAttemptId,
    state: "Pending",
    unit: intent.unit,
    value: intent.value,
  };
}

function normalizeRevision(value: number | string): string {
  if (typeof value !== "number" && typeof value !== "string") {
    throw new Error("Invalid reading progress revision.");
  }
  const canonical = typeof value === "number" ? value.toString() : value;
  if (!/^(0|[1-9][0-9]*)$/u.test(canonical)) {
    throw new Error("Invalid reading progress revision.");
  }
  if (typeof value === "number" && !Number.isSafeInteger(value)) {
    throw new Error("Invalid reading progress revision.");
  }
  return canonical;
}

function validateProgressValue(
  unit: ReadingProgressOutboxIntent["unit"],
  value: number,
): void {
  if (!readingProgressUnits.has(unit)) {
    throw new Error("Invalid reading progress unit.");
  }
  if (!Number.isFinite(value) || value < 0) {
    throw new Error("Invalid reading progress value.");
  }
  if (unit === "Percent") {
    if (value > 100 || !Number.isInteger(value * 1_000)) {
      throw new Error("Invalid reading progress value.");
    }
    return;
  }
  if (!Number.isInteger(value) || value > 100_000_000) {
    throw new Error("Invalid reading progress value.");
  }
}

function validateOperationId(value: string): void {
  if (
    typeof value !== "string" ||
    !/^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/u.test(
      value,
    )
  ) {
    throw new Error("Invalid reading progress operation ID.");
  }
}

function validateWorkerId(value: string): void {
  if (
    typeof value !== "string" ||
    value.length === 0 ||
    value.length > MAX_WORKER_ID_LENGTH ||
    /[\0\r\n]/u.test(value)
  ) {
    throw new Error("Invalid reading progress worker ID.");
  }
}

function isValidStoredReadingProgressOperation(
  operation: ReadingProgressOutboxOperation,
): boolean {
  try {
    const sanitized = sanitizeReadingProgressIntent(operation);
    if (
      operation.expectedRevision !== sanitized.expectedRevision ||
      !Number.isSafeInteger(operation.attemptCount) ||
      operation.attemptCount < 0 ||
      !Number.isSafeInteger(operation.nextAttemptAt) ||
      operation.nextAttemptAt < 0 ||
      !Number.isSafeInteger(operation.leaseExpiresAt) ||
      operation.leaseExpiresAt < 0 ||
      (operation.leaseOwner !== null &&
        !workerIdIsValid(operation.leaseOwner)) ||
      (operation.failureCode !== null &&
        (typeof operation.failureCode !== "string" ||
          operation.failureCode.length === 0 ||
          operation.failureCode.length > MAX_FAILURE_CODE_LENGTH ||
          /[\0\r\n]/u.test(operation.failureCode))) ||
      !readingProgressStates.has(operation.state)
    ) {
      return false;
    }
    return true;
  } catch {
    return false;
  }
}

function workerIdIsValid(value: string): boolean {
  try {
    validateWorkerId(value);
    return true;
  } catch {
    return false;
  }
}

function validateClaimOptions(options: ClaimReadingProgressOptions): void {
  validateWorkerId(options.workerId);
  if (!Number.isSafeInteger(options.now) || options.now < 0) {
    throw new Error("Invalid reading progress claim time.");
  }
  if (
    !Number.isSafeInteger(options.leaseDurationMs) ||
    options.leaseDurationMs < 1_000 ||
    options.leaseDurationMs > 60_000
  ) {
    throw new Error("Invalid reading progress lease duration.");
  }
  if (
    !Number.isInteger(options.limit) ||
    options.limit < 1 ||
    options.limit > LOCAL_READING_PROGRESS_DRAIN_LIMIT
  ) {
    throw new Error("Invalid reading progress claim limit.");
  }
}

function validateLocalTimestamp(value: number, name: string): void {
  if (!Number.isSafeInteger(value) || value < 0) {
    throw new Error(`Invalid reading progress ${name}.`);
  }
}

function validateFailure(failure: ReadingProgressFailure): void {
  if (
    failure.failureCode.length === 0 ||
    failure.failureCode.length > MAX_FAILURE_CODE_LENGTH ||
    /[\0\r\n]/u.test(failure.failureCode)
  ) {
    throw new Error("Invalid reading progress failure code.");
  }
  if (
    !Number.isSafeInteger(failure.nextAttemptAt) ||
    failure.nextAttemptAt < 0
  ) {
    throw new Error("Invalid reading progress retry time.");
  }
}

function pageKey(cursor: string | null): string {
  return cursor ?? FIRST_PAGE_KEY;
}

function bookPageKey(
  libraryId: string,
  state: OfflineCopyState,
  cursor: string | null,
): string {
  return JSON.stringify([libraryId, state, pageKey(cursor)]);
}

function pictureKey({ libraryId, catalogEntryId, side }: PictureKey): string {
  validateKey(libraryId, "library ID");
  validateKey(catalogEntryId, "catalog entry ID");
  return `${libraryId}/${catalogEntryId}/${side}`;
}

// A visited page has three parts in its key, so no cursor can match this.
function bookListKey(libraryId: string, state: OfflineCopyState): string {
  return JSON.stringify([libraryId, state, "every book", true]);
}

function newestFirst(
  left: OfflineBookProjection,
  right: OfflineBookProjection,
): number {
  return (
    Date.parse(right.createdAt) - Date.parse(left.createdAt) ||
    right.id.localeCompare(left.id)
  );
}

function sanitizeLibrary(
  item: OfflineLibraryProjection,
): OfflineLibraryProjection {
  validateKey(item.id, "library ID");
  return {
    id: item.id,
    name: item.name,
    description: item.description,
    isVisibleOnProfile: item.isVisibleOnProfile,
    role: item.role,
    createdAt: item.createdAt,
    joinedAt: item.joinedAt,
  };
}

function sanitizeBook(item: OfflineBookProjection): OfflineBookProjection {
  validateKey(item.id, "book ID");
  return {
    id: item.id,
    catalogEntryId: item.catalogEntryId,
    workId: item.workId,
    title: item.title,
    subtitle: item.subtitle,
    isbn: item.isbn,
    format: item.format,
    medium: item.medium,
    scope: item.scope,
    sharedEditionId: item.sharedEditionId,
    authors: [...item.authors],
    translators: [...item.translators],
    state: item.state,
    hideFromPublic: item.hideFromPublic,
    canEditMetadata: item.canEditMetadata,
    revision: item.revision,
    createdAt: item.createdAt,
    // Pages saved before the API listed the edition's extent omit it.
    ...(item.pageCount === undefined ? {} : { pageCount: item.pageCount }),
    ...(item.durationSeconds === undefined
      ? {}
      : { durationSeconds: item.durationSeconds }),
    ...(item.coverDesign === undefined
      ? {}
      : { coverDesign: item.coverDesign }),
    ...(item.heightMillimetres === undefined
      ? {}
      : { heightMillimetres: item.heightMillimetres }),
    ...(item.hasCover === undefined
      ? {}
      : {
          hasCover: item.hasCover,
          coverRevision: item.coverRevision ?? null,
          spineAspect: item.spineAspect ?? null,
        }),
  };
}

function isDefined<T>(value: T | undefined): value is T {
  return value !== undefined;
}

async function prunePages<TPage extends StoredLibraryPage>(
  pages: Table<TPage, string>,
  limit: number,
): Promise<readonly TPage[]> {
  if ((await pages.count()) <= limit) return [];

  const storedPages = await pages.toArray();
  const overflow = storedPages.length - limit;
  if (overflow <= 0) return [];

  const evicted = storedPages
    .sort(
      (left, right) =>
        Date.parse(left.fetchedAt) - Date.parse(right.fetchedAt) ||
        left.key.localeCompare(right.key),
    )
    .slice(0, overflow);
  await pages.bulkDelete(evicted.map((page) => page.key));
  return evicted;
}

async function deleteUnreferencedItems<TItem, TPage extends StoredLibraryPage>(
  items: Table<TItem, string>,
  pages: Table<TPage, string>,
  candidatePages: readonly (TPage | undefined)[],
): Promise<void> {
  const candidateIds = new Set(
    candidatePages.flatMap((page) => page?.itemIds ?? []),
  );
  if (candidateIds.size === 0) return;

  const referencedIds = new Set(
    (await pages.toArray()).flatMap((page) => page.itemIds),
  );
  await items.bulkDelete(
    [...candidateIds].filter((itemId) => !referencedIds.has(itemId)),
  );
}
