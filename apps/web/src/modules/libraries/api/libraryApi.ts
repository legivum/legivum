import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";
import { createRandomId } from "../../../shared/platform/randomId";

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
export type LibraryInvitation =
  components["schemas"]["LibraryInvitationListItemResponse"];
export type LibraryMember =
  components["schemas"]["LibraryMemberListItemResponse"];
export type InvitationInspection =
  components["schemas"]["InspectLibraryInvitationResponse"];
export type AcceptedInvitation =
  components["schemas"]["AcceptLibraryInvitationResponse"];
export type AcceptedNewAccount =
  components["schemas"]["AcceptNewLibraryInvitationResponse"];

export type InvitationOutcomeKind =
  | "invalid"
  | "unauthorized"
  | "forbidden"
  | "not-found"
  | "conflict"
  | "rate-limited"
  | "error";

export type MemberOutcomeKind = InvitationOutcomeKind | "owner-protected";

export async function listLibraryMembers(
  client: LegivumApiClient,
  libraryId: string,
  cursor?: string,
): Promise<
  | {
      readonly kind: "ok";
      readonly items: readonly LibraryMember[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: InvitationOutcomeKind }
> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/members",
      {
        params: {
          path: { libraryId },
          query: { limit: 25, ...(cursor === undefined ? {} : { cursor }) },
        },
      },
    );
    if (data !== undefined) {
      return { kind: "ok", items: data.items, nextCursor: data.nextCursor };
    }
    return { kind: invitationFailure(response.status) };
  } catch {
    return { kind: "error" };
  }
}

export async function changeLibraryMemberRole(
  client: LegivumApiClient,
  libraryId: string,
  accountId: string,
  role: "Admin" | "Editor" | "Viewer",
): Promise<"changed" | MemberOutcomeKind> {
  try {
    const { error, response } = await client.PATCH(
      "/api/v1/libraries/{libraryId}/members/{accountId}",
      {
        body: { role },
        params: {
          path: { libraryId, accountId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (response.status === 204) return "changed";
    if (
      response.status === 409 &&
      error?.code === "legivum.libraries.member_owner_protected"
    ) {
      return "owner-protected";
    }
    return invitationFailure(response.status);
  } catch {
    return "error";
  }
}

export async function removeLibraryMember(
  client: LegivumApiClient,
  libraryId: string,
  accountId: string,
): Promise<"removed" | MemberOutcomeKind> {
  try {
    const { error, response } = await client.DELETE(
      "/api/v1/libraries/{libraryId}/members/{accountId}",
      {
        params: {
          path: { libraryId, accountId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (response.status === 204) return "removed";
    if (
      response.status === 409 &&
      error?.code === "legivum.libraries.member_owner_protected"
    ) {
      return "owner-protected";
    }
    return invitationFailure(response.status);
  } catch {
    return "error";
  }
}

export async function listLibraryInvitations(
  client: LegivumApiClient,
  libraryId: string,
  cursor?: string,
): Promise<
  | {
      readonly kind: "ok";
      readonly items: readonly LibraryInvitation[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: InvitationOutcomeKind }
> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/invitations",
      {
        params: {
          path: { libraryId },
          query: { limit: 25, ...(cursor === undefined ? {} : { cursor }) },
        },
      },
    );
    if (data !== undefined) {
      return { kind: "ok", items: data.items, nextCursor: data.nextCursor };
    }
    return { kind: invitationFailure(response.status) };
  } catch {
    return { kind: "error" };
  }
}

export async function createLibraryInvitation(
  client: LegivumApiClient,
  libraryId: string,
  role: "Admin" | "Editor" | "Viewer",
  idempotencyKey: string,
): Promise<
  | {
      readonly kind: "created";
      readonly invitation: components["schemas"]["CreateLibraryInvitationResponse"];
    }
  | { readonly kind: InvitationOutcomeKind | "credential-issued" }
> {
  try {
    const { data, error, response } = await client.POST(
      "/api/v1/libraries/{libraryId}/invitations",
      {
        body: { role },
        params: {
          path: { libraryId },
          header: {
            "Idempotency-Key": idempotencyKey,
            "X-CSRF-Token": "managed-by-auth-provider",
          },
        },
      },
    );
    if (data !== undefined) return { kind: "created", invitation: data };
    if (
      response.status === 409 &&
      error.code === "legivum.libraries.invitation_credential_already_issued"
    ) {
      return { kind: "credential-issued" };
    }
    return { kind: invitationFailure(response.status) };
  } catch {
    return { kind: "error" };
  }
}

export async function revokeLibraryInvitation(
  client: LegivumApiClient,
  libraryId: string,
  invitationId: string,
  expectedRevision: number,
): Promise<"revoked" | InvitationOutcomeKind> {
  try {
    const { response } = await client.POST(
      "/api/v1/libraries/{libraryId}/invitations/{invitationId}/revoke",
      {
        body: { expectedRevision },
        params: {
          path: { libraryId, invitationId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    return response.status === 204
      ? "revoked"
      : invitationFailure(response.status);
  } catch {
    return "error";
  }
}

export async function inspectLibraryInvitation(
  client: LegivumApiClient,
  credential: string,
): Promise<
  | { readonly kind: "ok"; readonly invitation: InvitationInspection }
  | { readonly kind: "invalid" | "rate-limited" | "error" }
> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/invitations/inspect",
      { body: { credential } },
    );
    if (data !== undefined) return { kind: "ok", invitation: data };
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 429) return { kind: "rate-limited" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export async function acceptLibraryInvitation(
  client: LegivumApiClient,
  credential: string,
): Promise<
  | { readonly kind: "accepted"; readonly membership: AcceptedInvitation }
  | { readonly kind: InvitationOutcomeKind }
> {
  try {
    const { data, response } = await client.POST("/api/v1/invitations/accept", {
      body: { credential },
      params: { header: { "X-CSRF-Token": "managed-by-auth-provider" } },
    });
    if (data !== undefined) return { kind: "accepted", membership: data };
    return { kind: invitationFailure(response.status) };
  } catch {
    return { kind: "error" };
  }
}

export async function acceptNewAccountInvitation(
  client: LegivumApiClient,
  credential: string,
  username: string,
  password: string,
): Promise<
  | { readonly kind: "accepted"; readonly account: AcceptedNewAccount }
  | { readonly kind: InvitationOutcomeKind | "username-unavailable" }
> {
  try {
    const { data, error, response } = await client.POST(
      "/api/v1/invitations/accept-new",
      { body: { credential, username, password } },
    );
    if (data !== undefined) return { kind: "accepted", account: data };
    if (
      response.status === 409 &&
      error.code === "legivum.identity.username_unavailable"
    ) {
      return { kind: "username-unavailable" };
    }
    return { kind: invitationFailure(response.status) };
  } catch {
    return { kind: "error" };
  }
}

function invitationFailure(status: number): InvitationOutcomeKind {
  if (status === 400) return "invalid";
  if (status === 401) return "unauthorized";
  if (status === 403) return "forbidden";
  if (status === 404) return "not-found";
  if (status === 409) return "conflict";
  if (status === 429) return "rate-limited";
  return "error";
}

export type ListLibrariesOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly LibraryListItem[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "invalid" }
  | { readonly kind: "unavailable" }
  | { readonly kind: "error" };

export type GetLibraryOutcome =
  | { readonly kind: "ok"; readonly library: LibraryListItem }
  | { readonly kind: "not-found" | "unauthorized" | "unavailable" | "error" };

// One library the caller belongs to, with their role and its active books.
export async function getLibrary(
  client: LegivumApiClient,
  libraryId: string,
): Promise<GetLibraryOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}",
      { params: { path: { libraryId } } },
    );
    if (data !== undefined) return { kind: "ok", library: data };
    if (response.status === 404) return { kind: "not-found" };
    if (response.status === 401) return { kind: "unauthorized" };
    return { kind: "error" };
  } catch (error) {
    return { kind: error instanceof TypeError ? "unavailable" : "error" };
  }
}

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
  } catch (error) {
    return { kind: error instanceof TypeError ? "unavailable" : "error" };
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
      body: { name, description, isVisibleOnProfile: false },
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
  | {
      readonly kind:
        "forbidden" | "not-found" | "invalid" | "unavailable" | "error";
    };

export const bookListSorts = [
  "Newest",
  "Title",
  "Author",
  "Publisher",
  "Year",
  "Series",
] as const;
export type BookListSort = (typeof bookListSorts)[number];

/** Stands where the ID of a category does, for the books that are in none. */
export const WITHOUT_CATEGORY = "none";

export async function listLibraryBooks(
  client: LegivumApiClient,
  libraryId: string,
  state: CopyLifecycleState,
  cursor?: string,
  sort: BookListSort = "Newest",
  categoryId: string | null = null,
): Promise<ListLibraryBooksOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/books",
      {
        params: {
          path: { libraryId },
          query: {
            limit: 50,
            state,
            sort,
            ...(cursor === undefined ? {} : { cursor }),
            ...(categoryId === null
              ? {}
              : categoryId === WITHOUT_CATEGORY
                ? { withoutCategory: true }
                : { category: categoryId }),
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
  } catch (error) {
    return { kind: error instanceof TypeError ? "unavailable" : "error" };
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
  | {
      readonly kind: "ok";
      readonly items: readonly LibraryLocation[];
      readonly isTruncated: boolean;
    }
  | { readonly kind: "unauthorized" | "not-found" | "unavailable" | "error" };

export async function listLibraryLocations(
  client: LegivumApiClient,
  libraryId: string,
): Promise<LocationListOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/locations",
      { params: { path: { libraryId } } },
    );
    if (data !== undefined) {
      return { kind: "ok", items: data.items, isTruncated: data.isTruncated };
    }
    if (response.status === 401) return { kind: "unauthorized" };
    if (response.status === 404) return { kind: "not-found" };
    return { kind: "error" };
  } catch (error) {
    return { kind: error instanceof TypeError ? "unavailable" : "error" };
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
            "Idempotency-Key": createRandomId(),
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
  | { readonly kind: "created"; readonly catalogEntryId: string }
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
    if (data !== undefined)
      return { kind: "created", catalogEntryId: data.catalogEntryId };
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
  | { readonly kind: "created"; readonly catalogEntryId: string }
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
    if (data !== undefined)
      return { kind: "created", catalogEntryId: data.catalogEntryId };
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

/** The names a library gives to its books, and the last part of their address. */
export type LibraryNameKind = "publishers" | "authors";

export type NameOutcomeKind =
  "invalid" | "unauthorized" | "forbidden" | "not-found" | "error";

function nameFailure(status: number): { kind: NameOutcomeKind } {
  if (status === 400) return { kind: "invalid" };
  if (status === 401) return { kind: "unauthorized" };
  if (status === 403) return { kind: "forbidden" };
  if (status === 404) return { kind: "not-found" };
  return { kind: "error" };
}

export async function listLibraryNames(
  client: LegivumApiClient,
  libraryId: string,
  kind: LibraryNameKind,
): Promise<
  | {
      readonly kind: "ok";
      readonly items: readonly { name: string; bookCount: number }[];
    }
  | { readonly kind: NameOutcomeKind }
> {
  try {
    const { data, response } = await client.GET(
      kind === "authors"
        ? "/api/v1/libraries/{libraryId}/authors"
        : "/api/v1/libraries/{libraryId}/publishers",
      { params: { path: { libraryId } } },
    );
    if (data === undefined) return nameFailure(response.status);
    return {
      kind: "ok",
      items: data.items.map((item) => ({
        name: item.name,
        bookCount: Number(item.bookCount),
      })),
    };
  } catch {
    return { kind: "error" };
  }
}

export async function renameLibraryNames(
  client: LegivumApiClient,
  libraryId: string,
  kind: LibraryNameKind,
  names: readonly string[],
  newName: string,
): Promise<
  | { readonly kind: "ok"; readonly changedBooks: number }
  | { readonly kind: NameOutcomeKind }
> {
  try {
    const { data, response } = await client.POST(
      kind === "authors"
        ? "/api/v1/libraries/{libraryId}/authors/rename"
        : "/api/v1/libraries/{libraryId}/publishers/rename",
      {
        body: { names: [...names], newName },
        params: {
          path: { libraryId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    return data === undefined
      ? nameFailure(response.status)
      : { kind: "ok", changedBooks: Number(data.changedBooks) };
  } catch {
    return { kind: "error" };
  }
}
