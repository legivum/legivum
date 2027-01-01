import type { LegivumApiClient } from "../../../shared/api/apiClient";

export type LibraryCategory = Readonly<{
  id: string;
  name: string;
  bookCount: number;
  /**
   * What it is in every Legivum; null when it means something only here. A
   * newer server may name one this app does not know.
   */
  subject: string | null;
  /** The category it lies under; null at the top. */
  parentId: string | null;
  /** With the books of all categories below it, each counted once. */
  totalBookCount: number;
}>;
export type LibraryCategories = Readonly<{
  items: readonly LibraryCategory[];
  /** Books in none of them; null when the server does not say. */
  booksWithout: number | null;
}>;
export type BookCategory = Readonly<{ id: string; name: string }>;

/** As many as the server lets one book have. */
export const MOST_CATEGORIES = 10;

export type CategoryFailure =
  | "name-taken"
  | "too-deep"
  | "under-itself"
  | "too-many"
  | "invalid"
  | "forbidden"
  | "not-found"
  | "error";

const csrf = { "X-CSRF-Token": "managed-by-auth-provider" } as const;

export async function listLibraryCategories(
  client: LegivumApiClient,
  libraryId: string,
): Promise<LibraryCategories | null> {
  try {
    const { data } = await client.GET(
      "/api/v1/libraries/{libraryId}/categories",
      { params: { path: { libraryId } } },
    );
    if (data === undefined) return null;
    // A server before 0.4.0 and a phone without one leave the number out.
    const without = data.booksWithoutCategory as number | string | undefined;
    return {
      items: data.items.map((item) => ({
        ...item,
        bookCount: Number(item.bookCount),
        parentId: item.parentId ?? null,
        totalBookCount: Number(item.totalBookCount),
      })),
      booksWithout: without === undefined ? null : Number(without),
    };
  } catch {
    return null;
  }
}

export async function getBookCategories(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
): Promise<readonly BookCategory[] | null> {
  try {
    const { data } = await client.GET(
      "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/categories",
      { params: { path: { libraryId, catalogEntryId } } },
    );
    return data?.items ?? null;
  } catch {
    return null;
  }
}

export function setBookCategories(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  names: readonly string[],
): Promise<CategoryFailure | null> {
  return change(() =>
    client.PUT(
      "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/categories",
      {
        body: { names: [...names] },
        params: { path: { libraryId, catalogEntryId }, header: csrf },
      },
    ),
  );
}

export function giveCategories(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryIds: readonly string[],
  names: readonly string[],
): Promise<CategoryFailure | null> {
  return change(() =>
    client.POST("/api/v1/libraries/{libraryId}/categories/change-books", {
      body: {
        catalogEntryIds: [...catalogEntryIds],
        add: [...names],
        remove: [],
      },
      params: { path: { libraryId }, header: csrf },
    }),
  );
}

export function createLibraryCategory(
  client: LegivumApiClient,
  libraryId: string,
  name: string,
  parentId: string | null,
): Promise<CategoryFailure | null> {
  return change(() =>
    client.POST("/api/v1/libraries/{libraryId}/categories", {
      body: { name, parentId },
      params: { path: { libraryId }, header: csrf },
    }),
  );
}

export function changeLibraryCategory(
  client: LegivumApiClient,
  libraryId: string,
  categoryId: string,
  name: string,
  subject: string | null,
  /** Left out, it stays where it is. */
  parent?: Readonly<{ id: string | null }>,
): Promise<CategoryFailure | null> {
  return change(() =>
    client.PUT("/api/v1/libraries/{libraryId}/categories/{categoryId}", {
      body: { name, subject, ...(parent === undefined ? {} : { parent }) },
      params: { path: { libraryId, categoryId }, header: csrf },
    }),
  );
}

export function removeLibraryCategory(
  client: LegivumApiClient,
  libraryId: string,
  categoryId: string,
): Promise<CategoryFailure | null> {
  return change(() =>
    client.DELETE("/api/v1/libraries/{libraryId}/categories/{categoryId}", {
      params: { path: { libraryId, categoryId }, header: csrf },
    }),
  );
}

async function change(
  send: () => Promise<{ error?: unknown; response: Response }>,
): Promise<CategoryFailure | null> {
  try {
    const { error, response } = await send();
    if (response.ok) return null;
    if (response.status === 400) return "invalid";
    if (response.status === 403) return "forbidden";
    if (response.status === 404) return "not-found";
    if (response.status !== 409) return "error";
    const code =
      typeof error === "object" && error !== null && "code" in error
        ? error.code
        : null;
    if (code === "legivum.libraries.category_name_taken") return "name-taken";
    if (code === "legivum.libraries.category_too_deep") return "too-deep";
    if (code === "legivum.libraries.category_under_itself")
      return "under-itself";
    return "too-many";
  } catch {
    return "error";
  }
}
