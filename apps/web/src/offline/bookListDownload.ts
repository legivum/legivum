import { anySignal } from "../shared/platform/anySignal";
import type { LegivumApiClient } from "../shared/api/apiClient";
import {
  LOCAL_BOOK_LIST_LIMIT,
  type LocalDataStore,
  type OfflineBookProjection,
  type OfflineCopyState,
} from "./localDataStore";

/** How old a saved list may get while the app stays open. */
export const BOOK_LIST_MAX_AGE_MS = 15 * 60_000;

const PAGE_SIZE = 50;
const REQUEST_TIMEOUT_MS = 15_000;
const states: readonly OfflineCopyState[] = ["Active", "Archived"];

export type BookListStore = Pick<
  LocalDataStore,
  "readLibraryPage" | "readBookListTime" | "replaceBookList"
>;

/**
 * Keeps every book of every library on the device, not only the pages
 * somebody has opened. Runs after the libraries are in step and says nothing:
 * whatever fails is tried again after the next sync. Returns whether a list
 * is new.
 */
export async function downloadBookLists({
  store,
  client,
  signal,
  now = Date.now,
}: Readonly<{
  store: BookListStore;
  client: LegivumApiClient;
  signal: AbortSignal;
  now?: () => number;
}>): Promise<boolean> {
  let renewed = false;
  const libraries = await store.readLibraryPage(null, now());
  for (const library of libraries?.items ?? []) {
    for (const state of states) {
      const saved = await store.readBookListTime(library.id, state);
      const age = saved === null ? null : now() - Date.parse(saved);
      if (age !== null && age >= 0 && age < BOOK_LIST_MAX_AGE_MS) continue;
      const startedAt = now();
      const outcome = await fetchEveryBook(client, library.id, state, signal);
      if (signal.aborted || outcome === "stop") return renewed;
      // Another library may still be readable.
      if (outcome === "skip") break;
      renewed = true;
      await store.replaceBookList(
        {
          libraryId: library.id,
          state,
          items: outcome,
          fetchedAt: new Date(startedAt).toISOString(),
        },
        now(),
      );
    }
  }
  return renewed;
}

type BookQuery = Readonly<{
  limit: number;
  state: OfflineCopyState;
  cursor?: string;
}>;

async function fetchEveryBook(
  client: LegivumApiClient,
  libraryId: string,
  state: OfflineCopyState,
  signal: AbortSignal,
): Promise<readonly OfflineBookProjection[] | "skip" | "stop"> {
  const books = new Map<string, OfflineBookProjection>();
  let cursor: string | null = null;
  do {
    const query: BookQuery = {
      limit: PAGE_SIZE,
      state,
      ...(cursor === null ? {} : { cursor }),
    };
    try {
      const { data, response } = await client.GET(
        "/api/v1/libraries/{libraryId}/books",
        {
          signal: anySignal([signal, AbortSignal.timeout(REQUEST_TIMEOUT_MS)]),
          params: { path: { libraryId }, query },
        },
      );
      if (response.status === 403 || response.status === 404) return "skip";
      if (data === undefined) return "stop";
      for (const book of data.items) books.set(book.id, book);
      // A server that repeats itself must not keep the phone busy.
      if (cursor !== null && data.nextCursor === cursor) return "stop";
      cursor = data.nextCursor;
    } catch {
      return "stop";
    }
  } while (cursor !== null && books.size + PAGE_SIZE <= LOCAL_BOOK_LIST_LIMIT);
  return [...books.values()];
}
