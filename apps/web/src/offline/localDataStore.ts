export const LOCAL_PAGE_LIMIT = 100;
export const LOCAL_LIBRARY_PAGE_LIMIT = 100;
export const LOCAL_BOOK_PAGE_LIMIT = 500;

export type OfflineCopyState = "Active" | "Archived";

export interface LocalDataScope {
  readonly accountId: string;
  readonly instanceOrigin: string;
}

export interface OfflineLibraryProjection {
  readonly id: string;
  readonly name: string;
  readonly description: string | null;
  readonly isVisibleOnProfile: boolean;
  readonly role: string;
  readonly createdAt: string;
  readonly joinedAt: string;
}

export interface OfflineBookProjection {
  readonly id: string;
  readonly catalogEntryId: string;
  readonly workId: string;
  readonly title: string;
  readonly subtitle: string | null;
  readonly isbn: string | null;
  readonly format: "Print" | "EBook" | "Audiobook";
  readonly medium: "Physical" | "Digital";
  readonly scope: string;
  readonly sharedEditionId: string | null;
  readonly authors: readonly string[];
  readonly translators: readonly string[];
  readonly state: OfflineCopyState;
  readonly hideFromPublic: boolean;
  readonly canEditMetadata: boolean;
  readonly revision: number | string;
  readonly createdAt: string;
}

export interface OfflinePage<T> {
  readonly items: readonly T[];
  readonly nextCursor: string | null;
  readonly fetchedAt: string;
}

export interface LibraryPageWrite extends OfflinePage<OfflineLibraryProjection> {
  readonly cursor: string | null;
}

export interface BookPageWrite extends OfflinePage<OfflineBookProjection> {
  readonly libraryId: string;
  readonly state: OfflineCopyState;
  readonly cursor: string | null;
}

export interface LocalDataStore {
  replaceLibraryPage(page: LibraryPageWrite): Promise<void>;
  readLibraryPage(
    cursor: string | null,
  ): Promise<OfflinePage<OfflineLibraryProjection> | null>;
  replaceBookPage(page: BookPageWrite): Promise<void>;
  readBookPage(
    libraryId: string,
    state: OfflineCopyState,
    cursor: string | null,
  ): Promise<OfflinePage<OfflineBookProjection> | null>;
  clear(): Promise<void>;
  close(): void;
  deletePartition(): Promise<void>;
}
