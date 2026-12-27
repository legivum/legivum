import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type {
  BookListItem,
  BookListSort,
  CopyLifecycleState,
} from "../api/libraryApi";

/** The list as the reader left it, for coming back from a book. */
export interface LeftList {
  readonly copyState: CopyLifecycleState;
  readonly sort: BookListSort;
  readonly categoryId: string | null;
  readonly items: readonly BookListItem[];
  readonly nextCursor: string | null;
}

// In memory only, and gone with the signed-in client.
const lists = new WeakMap<LegivumApiClient, Map<string, LeftList>>();

export function leaveList(
  client: LegivumApiClient,
  libraryId: string,
  list: LeftList,
): void {
  const mine = lists.get(client) ?? new Map<string, LeftList>();
  mine.set(libraryId, list);
  lists.set(client, mine);
}

export function forgetList(client: LegivumApiClient, libraryId: string): void {
  lists.get(client)?.delete(libraryId);
}

export function leftList(
  client: LegivumApiClient,
  libraryId: string,
): LeftList | undefined {
  return lists.get(client)?.get(libraryId);
}
