import type {
  LibraryPullPage,
  LibrarySyncCheckpoint,
  OfflineLibraryProjection,
} from "./localDataStore";

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/u;
const roles = new Set(["Owner", "Admin", "Editor", "Viewer"]);
const int64Max = 9_223_372_036_854_775_807n;

export class LibraryPullProtocolError extends Error {
  constructor() {
    super("Invalid library sync response or checkpoint.");
  }
}
export function assertSyncClock(now: number): void {
  if (!Number.isSafeInteger(now) || now < 0 || now > 8_640_000_000_000_000)
    throw new LibraryPullProtocolError();
}
export function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
export function isSyncVersion(value: unknown): value is string {
  return (
    typeof value === "string" &&
    /^(0|[1-9][0-9]{0,18})$/u.test(value) &&
    BigInt(value) <= int64Max
  );
}
export function isSyncCursor(value: unknown): value is string {
  return (
    typeof value === "string" &&
    value.length > 0 &&
    value.length <= 2_048 &&
    /^[A-Za-z0-9_-]+$/u.test(value)
  );
}
function isTimestamp(value: unknown): value is string {
  return (
    typeof value === "string" &&
    value.length <= 40 &&
    /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/u.test(
      value,
    ) &&
    Number.isFinite(Date.parse(value))
  );
}
function boundedText(
  value: unknown,
  length: number,
  allowEmpty = false,
): value is string {
  if (typeof value !== "string" || (!allowEmpty && value.length === 0))
    return false;
  // The server and PostgreSQL count Unicode scalars, not UTF-16 code units.
  let count = 0;
  for (const scalar of value) {
    if (scalar === "\0" || ++count > length) return false;
  }
  return true;
}
export function parseSyncLibrary(value: unknown): OfflineLibraryProjection {
  if (
    !isRecord(value) ||
    typeof value.id !== "string" ||
    !uuid.test(value.id) ||
    !boundedText(value.name, 120) ||
    !(
      value.description === null || boundedText(value.description, 2_000, true)
    ) ||
    typeof value.isVisibleOnProfile !== "boolean" ||
    typeof value.role !== "string" ||
    !roles.has(value.role) ||
    !isTimestamp(value.createdAt) ||
    !isTimestamp(value.joinedAt)
  )
    throw new LibraryPullProtocolError();
  return {
    id: value.id,
    name: value.name,
    description: value.description,
    isVisibleOnProfile: value.isVisibleOnProfile,
    role: value.role,
    createdAt: value.createdAt,
    joinedAt: value.joinedAt,
  };
}
export function parseLibraryPullPage(value: unknown): LibraryPullPage {
  if (
    !isRecord(value) ||
    (value.phase !== "Baseline" && value.phase !== "Changes") ||
    !Array.isArray(value.items) ||
    value.items.length > 100 ||
    !isSyncCursor(value.nextCursor) ||
    typeof value.hasMore !== "boolean" ||
    !(
      value.offlineAccessExpiresAt === null ||
      isTimestamp(value.offlineAccessExpiresAt)
    )
  )
    throw new LibraryPullProtocolError();
  if (
    (value.phase === "Baseline" && !value.hasMore) ||
    ((value.phase === "Baseline" || value.hasMore) &&
      value.offlineAccessExpiresAt !== null) ||
    (!value.hasMore && value.offlineAccessExpiresAt === null)
  )
    throw new LibraryPullProtocolError();
  const items: LibraryPullPage["items"] = [];
  const ids = new Set<string>();
  for (const item of value.items) {
    if (
      !isRecord(item) ||
      typeof item.libraryId !== "string" ||
      !uuid.test(item.libraryId) ||
      !isSyncVersion(item.version) ||
      ids.has(item.libraryId)
    )
      throw new LibraryPullProtocolError();
    ids.add(item.libraryId);
    if (item.state === "Removed") {
      if (
        value.phase !== "Changes" ||
        Object.keys(item).some(
          (key) => !["libraryId", "version", "state"].includes(key),
        )
      )
        throw new LibraryPullProtocolError();
      items.push({
        libraryId: item.libraryId,
        version: item.version,
        state: "Removed",
      });
    } else if (item.state === "Upserted") {
      const library = parseSyncLibrary(item.library);
      if (library.id !== item.libraryId) throw new LibraryPullProtocolError();
      items.push({
        libraryId: item.libraryId,
        version: item.version,
        state: "Upserted",
        library,
      });
    } else throw new LibraryPullProtocolError();
  }
  return {
    phase: value.phase,
    items,
    nextCursor: value.nextCursor,
    hasMore: value.hasMore,
    offlineAccessExpiresAt: value.offlineAccessExpiresAt,
  };
}
export function parseLibrarySyncCheckpoint(
  value: unknown,
): LibrarySyncCheckpoint {
  if (
    !isRecord(value) ||
    value.key !== "libraries" ||
    typeof value.revision !== "string" ||
    !uuid.test(value.revision) ||
    typeof value.authorityGeneration !== "string" ||
    !uuid.test(value.authorityGeneration) ||
    !(value.cursor === null || isSyncCursor(value.cursor)) ||
    (value.phase !== "Baseline" && value.phase !== "Changes") ||
    typeof value.hasMore !== "boolean" ||
    !(
      value.offlineAccessExpiresAt === null ||
      isTimestamp(value.offlineAccessExpiresAt)
    ) ||
    typeof value.highWaterAt !== "number" ||
    !isSyncVersion(value.maxChangeVersion) ||
    !(value.fetchedAt === null || isTimestamp(value.fetchedAt))
  )
    throw new LibraryPullProtocolError();
  assertSyncClock(value.highWaterAt);
  if (
    (value.phase === "Baseline" &&
      (!value.hasMore ||
        value.offlineAccessExpiresAt !== null ||
        value.maxChangeVersion !== "0")) ||
    (!value.hasMore && value.offlineAccessExpiresAt === null) ||
    (value.cursor === null) !== (value.fetchedAt === null) ||
    (value.cursor === null && value.phase !== "Baseline")
  )
    throw new LibraryPullProtocolError();
  return {
    key: "libraries",
    revision: value.revision,
    authorityGeneration: value.authorityGeneration,
    cursor: value.cursor,
    phase: value.phase,
    hasMore: value.hasMore,
    offlineAccessExpiresAt: value.offlineAccessExpiresAt,
    highWaterAt: value.highWaterAt,
    maxChangeVersion: value.maxChangeVersion,
    fetchedAt: value.fetchedAt,
  };
}
