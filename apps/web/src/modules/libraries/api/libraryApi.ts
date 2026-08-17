import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type LibraryListItem = components["schemas"]["LibraryListItemResponse"];
export type BookListItem = components["schemas"]["BookListItemResponse"];
export type AddBookRequest = components["schemas"]["AddBookRequest"];
export type SharedEditionSearchItem =
  components["schemas"]["SharedCatalogEditionSearchItem"];
export type ReuseSharedBookRequest =
  components["schemas"]["ReuseSharedBookRequest"];

export type ListLibrariesOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly LibraryListItem[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "invalid" }
  | { readonly kind: "error" };

export async function listLibraries(
  client: LegivumApiClient,
  cursor?: string,
): Promise<ListLibrariesOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/libraries", {
      params: {
        query: {
          limit: 20,
          ...(cursor === undefined ? {} : { cursor }),
        },
      },
    });
    if (data !== undefined) {
      return {
        kind: "ok",
        items: data.items,
        nextCursor: data.nextCursor,
      };
    }
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 400) {
      return { kind: "invalid" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type CreateLibraryOutcome =
  | { readonly kind: "created" }
  | { readonly kind: "invalid" }
  | { readonly kind: "conflict" }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "error" };

export async function createLibrary(
  client: LegivumApiClient,
  idempotencyKey: string,
  name: string,
  description: string | null,
): Promise<CreateLibraryOutcome> {
  try {
    const { data, response } = await client.POST("/api/v1/libraries", {
      body: { name, description },
      params: {
        header: {
          "Idempotency-Key": idempotencyKey,
          // The authenticated fetch guard replaces this type-level placeholder
          // with the private in-memory token immediately before transmission.
          "X-CSRF-Token": "managed-by-auth-provider",
        },
      },
    });
    if (data !== undefined) {
      return { kind: "created" };
    }
    if (response.status === 400) {
      return { kind: "invalid" };
    }
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 409) {
      return { kind: "conflict" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type ListLibraryBooksOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly BookListItem[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "forbidden" | "not-found" | "invalid" | "error" };

export async function listLibraryBooks(
  client: LegivumApiClient,
  libraryId: string,
  cursor?: string,
): Promise<ListLibraryBooksOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/books",
      {
        params: {
          path: { libraryId },
          query: { limit: 20, ...(cursor === undefined ? {} : { cursor }) },
        },
      },
    );
    if (data !== undefined) {
      return { kind: "ok", items: data.items, nextCursor: data.nextCursor };
    }
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 403) return { kind: "forbidden" };
    if (response.status === 404) return { kind: "not-found" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type AddLibraryBookOutcome =
  | { readonly kind: "created" }
  | {
      readonly kind:
        | "invalid"
        | "unauthorized"
        | "forbidden"
        | "not-found"
        | "conflict"
        | "error";
    };

export async function addLibraryBook(
  client: LegivumApiClient,
  libraryId: string,
  idempotencyKey: string,
  book: AddBookRequest,
): Promise<AddLibraryBookOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/libraries/{libraryId}/books",
      {
        body: book,
        params: {
          path: { libraryId },
          header: {
            "Idempotency-Key": idempotencyKey,
            "X-CSRF-Token": "managed-by-auth-provider",
          },
        },
      },
    );
    if (data !== undefined) return { kind: "created" };
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 403) return { kind: "forbidden" };
    if (response.status === 404) return { kind: "not-found" };
    if (response.status === 409) return { kind: "conflict" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type SearchSharedEditionsOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly SharedEditionSearchItem[];
    }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "invalid" | "error" };

export async function searchSharedEditions(
  client: LegivumApiClient,
  query: string,
): Promise<SearchSharedEditionsOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/catalog/editions", {
      params: { query: { query, limit: 10 } },
    });
    if (data !== undefined) return { kind: "ok", items: data.items };
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type ReuseSharedBookOutcome =
  | { readonly kind: "created" }
  | {
      readonly kind:
        | "invalid"
        | "unauthorized"
        | "forbidden"
        | "not-found"
        | "edition-missing"
        | "conflict"
        | "error";
    };

export async function reuseSharedBook(
  client: LegivumApiClient,
  libraryId: string,
  idempotencyKey: string,
  request: ReuseSharedBookRequest,
): Promise<ReuseSharedBookOutcome> {
  try {
    const { data, error, response } = await client.POST(
      "/api/v1/libraries/{libraryId}/books/from-shared",
      {
        body: request,
        params: {
          path: { libraryId },
          header: { "Idempotency-Key": idempotencyKey },
        },
      },
    );
    if (data !== undefined) return { kind: "created" };
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 403) return { kind: "forbidden" };
    if (response.status === 404) {
      // A stale search result and a removed library both answer 404, but only
      // the first one is recoverable by searching again.
      return error.code === "legivum.catalog.shared_edition_not_found"
        ? { kind: "edition-missing" }
        : { kind: "not-found" };
    }
    if (response.status === 409) return { kind: "conflict" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type PromoteCatalogEntryOutcome =
  | { readonly kind: "promoted" }
  | {
      readonly kind:
        "invalid" | "unauthorized" | "forbidden" | "not-found" | "error";
    };

export async function promoteCatalogEntry(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
): Promise<PromoteCatalogEntryOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/promote",
      { params: { path: { libraryId, catalogEntryId } } },
    );
    if (data !== undefined) return { kind: "promoted" };
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 403) return { kind: "forbidden" };
    if (response.status === 404) return { kind: "not-found" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}
