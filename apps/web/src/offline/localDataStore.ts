import type { components } from "../shared/api/generated/schema";

export const LOCAL_PAGE_LIMIT = 100;
export const LOCAL_LIBRARY_PAGE_LIMIT = 100;
export const LOCAL_BOOK_PAGE_LIMIT = 500;
/** A longer list is saved up to here, newest books first. */
export const LOCAL_BOOK_LIST_LIMIT = 10_000;
/** Photos beyond this make room, those not looked at for longest first. */
export const LOCAL_PICTURE_BYTES_LIMIT = 200 * 1024 * 1024;
export const LOCAL_READING_PROGRESS_OUTBOX_LIMIT = 10_000;
export const LOCAL_READING_PROGRESS_DRAIN_LIMIT = 20;
export const LOCAL_INTAKE_DRAFT_LIMIT = 500;

export type OfflineCopyState = "Active" | "Archived";

export interface LocalDataScope {
  readonly accountId: string;
  readonly instanceOrigin: string;
}

export type LibraryPullPage = components["schemas"]["LibraryPullResponse"];

export interface LibrarySyncCheckpoint {
  readonly key: "libraries";
  readonly revision: string;
  readonly authorityGeneration: string;
  readonly cursor: string | null;
  readonly phase: LibraryPullPage["phase"];
  readonly hasMore: boolean;
  readonly offlineAccessExpiresAt: string | null;
  readonly highWaterAt: number;
  readonly maxChangeVersion: string;
  readonly fetchedAt: string | null;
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
  // Absent from pages saved before the API listed the edition's extent.
  readonly pageCount?: number | string | null;
  readonly durationSeconds?: number | string | null;
  // The chosen generated cover ("style:colour"), when the library picked one.
  readonly coverDesign?: string | null;
  readonly heightMillimetres?: number | string | null;
  // Which photos the book has. Absent from lists saved before photos were.
  readonly hasCover?: boolean;
  readonly coverRevision?: number | string | null;
  readonly spineAspect?: number | string | null;
}

export type PictureSide = "front" | "spine";

export interface PictureKey {
  readonly libraryId: string;
  readonly catalogEntryId: string;
  readonly side: PictureSide;
}

export interface SavedPicture {
  readonly revision: string;
  readonly bytes: ArrayBuffer;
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

export interface BookListWrite {
  readonly libraryId: string;
  readonly state: OfflineCopyState;
  readonly items: readonly OfflineBookProjection[];
  readonly fetchedAt: string;
}

export type IntakeDraftStatus = "Ready" | "Added";
export type IntakeDraftSource = "Manual" | "SharedCatalog";

/** About the copy itself; absent from drafts saved before it could be said. */
export interface IntakeCopyDetailsV1 {
  readonly binding?: string | null;
  readonly condition?: string | null;
  readonly acquiredOn?: string | null;
  readonly acquisitionSource?: string | null;
  readonly note?: string | null;
}

export interface IntakeManualBookV1 extends IntakeCopyDetailsV1 {
  readonly title: string;
  readonly authors: readonly string[];
  readonly translators?: readonly string[];
  readonly isbn: string | null;
  readonly format: "Print" | "EBook" | "Audiobook";
  readonly subtitle?: string | null;
  readonly titleLanguage?: string | null;
  readonly editionLanguage?: string | null;
  readonly publisher?: string | null;
  readonly publicationPlace?: string | null;
  readonly publicationYear?: number | null;
  readonly editionNumber?: number | null;
  readonly editionStatement?: string | null;
  readonly pageCount?: number | null;
  readonly seriesTitle?: string | null;
  readonly seriesNumber?: string | null;
  readonly heightMillimetres?: number | null;
  readonly copyMedium: "Physical" | "Digital";
  readonly hideFromPublic: boolean;
  readonly locationId: string | null;
}

export interface IntakeSharedBookV1 extends IntakeCopyDetailsV1 {
  readonly sharedEditionId: string;
  readonly title: string;
  readonly authors: readonly string[];
  readonly translators?: readonly string[];
  readonly isbn: string | null;
  readonly format: string;
  readonly subtitle?: string | null;
  readonly titleLanguage?: string | null;
  readonly editionLanguage?: string | null;
  readonly publisher?: string | null;
  readonly publicationPlace?: string | null;
  readonly publicationYear?: number | null;
  readonly editionNumber?: number | null;
  readonly editionStatement?: string | null;
  readonly pageCount?: number | null;
  readonly seriesTitle?: string | null;
  readonly seriesNumber?: string | null;
  readonly heightMillimetres?: number | null;
  readonly copyMedium: "Physical" | "Digital";
  readonly hideFromPublic: boolean;
  readonly locationId: string | null;
}

export type IntakeDraftV1 = Readonly<{
  id: string;
  version: 1;
  libraryId: string;
  idempotencyKey: string;
  source: IntakeDraftSource;
  status: IntakeDraftStatus;
  failureKind: string | null;
  createdAt: number;
  updatedAt: number;
}> &
  (
    | Readonly<{ source: "Manual"; book: IntakeManualBookV1 }>
    | Readonly<{ source: "SharedCatalog"; book: IntakeSharedBookV1 }>
  );

export type ReadingProgressUnit = "Page" | "Percent" | "Location" | "Seconds";

export interface ReadingProgressOutboxIntent {
  readonly operationId: string;
  readonly readingId: string;
  readonly readingAttemptId: string;
  readonly expectedRevision: number | string;
  readonly unit: ReadingProgressUnit;
  readonly value: number;
  readonly observedAt: string | null;
  readonly createdAt: number;
}

export type ReadingProgressOutboxState =
  "Pending" | "Retryable" | "Conflict" | "Rejected" | "InterventionRequired";

export interface ReadingProgressOutboxOperation extends Omit<
  ReadingProgressOutboxIntent,
  "expectedRevision"
> {
  readonly expectedRevision: string;
  readonly state: ReadingProgressOutboxState;
  readonly attemptCount: number;
  readonly nextAttemptAt: number;
  readonly failureCode: string | null;
  readonly leaseOwner: string | null;
  readonly leaseExpiresAt: number;
}

export type EnqueueReadingProgressOutcome =
  | {
      readonly kind: "enqueued";
      readonly operation: ReadingProgressOutboxOperation;
    }
  | {
      readonly kind: "already-unresolved";
      readonly operation: ReadingProgressOutboxOperation;
    }
  | { readonly kind: "full" };

export interface ClaimReadingProgressOptions {
  readonly workerId: string;
  readonly now: number;
  readonly leaseDurationMs: number;
  readonly limit: number;
}

export interface ReadingProgressFailure {
  readonly state: Exclude<ReadingProgressOutboxState, "Pending">;
  readonly failureCode: string;
  readonly nextAttemptAt: number;
}

export type ReplaceTerminalReadingProgressOutcome =
  | {
      readonly kind: "replaced";
      readonly operation: ReadingProgressOutboxOperation;
    }
  | { readonly kind: "unavailable" };

/**
 * `lease`: outbox and intake writes also need a valid offline access lease.
 * `closing` pauses those writes until `resume` restores the previous mode.
 */
export type LocalWriteGate = "open" | "lease" | "closing" | "resume";

/** Writes are paused while a tab deletes this partition. */
export class LocalStorePausedError extends Error {
  override readonly name = "LocalStorePausedError";
}

/** The offline access lease no longer allows writing. */
export class LocalAccessExpiredError extends Error {
  override readonly name = "LocalAccessExpiredError";
}

export interface LocalDataStore {
  /** Fail-closed lease check; a partition without a checkpoint is denied. */
  readOfflineAccess(now: number): Promise<boolean>;
  /** Reading progress and ready drafts that the server does not have yet. */
  countUnsyncedInput(): Promise<number>;
  setWriteGate(mode: LocalWriteGate): void;
  initializeLibrarySync(now: number): Promise<LibrarySyncCheckpoint>;
  beginLibrarySyncSession(now: number): Promise<LibrarySyncCheckpoint>;
  readLibrarySyncCheckpoint(
    now?: number,
  ): Promise<LibrarySyncCheckpoint | null>;
  withdrawLibrarySyncAuthority(
    expectedAuthorityGeneration: string,
    now: number,
  ): Promise<boolean>;
  resetLibrarySync(expectedRevision: string, now: number): Promise<boolean>;
  applyLibraryPullPage(
    expectedRevision: string,
    page: LibraryPullPage,
    now: number,
  ): Promise<boolean>;
  replaceLibraryPage(page: LibraryPageWrite): Promise<void>;
  readLibraryPage(
    cursor: string | null,
    now?: number,
  ): Promise<OfflinePage<OfflineLibraryProjection> | null>;
  replaceBookPage(page: BookPageWrite): Promise<void>;
  readBookPage(
    libraryId: string,
    state: OfflineCopyState,
    cursor: string | null,
    now?: number,
  ): Promise<OfflinePage<OfflineBookProjection> | null>;
  /**
   * Saves every book of a library at once, so a broken download leaves the
   * former list. `false` when the library may not be read any more.
   */
  replaceBookList(list: BookListWrite, now?: number): Promise<boolean>;
  /**
   * The whole saved list, newest first, with what visited pages learned since;
   * without one, the first visited page.
   */
  readBookList(
    libraryId: string,
    state: OfflineCopyState,
    now?: number,
  ): Promise<OfflinePage<OfflineBookProjection> | null>;
  /** When the whole list was last saved. */
  readBookListTime(
    libraryId: string,
    state: OfflineCopyState,
  ): Promise<string | null>;
  /** A photo of a book in a library that may still be read, or `null`. */
  readPicture(key: PictureKey, now?: number): Promise<SavedPicture | null>;
  /** `false` when it was not kept; that never matters to the caller's page. */
  savePicture(
    picture: PictureKey & SavedPicture,
    now?: number,
  ): Promise<boolean>;
  removePicture(key: PictureKey): Promise<void>;
  /** Revisions by "entry/side". */
  listPictures(libraryId: string): Promise<ReadonlyMap<string, string>>;
  listIntakeDrafts(libraryId: string): Promise<readonly IntakeDraftV1[]>;
  putIntakeDraft(draft: IntakeDraftV1): Promise<void>;
  removeIntakeDraft(libraryId: string, draftId: string): Promise<boolean>;
  enqueueReadingProgress(
    intent: ReadingProgressOutboxIntent,
  ): Promise<EnqueueReadingProgressOutcome>;
  claimDueReadingProgress(
    options: ClaimReadingProgressOptions,
  ): Promise<readonly ReadingProgressOutboxOperation[]>;
  completeReadingProgress(
    operationId: string,
    leaseOwner: string,
  ): Promise<boolean>;
  recordReadingProgressFailure(
    operationId: string,
    leaseOwner: string,
    failure: ReadingProgressFailure,
  ): Promise<boolean>;
  listReadingProgressOutbox(
    readingAttemptId?: string,
  ): Promise<readonly ReadingProgressOutboxOperation[]>;
  retryReadingProgress(operationId: string, now: number): Promise<boolean>;
  removeTerminalReadingProgress(operationId: string): Promise<boolean>;
  replaceTerminalReadingProgress(
    operationId: string,
    replacement: ReadingProgressOutboxIntent,
  ): Promise<ReplaceTerminalReadingProgressOutcome>;
  clear(): Promise<void>;
  close(): void;
  deletePartition(): Promise<void>;
}
