import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";
import type { BookSide } from "../photo/corners";

const coverPath =
  "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/cover";
const paths = {
  front: coverPath,
  spine: `${coverPath}/spine`,
} as const;

export type BookCoverMetadata = components["schemas"]["BookCoverResponse"];
export type BookCoverFailure =
  | "unauthorized"
  | "forbidden"
  | "not-found"
  | "conflict"
  | "too-large"
  | "invalid"
  | "busy"
  | "unavailable";

function failure(status: number): BookCoverFailure {
  if (status === 401) return "unauthorized";
  if (status === 403) return "forbidden";
  if (status === 404) return "not-found";
  if (status === 409) return "conflict";
  if (status === 413) return "too-large";
  if (status === 415 || status === 422 || status === 400) return "invalid";
  if (status === 429 || status === 503) return "busy";
  return "unavailable";
}

export async function getBookCover(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  signal?: AbortSignal,
): Promise<
  { kind: "ok"; metadata: BookCoverMetadata } | { kind: BookCoverFailure }
> {
  try {
    const { data, response } = await client.GET(coverPath, {
      params: { path: { libraryId, catalogEntryId } },
      ...(signal === undefined ? {} : { signal }),
    });
    return data === undefined
      ? { kind: failure(response.status) }
      : { kind: "ok", metadata: data };
  } catch {
    return { kind: "unavailable" };
  }
}

export async function getBookCoverBytes(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  side: BookSide,
  signal: AbortSignal,
): Promise<{ kind: "ok"; blob: Blob } | { kind: BookCoverFailure }> {
  try {
    const { data, response } = await client.GET(`${paths[side]}/content`, {
      params: { path: { libraryId, catalogEntryId } },
      parseAs: "blob",
      signal,
    });
    if (data === undefined) return { kind: failure(response.status) };
    if (
      response.headers.get("Content-Type")?.split(";", 1)[0]?.trim() !==
        "image/jpeg" ||
      data.size < 1 ||
      data.size > 1_048_576
    ) {
      return { kind: "invalid" };
    }
    return { kind: "ok", blob: data };
  } catch {
    return { kind: "unavailable" };
  }
}

export async function putBookCover(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  side: BookSide,
  revision: number | string,
  file: File,
  operationId: string,
  signal?: AbortSignal,
): Promise<"ok" | BookCoverFailure> {
  if (
    !["image/jpeg", "image/png"].includes(file.type) ||
    file.size < 1 ||
    file.size > 8_388_608
  ) {
    return "invalid";
  }
  try {
    const { data, response } = await client.PUT(paths[side], {
      params: {
        path: { libraryId, catalogEntryId },
        query: { expectedRevision: revision },
        header: {
          "Idempotency-Key": operationId,
          "X-CSRF-Token": "managed-by-auth-provider",
        },
      },
      headers: { "Content-Type": file.type },
      body: file as unknown as string,
      bodySerializer: () => file,
      ...(signal === undefined ? {} : { signal }),
    });
    return data === undefined ? failure(response.status) : "ok";
  } catch {
    return "unavailable";
  }
}

export async function deleteBookCover(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  side: BookSide,
  revision: number | string,
  operationId: string,
  signal?: AbortSignal,
): Promise<"ok" | BookCoverFailure> {
  try {
    const { data, response } = await client.DELETE(paths[side], {
      ...(signal === undefined ? {} : { signal }),
      params: {
        path: { libraryId, catalogEntryId },
        query: { expectedRevision: revision },
        header: {
          "Idempotency-Key": operationId,
          "X-CSRF-Token": "managed-by-auth-provider",
        },
      },
    });
    return data === undefined ? failure(response.status) : "ok";
  } catch {
    return "unavailable";
  }
}

// Chooses a generated design ("style:colour"), or null for the automatic one.
export async function setBookCoverDesign(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  revision: number | string,
  design: string | null,
  operationId: string,
  signal?: AbortSignal,
): Promise<"ok" | BookCoverFailure> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}/cover/design",
      {
        ...(signal === undefined ? {} : { signal }),
        params: {
          path: { libraryId, catalogEntryId },
          query: { expectedRevision: revision },
          header: {
            "Idempotency-Key": operationId,
            "X-CSRF-Token": "managed-by-auth-provider",
          },
        },
        body: { design },
      },
    );
    return data === undefined ? failure(response.status) : "ok";
  } catch {
    return "unavailable";
  }
}

/** The photograph of a book's front, or `null` when there is none to show. */
export async function readCoverPhoto(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  signal: AbortSignal,
): Promise<Blob | null> {
  const content = await getBookCoverBytes(
    client,
    libraryId,
    catalogEntryId,
    "front",
    signal,
  );
  return content.kind === "ok" ? content.blob : null;
}
