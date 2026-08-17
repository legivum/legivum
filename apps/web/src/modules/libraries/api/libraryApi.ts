import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type LibraryListItem = components["schemas"]["LibraryListItemResponse"];
export type BookListItem = components["schemas"]["BookListItemResponse"];
export type AddBookRequest = components["schemas"]["AddBookRequest"];
export type SharedEditionSearchItem =
  components["schemas"]["SharedCatalogEditionSearchItem"];
export type ReuseSharedBookRequest =
  components["schemas"]["ReuseSharedBookRequest"];
export type CopyDetail = components["schemas"]["CopyDetailResponse"];
export type CopyUpdateRequest = components["schemas"]["UpdateCopyRequest"];
export type BookMetadata = components["schemas"]["BookMetadataResponse"];
export type UpdateBookMetadataRequest =
  components["schemas"]["UpdateBookMetadataRequest"];
export type LibraryLocation = components["schemas"]["LocationResponse"];
export type CreateLocationRequest =
  components["schemas"]["CreateLocationRequest"];
export type CopyLifecycleState = "Active" | "Archived";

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
  state: CopyLifecycleState,
  cursor?: string,
): Promise<ListLibraryBooksOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/books",
      {
        params: {
          path: { libraryId },
          query: {
            limit: 20,
            state,
            ...(cursor === undefined ? {} : { cursor }),
          },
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

export type BookMetadataReadOutcome =
  | { readonly kind: "ok"; readonly metadata: BookMetadata }
  | { readonly kind: "unauthorized" | "forbidden" | "not-found" | "error" };

export async function getLibraryBookMetadata(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
): Promise<BookMetadataReadOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}",
      { params: { path: { libraryId, catalogEntryId } } },
    );
    if (data !== undefined) return { kind: "ok", metadata: data };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 403) return { kind: "forbidden" };
    if (response.status === 404) return { kind: "not-found" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type BookMetadataMutationOutcome =
  | { readonly kind: "ok"; readonly metadata: BookMetadata }
  | {
      readonly kind:
        | "invalid"
        | "unauthorized"
        | "forbidden"
        | "not-found"
        | "conflict"
        | "error";
    };

export async function updateLibraryBookMetadata(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  request: UpdateBookMetadataRequest,
): Promise<BookMetadataMutationOutcome> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}",
      {
        body: request,
        params: {
          path: { libraryId, catalogEntryId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", metadata: data };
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

export type CopyReadOutcome =
  | { readonly kind: "ok"; readonly copy: CopyDetail }
  | { readonly kind: "unauthorized" | "not-found" | "error" };

export async function getLibraryCopy(
  client: LegivumApiClient,
  libraryId: string,
  copyId: string,
): Promise<CopyReadOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/copies/{copyId}",
      { params: { path: { libraryId, copyId } } },
    );
    if (data !== undefined) return { kind: "ok", copy: data };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 404) return { kind: "not-found" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type LocationListOutcome =
  | { readonly kind: "ok"; readonly items: readonly LibraryLocation[] }
  | { readonly kind: "unauthorized" | "not-found" | "error" };

export async function listLibraryLocations(
  client: LegivumApiClient,
  libraryId: string,
): Promise<LocationListOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/locations",
      { params: { path: { libraryId } } },
    );
    if (data !== undefined) return { kind: "ok", items: data.items };
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 404) return { kind: "not-found" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type CopyMutationOutcome =
  | { readonly kind: "ok"; readonly copy: CopyDetail }
  | {
      readonly kind:
        | "invalid"
        | "unauthorized"
        | "forbidden"
        | "not-found"
        | "conflict"
        | "error";
    };

export async function updateLibraryCopy(
  client: LegivumApiClient,
  libraryId: string,
  copyId: string,
  request: CopyUpdateRequest,
): Promise<CopyMutationOutcome> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/libraries/{libraryId}/copies/{copyId}",
      {
        body: request,
        params: {
          path: { libraryId, copyId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    return copyMutationOutcome(data, response.status);
  } catch {
    return { kind: "error" };
  }
}

export async function changeLibraryCopyState(
  client: LegivumApiClient,
  libraryId: string,
  copyId: string,
  state: CopyLifecycleState,
  expectedRevision: number | string,
): Promise<CopyMutationOutcome> {
  try {
    const path =
      state === "Archived"
        ? "/api/v1/libraries/{libraryId}/copies/{copyId}/archive"
        : "/api/v1/libraries/{libraryId}/copies/{copyId}/restore";
    const { data, response } = await client.POST(path, {
      body: { expectedRevision },
      params: {
        path: { libraryId, copyId },
        header: { "X-CSRF-Token": "managed-by-auth-provider" },
      },
    });
    return copyMutationOutcome(data, response.status);
  } catch {
    return { kind: "error" };
  }
}

export type CreateLocationOutcome =
  | { readonly kind: "ok"; readonly location: LibraryLocation }
  | {
      readonly kind:
        | "invalid"
        | "unauthorized"
        | "forbidden"
        | "not-found"
        | "conflict"
        | "error";
    };

export async function createLibraryLocation(
  client: LegivumApiClient,
  libraryId: string,
  request: CreateLocationRequest,
): Promise<CreateLocationOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/libraries/{libraryId}/locations",
      {
        body: request,
        params: {
          path: { libraryId },
          header: {
            "Idempotency-Key": crypto.randomUUID(),
            "X-CSRF-Token": "managed-by-auth-provider",
          },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", location: data };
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

function copyMutationOutcome(
  data: CopyDetail | undefined,
  status: number,
): CopyMutationOutcome {
  if (data !== undefined) return { kind: "ok", copy: data };
  if (status === 400) return { kind: "invalid" };
  if (status === 401) return { kind: "unauthorized" };
  if (status === 403) return { kind: "forbidden" };
  if (status === 404) return { kind: "not-found" };
  if (status === 409) return { kind: "conflict" };
  return { kind: "error" };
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
