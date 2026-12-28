import { afterEach, describe, expect, it } from "vitest";

import {
  deriveLocalPartitionName,
  openDexieLocalDataStore,
} from "./dexieLocalDataStore";
import {
  LOCAL_BOOK_PAGE_LIMIT,
  type IntakeDraftV1,
  LOCAL_LIBRARY_PAGE_LIMIT,
  type OfflineBookProjection,
  type OfflineLibraryProjection,
} from "./localDataStore";

const accountA = "00000000-0000-0000-0000-0000000000a1";
const accountB = "00000000-0000-0000-0000-0000000000b2";
const originA = "https://library.example";
const openedStores: Awaited<ReturnType<typeof openDexieLocalDataStore>>[] = [];

afterEach(async () => {
  await Promise.all(
    openedStores.splice(0).map(async (store) => store.deletePartition()),
  );
});

describe("Dexie LocalDataStore contract", () => {
  it("persists intake drafts across reopen and isolates them by library", async () => {
    const libraryA = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
    const libraryB = "01989d56-e1db-7d8f-8f38-4f4b5ec04de8";
    const store = await openStore(accountA);
    const draft = intakeDraft(libraryA);

    await store.putIntakeDraft(draft);
    await expect(store.listIntakeDrafts(libraryB)).resolves.toEqual([]);
    store.close();
    openedStores.splice(openedStores.indexOf(store), 1);

    const reopened = await openStore(accountA);
    await expect(reopened.listIntakeDrafts(libraryA)).resolves.toEqual([draft]);

    const added = {
      ...draft,
      status: "Added" as const,
      updatedAt: draft.updatedAt + 1,
    };
    await reopened.putIntakeDraft(added);
    await expect(reopened.listIntakeDrafts(libraryA)).resolves.toEqual([added]);
    await expect(reopened.removeIntakeDraft(libraryA, draft.id)).resolves.toBe(
      true,
    );
    await expect(reopened.listIntakeDrafts(libraryA)).resolves.toEqual([]);
  });

  it("removes intake records with malformed failure or visibility fields", async () => {
    const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
    const store = await openStore(accountA);
    const databaseName = await deriveLocalPartitionName({
      accountId: accountA,
      instanceOrigin: originA,
    });
    const first = intakeDraft(libraryId);
    const second = {
      ...intakeDraft(libraryId),
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df8",
      idempotencyKey: "01989d56-e1db-7d8f-8f38-4f4b5ec04df7",
    };
    await putRawRecord(databaseName, "intakeDrafts", {
      ...first,
      failureKind: 7,
    });
    await putRawRecord(databaseName, "intakeDrafts", {
      ...second,
      book: { ...second.book, hideFromPublic: "false" },
    });

    await expect(store.listIntakeDrafts(libraryId)).resolves.toEqual([]);
    await expect(countRecords(databaseName, "intakeDrafts")).resolves.toBe(0);
  });

  it("keeps what a draft says about the copy, and refuses what it cannot be", async () => {
    const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
    const store = await openStore(accountA);
    const plain = intakeDraft(libraryId);
    const draft = {
      ...plain,
      book: {
        ...plain.book,
        binding: "Paperback",
        condition: "Good",
        acquiredOn: "2026-08-01",
        acquisitionSource: "Used bookshop",
        note: "Signed.\nSecond line.",
      },
    } as typeof plain;
    await store.putIntakeDraft(draft);
    const [stored] = await store.listIntakeDrafts(libraryId);
    expect(stored?.book).toMatchObject(draft.book);
    await expect(
      store.putIntakeDraft({
        ...draft,
        book: { ...draft.book, acquiredOn: "yesterday" },
      } as typeof plain),
    ).rejects.toThrow("acquisition date");
  });

  it("derives opaque, stable, account and instance isolated partition names", async () => {
    const canonical = await deriveLocalPartitionName({
      accountId: accountA,
      instanceOrigin: `${originA}:443/`,
    });
    const same = await deriveLocalPartitionName({
      accountId: accountA.toUpperCase(),
      instanceOrigin: "https://LIBRARY.example",
    });
    const otherAccount = await deriveLocalPartitionName({
      accountId: accountB,
      instanceOrigin: originA,
    });
    const otherInstance = await deriveLocalPartitionName({
      accountId: accountA,
      instanceOrigin: "https://other.example",
    });

    expect(canonical).toBe(same);
    expect(otherAccount).not.toBe(canonical);
    expect(otherInstance).not.toBe(canonical);
    expect(canonical).not.toContain("library.example");
    expect(canonical).not.toContain(accountA);
  });

  it.each([
    "http://library.example",
    "http://8.8.8.8",
    "http://172.15.0.1",
    "http://172.32.0.1",
    "http://192.168.1.29.evil.example",
    "http://local.evil.example",
    "https://library.example/path",
    "https://user:secret@library.example",
    "not-an-origin",
  ])("rejects the unsafe instance origin %s", async (instanceOrigin) => {
    await expect(
      deriveLocalPartitionName({ accountId: accountA, instanceOrigin }),
    ).rejects.toThrow("Invalid local data scope");
  });

  it.each([
    "http://192.168.1.29:8080",
    "http://umbrel.local:8080",
    "http://casaos:8080",
    "http://10.0.0.2:8080",
    "http://172.16.0.2:8080",
    "http://172.31.255.254:8080",
  ])(
    "persists intake drafts for a configured LAN instance %s",
    async (instanceOrigin) => {
      const scope = { accountId: accountA, instanceOrigin };
      const draft = intakeDraft("01989d56-e1db-7d8f-8f38-4f4b5ec04de7");
      const store = await openDexieLocalDataStore(scope);
      openedStores.push(store);
      await store.putIntakeDraft(draft);
      store.close();
      openedStores.splice(openedStores.indexOf(store), 1);
      const reopened = await openDexieLocalDataStore(scope);
      openedStores.push(reopened);
      await expect(reopened.listIntakeDrafts(draft.libraryId)).resolves.toEqual(
        [draft],
      );
      const otherAccount = await deriveLocalPartitionName({
        ...scope,
        accountId: accountB,
      });
      const otherPort = await deriveLocalPartitionName({
        ...scope,
        instanceOrigin: instanceOrigin.replace(":8080", ":8081"),
      });
      const name = await deriveLocalPartitionName(scope);
      expect(otherAccount).not.toBe(name);
      expect(otherPort).not.toBe(name);
    },
  );

  it("commits and reads bounded library and book pages in stable order", async () => {
    const store = await openStore(accountA);
    const libraries = [library("library-2"), library("library-1")];
    const books = [book("book-2", "library-1"), book("book-1", "library-1")];

    await store.replaceLibraryPage({
      cursor: null,
      fetchedAt: "2026-08-27T12:00:00.000Z",
      items: libraries,
      nextCursor: "next-libraries",
    });
    await store.replaceBookPage({
      cursor: null,
      fetchedAt: "2026-08-27T12:01:00.000Z",
      items: books,
      libraryId: "library-1",
      nextCursor: null,
      state: "Active",
    });

    await expect(store.readLibraryPage(null)).resolves.toEqual({
      fetchedAt: "2026-08-27T12:00:00.000Z",
      items: libraries,
      nextCursor: "next-libraries",
    });
    await expect(
      store.readBookPage("library-1", "Active", null),
    ).resolves.toEqual({
      fetchedAt: "2026-08-27T12:01:00.000Z",
      items: books,
      nextCursor: null,
    });
  });

  it("rejects oversized pages and never exposes another partition", async () => {
    const first = await openStore(accountA);
    const second = await openStore(accountB);
    await first.replaceLibraryPage({
      cursor: null,
      fetchedAt: "2026-08-27T12:00:00.000Z",
      items: [library("private-library")],
      nextCursor: null,
    });

    await expect(second.readLibraryPage(null)).resolves.toBeNull();
    await expect(
      first.replaceLibraryPage({
        cursor: null,
        fetchedAt: "2026-08-27T12:00:00.000Z",
        items: Array.from({ length: 101 }, (_, index) =>
          library(`library-${index.toString()}`),
        ),
        nextCursor: null,
      }),
    ).rejects.toThrow("Local page exceeds the bounded limit");
  });

  it("fails closed if a database name resolves to different scope metadata", async () => {
    const databaseName = `legivum-offline-test-${crypto.randomUUID()}`;
    const first = await openDexieLocalDataStore(
      { accountId: accountA, instanceOrigin: originA },
      { databaseName },
    );
    openedStores.push(first);

    await expect(
      openDexieLocalDataStore(
        { accountId: accountB, instanceOrigin: originA },
        { databaseName },
      ),
    ).rejects.toThrow("Local data partition scope mismatch");
  });

  it("persists only the declared projection and can clear or delete its partition", async () => {
    const store = await openStore(accountA);
    const taintedLibrary = {
      ...library("private-library"),
      csrfToken: "must-not-be-persisted",
    };
    await store.replaceLibraryPage({
      cursor: null,
      fetchedAt: "2026-08-27T12:00:00.000Z",
      items: [taintedLibrary],
      nextCursor: null,
    });

    const stored = await store.readLibraryPage(null);
    expect(JSON.stringify(stored)).not.toContain("must-not-be-persisted");
    await store.clear();
    await expect(store.readLibraryPage(null)).resolves.toBeNull();

    await store.replaceLibraryPage({
      cursor: null,
      fetchedAt: "2026-08-27T12:00:00.000Z",
      items: [library("recreated-library")],
      nextCursor: null,
    });
    await store.deletePartition();
    const reopened = await openStore(accountA);
    await expect(reopened.readLibraryPage(null)).resolves.toBeNull();
  });

  it("keeps 100 libraries and 10,000 books bounded and indexed", async () => {
    const store = await openStore(accountA);
    const libraries = Array.from({ length: 100 }, (_, index) =>
      library(`library-${index.toString().padStart(3, "0")}`),
    );
    const startedAt = performance.now();

    await store.replaceLibraryPage({
      cursor: null,
      fetchedAt: "2026-08-27T12:00:00.000Z",
      items: libraries,
      nextCursor: null,
    });
    for (const libraryItem of libraries) {
      await store.replaceBookPage({
        cursor: null,
        fetchedAt: "2026-08-27T12:00:00.000Z",
        items: Array.from({ length: 100 }, (_, index) =>
          book(`${libraryItem.id}-book-${index.toString()}`, libraryItem.id),
        ),
        libraryId: libraryItem.id,
        nextCursor: null,
        state: "Active",
      });
    }
    const writeDurationMs = performance.now() - startedAt;
    const readStartedAt = performance.now();
    const page = await store.readBookPage("library-050", "Active", null);
    const readDurationMs = performance.now() - readStartedAt;

    expect(page?.items).toHaveLength(100);
    expect(writeDurationMs).toBeLessThan(10_000);
    expect(readDurationMs).toBeLessThan(1_000);
    console.info(
      `M2-OFF-001 baseline: 100 libraries/10,000 books write=${writeDurationMs.toFixed(1)}ms read=${readDurationMs.toFixed(1)}ms`,
    );
  });

  it("evicts the oldest pages when partition-wide bounds are reached", async () => {
    const store = await openStore(accountA);
    const timestamp = Date.parse("2026-08-27T12:00:00.000Z");

    for (let index = 0; index <= LOCAL_LIBRARY_PAGE_LIMIT; index += 1) {
      await store.replaceLibraryPage({
        cursor: `library-page-${index.toString().padStart(3, "0")}`,
        fetchedAt: new Date(timestamp + index).toISOString(),
        items: [library(`bounded-library-${index.toString()}`)],
        nextCursor: null,
      });
    }
    await expect(store.readLibraryPage("library-page-000")).resolves.toBeNull();
    await expect(
      store.readLibraryPage(
        `library-page-${LOCAL_LIBRARY_PAGE_LIMIT.toString().padStart(3, "0")}`,
      ),
    ).resolves.not.toBeNull();

    for (let index = 0; index <= LOCAL_BOOK_PAGE_LIMIT; index += 1) {
      await store.replaceBookPage({
        cursor: `book-page-${index.toString().padStart(3, "0")}`,
        fetchedAt: new Date(timestamp + index).toISOString(),
        items: [book(`bounded-book-${index.toString()}`, "library-1")],
        libraryId: "library-1",
        nextCursor: null,
        state: "Active",
      });
    }
    await expect(
      store.readBookPage("library-1", "Active", "book-page-000"),
    ).resolves.toBeNull();
    await expect(
      store.readBookPage(
        "library-1",
        "Active",
        `book-page-${LOCAL_BOOK_PAGE_LIMIT.toString().padStart(3, "0")}`,
      ),
    ).resolves.not.toBeNull();

    const databaseName = await deriveLocalPartitionName({
      accountId: accountA,
      instanceOrigin: originA,
    });
    await expect(countRecords(databaseName, "libraryPages")).resolves.toBe(
      LOCAL_LIBRARY_PAGE_LIMIT,
    );
    await expect(countRecords(databaseName, "libraries")).resolves.toBe(
      LOCAL_LIBRARY_PAGE_LIMIT,
    );
    await expect(countRecords(databaseName, "bookPages")).resolves.toBe(
      LOCAL_BOOK_PAGE_LIMIT,
    );
    await expect(countRecords(databaseName, "books")).resolves.toBe(
      LOCAL_BOOK_PAGE_LIMIT,
    );
  });
});

async function countRecords(
  databaseName: string,
  objectStoreName: string,
): Promise<number> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(databaseName);
    request.onerror = () => {
      reject(request.error ?? new Error("Could not open the local database."));
    };
    request.onsuccess = () => {
      const database = request.result;
      const transaction = database.transaction(objectStoreName, "readonly");
      const countRequest = transaction.objectStore(objectStoreName).count();
      countRequest.onerror = () => {
        reject(
          countRequest.error ?? new Error("Could not count local records."),
        );
      };
      countRequest.onsuccess = () => {
        resolve(countRequest.result);
      };
      transaction.oncomplete = () => {
        database.close();
      };
    };
  });
}

async function putRawRecord(
  databaseName: string,
  objectStoreName: string,
  value: unknown,
): Promise<void> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(databaseName);
    request.onerror = () => {
      reject(request.error ?? new Error("Could not open the local database."));
    };
    request.onsuccess = () => {
      const database = request.result;
      const transaction = database.transaction(objectStoreName, "readwrite");
      transaction.objectStore(objectStoreName).put(value);
      transaction.onerror = () => {
        database.close();
        reject(
          transaction.error ?? new Error("Could not seed a malformed record."),
        );
      };
      transaction.oncomplete = () => {
        database.close();
        resolve();
      };
    };
  });
}

async function openStore(accountId: string) {
  const store = await openDexieLocalDataStore({
    accountId,
    instanceOrigin: originA,
  });
  openedStores.push(store);
  return store;
}

function library(id: string): OfflineLibraryProjection {
  return {
    createdAt: "2026-08-27T10:00:00.000Z",
    description: null,
    id,
    isVisibleOnProfile: false,
    joinedAt: "2026-08-27T10:00:00.000Z",
    name: `Library ${id}`,
    role: "Owner",
  };
}

function book(id: string, libraryId: string): OfflineBookProjection {
  return {
    authors: ["Author"],
    canEditMetadata: true,
    catalogEntryId: `${id}-catalog`,
    createdAt: "2026-08-27T10:00:00.000Z",
    format: "Print",
    hideFromPublic: false,
    id,
    isbn: null,
    medium: "Physical",
    revision: "1",
    scope: "Local",
    sharedEditionId: null,
    state: "Active",
    subtitle: null,
    title: `Book ${id}`,
    translators: [],
    workId: `${libraryId}-work-${id}`,
  };
}

function intakeDraft(libraryId: string): IntakeDraftV1 {
  return {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df9",
    version: 1,
    libraryId,
    idempotencyKey: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa",
    source: "Manual",
    status: "Ready",
    failureKind: null,
    createdAt: 1_787_918_400_000,
    updatedAt: 1_787_918_400_000,
    book: {
      title: "Poetics",
      authors: ["Aristotle"],
      translators: [],
      isbn: "9780140446364",
      editionNumber: 2,
      editionStatement: "Second edition",
      format: "Print",
      copyMedium: "Physical",
      hideFromPublic: false,
      locationId: null,
    },
  };
}
