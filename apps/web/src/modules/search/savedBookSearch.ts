import type { LocalDataStore, OfflineBookProjection } from "../../offline";
import { lettersOf } from "../libraries";

export type SavedSearchItem = Readonly<{
  book: OfflineBookProjection;
  libraryId: string;
  libraryName: string;
}>;

export type SavedSearchResult = Readonly<{
  items: readonly SavedSearchItem[];
  // The oldest of the lists that were searched.
  fetchedAt: string;
}>;

export type SavedSearchFilters = Readonly<{
  query: string;
  libraryId?: string;
  state?: "Active" | "Archived";
  sort?: "newest" | "title";
}>;

/** Every word has to be somewhere in the book, as the server has it. */
export function matchesSavedBook(
  book: OfflineBookProjection,
  query: string,
): boolean {
  const isbn = query.replace(/[\s-]/gu, "").toUpperCase();
  if (book.isbn !== null && isbn !== "" && book.isbn === isbn) return true;
  const text = lettersOf(
    [book.title, book.subtitle, ...book.authors, ...book.translators].join(
      "\n",
    ),
  );
  return lettersOf(query)
    .split(/\s+/u)
    .every((word) => text.includes(word));
}

/** `null` when nothing on this device may be searched. */
export async function searchSavedBooks(
  store: LocalDataStore,
  { query, libraryId, state = "Active", sort = "newest" }: SavedSearchFilters,
): Promise<SavedSearchResult | null> {
  const libraries = await store.readLibraryPage(null);
  const items: SavedSearchItem[] = [];
  let fetchedAt: string | null = null;
  for (const library of libraries?.items ?? []) {
    if (libraryId !== undefined && library.id !== libraryId) continue;
    const list = await store.readBookList(library.id, state);
    if (list === null) continue;
    if (fetchedAt === null || list.fetchedAt < fetchedAt)
      fetchedAt = list.fetchedAt;
    for (const book of list.items)
      if (matchesSavedBook(book, query))
        items.push({ book, libraryId: library.id, libraryName: library.name });
  }
  if (fetchedAt === null) return null;
  return {
    items: items.sort((left, right) =>
      sort === "title"
        ? left.book.title.localeCompare(right.book.title, "tr")
        : Date.parse(right.book.createdAt) - Date.parse(left.book.createdAt),
    ),
    fetchedAt,
  };
}
