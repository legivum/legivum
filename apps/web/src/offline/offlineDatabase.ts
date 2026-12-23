import Dexie, { type Table } from "dexie";
import type {
  IntakeDraftV1,
  LibrarySyncCheckpoint,
  OfflineBookProjection,
  OfflineCopyState,
  OfflineLibraryProjection,
  ReadingProgressOutboxOperation,
} from "./localDataStore";

export const LOCAL_SCHEMA_VERSION = 4;

export interface StoredSyncedLibrary {
  readonly libraryId: string;
  readonly version: string;
  readonly library: OfflineLibraryProjection;
}

export interface ScopeMetadata {
  readonly key: "scope";
  readonly accountId: string;
  readonly instanceOrigin: string;
  readonly schemaVersion: number;
}

export interface StoredLibraryPage {
  readonly key: string;
  readonly itemIds: readonly string[];
  readonly nextCursor: string | null;
  readonly fetchedAt: string;
}

export interface StoredBook {
  readonly id: string;
  readonly libraryId: string;
  readonly state: OfflineCopyState;
  readonly item: OfflineBookProjection;
}

export interface StoredBookPage extends StoredLibraryPage {
  readonly libraryId: string;
  readonly state: OfflineCopyState;
}

export class OfflineDatabase extends Dexie {
  readonly metadata!: Table<ScopeMetadata, string>;
  readonly libraries!: Table<OfflineLibraryProjection, string>;
  readonly libraryPages!: Table<StoredLibraryPage, string>;
  readonly books!: Table<StoredBook, string>;
  readonly bookPages!: Table<StoredBookPage, string>;
  readonly readingProgressOutbox!: Table<
    ReadingProgressOutboxOperation,
    string
  >;
  readonly intakeDrafts!: Table<IntakeDraftV1, [string, string]>;

  readonly librarySync!: Table<LibrarySyncCheckpoint, string>;
  readonly librarySyncItems!: Table<StoredSyncedLibrary, string>;

  /** Set once this app closed the database on purpose; it stays closed. */
  retired = false;
  onRetired: ((reason: "deleted" | "upgraded") => void) | null = null;

  constructor(name: string) {
    // Every open is explicit, so a closed handle can never recreate the name.
    super(name, { autoOpen: false });
    this.on("versionchange", (event: IDBVersionChangeEvent) => {
      this.retire();
      this.onRetired?.(event.newVersion === null ? "deleted" : "upgraded");
      // Stops Dexie's default handler, which would allow reopening.
      return false;
    });
    this.version(1).stores({
      metadata: "key",
      libraries: "id",
      libraryPages: "key",
      books: "id",
      bookPages: "key",
    });
    this.version(3)
      .stores({
        metadata: "key",
        libraries: "id",
        libraryPages: "key",
        books: "id",
        bookPages: "key",
        readingProgressOutbox:
          "operationId,&readingAttemptId,[state+nextAttemptAt],leaseExpiresAt",
        intakeDrafts: "[libraryId+id],libraryId,[libraryId+status],updatedAt",
      })
      .upgrade(async (transaction) => {
        await transaction
          .table<ScopeMetadata, string>("metadata")
          .update("scope", { schemaVersion: 3 });
      });
    this.version(LOCAL_SCHEMA_VERSION)
      .stores({
        books: "id,libraryId",
        bookPages: "key,libraryId",
        librarySync: "key",
        librarySyncItems: "libraryId",
      })
      .upgrade(async (transaction) => {
        await transaction
          .table<ScopeMetadata, string>("metadata")
          .update("scope", { schemaVersion: LOCAL_SCHEMA_VERSION });
      });
  }

  retire(): void {
    this.retired = true;
    this.close({ disableAutoOpen: true });
  }
}
