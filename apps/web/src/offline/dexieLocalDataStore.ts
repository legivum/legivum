import Dexie, { type Table } from "dexie";

import {
  LOCAL_BOOK_PAGE_LIMIT,
  LOCAL_LIBRARY_PAGE_LIMIT,
  LOCAL_PAGE_LIMIT,
  type BookPageWrite,
  type LibraryPageWrite,
  type LocalDataScope,
  type LocalDataStore,
  type OfflineBookProjection,
  type OfflineCopyState,
  type OfflineLibraryProjection,
  type OfflinePage,
} from "./localDataStore";

const LOCAL_SCHEMA_VERSION = 1;
const FIRST_PAGE_KEY = "first";
const MAX_KEY_LENGTH = 2_048;
const canonicalAccountId =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/u;

interface ScopeMetadata {
  readonly key: "scope";
  readonly accountId: string;
  readonly instanceOrigin: string;
  readonly schemaVersion: number;
}

interface StoredLibraryPage {
  readonly key: string;
  readonly itemIds: readonly string[];
  readonly nextCursor: string | null;
  readonly fetchedAt: string;
}

interface StoredBook {
  readonly id: string;
  readonly libraryId: string;
  readonly state: OfflineCopyState;
  readonly item: OfflineBookProjection;
}

interface StoredBookPage extends StoredLibraryPage {
  readonly libraryId: string;
  readonly state: OfflineCopyState;
}

class OfflineDatabase extends Dexie {
  readonly metadata!: Table<ScopeMetadata, string>;
  readonly libraries!: Table<OfflineLibraryProjection, string>;
  readonly libraryPages!: Table<StoredLibraryPage, string>;
  readonly books!: Table<StoredBook, string>;
  readonly bookPages!: Table<StoredBookPage, string>;

  constructor(name: string) {
    super(name);
    this.version(LOCAL_SCHEMA_VERSION).stores({
      metadata: "key",
      libraries: "id",
      libraryPages: "key",
      books: "id",
      bookPages: "key",
    });
  }
}

export interface OpenDexieLocalDataStoreOptions {
  readonly databaseName?: string;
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
  await database.open();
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
    database.close({ disableAutoOpen: true });
    throw error;
  }

  return new DexieLocalDataStore(database);
}

class DexieLocalDataStore implements LocalDataStore {
  #closed = false;

  constructor(private readonly database: OfflineDatabase) {}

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
  ): Promise<OfflinePage<OfflineLibraryProjection> | null> {
    this.ensureOpen();
    validateCursor(cursor);
    return this.database.transaction(
      "r",
      this.database.libraries,
      this.database.libraryPages,
      async () => {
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
  ): Promise<OfflinePage<OfflineBookProjection> | null> {
    this.ensureOpen();
    validateKey(libraryId, "library ID");
    validateCursor(cursor);
    return this.database.transaction(
      "r",
      this.database.books,
      this.database.bookPages,
      async () => {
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

  async clear(): Promise<void> {
    this.ensureOpen();
    await this.database.transaction(
      "rw",
      [
        this.database.libraries,
        this.database.libraryPages,
        this.database.books,
        this.database.bookPages,
      ],
      async () => {
        await Promise.all([
          this.database.libraries.clear(),
          this.database.libraryPages.clear(),
          this.database.books.clear(),
          this.database.bookPages.clear(),
        ]);
      },
    );
  }

  close(): void {
    if (!this.#closed) {
      this.database.close({ disableAutoOpen: true });
      this.#closed = true;
    }
  }

  async deletePartition(): Promise<void> {
    const databaseName = this.database.name;
    this.close();
    await Dexie.delete(databaseName);
  }

  private ensureOpen(): void {
    if (this.#closed) {
      throw new Error("Local data store is closed.");
    }
  }
}

function normalizeScope(scope: LocalDataScope): LocalDataScope {
  try {
    const url = new URL(scope.instanceOrigin);
    const loopbackHttp =
      url.protocol === "http:" &&
      (url.hostname === "localhost" ||
        url.hostname === "127.0.0.1" ||
        url.hostname === "[::1]");
    if (
      (url.protocol !== "https:" && !loopbackHttp) ||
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
    value.length === 0 ||
    value.length > MAX_KEY_LENGTH ||
    /[\0\r\n]/u.test(value)
  ) {
    throw new Error(`Invalid local ${name}.`);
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
