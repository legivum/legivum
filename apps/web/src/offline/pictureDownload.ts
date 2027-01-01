import { anySignal } from "../shared/platform/anySignal";
import type { LegivumApiClient } from "../shared/api/apiClient";
import type { LocalDataStore, PictureSide } from "./localDataStore";

/** One run fetches this many at most; the next goes on from there. */
export const PICTURES_AT_ONCE = 400;

const REQUEST_TIMEOUT_MS = 20_000;
const MOST_BYTES = 1_048_576;
const paths = {
  front:
    "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/cover/content",
  spine:
    "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/cover/spine/content",
} as const;

export type PictureStore = Pick<
  LocalDataStore,
  | "readLibraryPage"
  | "readBookList"
  | "listPictures"
  | "savePicture"
  | "removePicture"
>;

/**
 * Fetches the photos of the books on the saved lists that this device does
 * not have yet, one after another, so that they are there without a
 * connection. Not over mobile data: a page somebody opens still gets its own.
 */
export async function downloadPictures({
  store,
  client,
  signal,
  metered = isMetered,
}: Readonly<{
  store: PictureStore;
  client: LegivumApiClient;
  signal: AbortSignal;
  metered?: () => boolean;
}>): Promise<void> {
  let left = PICTURES_AT_ONCE;
  const libraries = await store.readLibraryPage(null);
  for (const { id: libraryId } of libraries?.items ?? []) {
    const books = await store.readBookList(libraryId, "Active");
    const saved = await store.listPictures(libraryId);
    for (const book of books?.items ?? []) {
      // Lists saved by an older version do not say.
      if (book.hasCover === undefined) continue;
      const revision = String(book.coverRevision ?? 0);
      for (const [side, present] of [
        ["front", book.hasCover],
        ["spine", book.spineAspect != null],
      ] as const) {
        const picture = {
          libraryId,
          catalogEntryId: book.catalogEntryId,
          side,
        };
        const known = saved.get(`${book.catalogEntryId}/${side}`);
        if (!present) {
          if (known !== undefined) await store.removePicture(picture);
          continue;
        }
        if (known === revision) continue;
        if (left === 0 || signal.aborted || metered()) return;
        left -= 1;
        const bytes = await fetchPicture(client, picture, signal);
        if (bytes === "stop") return;
        if (bytes === null) continue;
        // No room is no reason to go on asking for more.
        if (!(await store.savePicture({ ...picture, revision, bytes }))) return;
      }
    }
  }
}

async function fetchPicture(
  client: LegivumApiClient,
  {
    libraryId,
    catalogEntryId,
    side,
  }: Readonly<{ libraryId: string; catalogEntryId: string; side: PictureSide }>,
  signal: AbortSignal,
): Promise<ArrayBuffer | null | "stop"> {
  try {
    const { data, response } = await client.GET(paths[side], {
      params: { path: { libraryId, catalogEntryId } },
      parseAs: "arrayBuffer",
      signal: anySignal([signal, AbortSignal.timeout(REQUEST_TIMEOUT_MS)]),
    });
    // Taken away since the list was saved.
    if (response.status === 404) return null;
    if (data === undefined) return "stop";
    const isJpeg =
      response.headers.get("Content-Type")?.split(";", 1)[0]?.trim() ===
      "image/jpeg";
    return isJpeg && data.byteLength > 0 && data.byteLength <= MOST_BYTES
      ? data
      : null;
  } catch {
    return "stop";
  }
}

interface Connection {
  readonly type?: string;
  readonly saveData?: boolean;
}

function isMetered(): boolean {
  const { connection } = navigator as Navigator & { connection?: Connection };
  return connection?.saveData === true || connection?.type === "cellular";
}
