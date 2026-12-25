import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type ToReadList = components["schemas"]["ToReadListResponse"];
export type ToReadEntry = components["schemas"]["ToReadEntryResponse"];
export type ToReadMatch = components["schemas"]["ToReadMatchResponse"];
export type ToReadWorks = components["schemas"]["ToReadWorksResponse"];
export type ToReadWork = components["schemas"]["ToReadWorkResponse"];
export type AddToReadEntry = components["schemas"]["AddToReadEntryRequest"];
type ToReadChange = components["schemas"]["ToReadChangeResponse"];

export type ToReadFailureKind =
  | "unauthorized"
  | "invalid"
  | "not-found"
  | "conflict"
  | "already-listed"
  | "full"
  | "error";

export type ToReadChangeOutcome =
  | {
      readonly kind: "ok";
      readonly entry: ToReadEntry;
      readonly listRevision: number | string;
      /** False when the book was on the list before. */
      readonly added: boolean;
    }
  | { readonly kind: ToReadFailureKind };

const csrf = { "X-CSRF-Token": "managed-by-auth-provider" } as const;

export async function getToReadList(
  client: LegivumApiClient,
): Promise<ToReadList | null> {
  try {
    const { data } = await client.GET("/api/v1/to-read");
    return data ?? null;
  } catch {
    return null;
  }
}

export async function getToReadWorks(
  client: LegivumApiClient,
): Promise<ToReadWorks | null> {
  try {
    const { data } = await client.GET("/api/v1/to-read/works");
    return data ?? null;
  } catch {
    return null;
  }
}

export function addToReadEntry(
  client: LegivumApiClient,
  // The same key sends the same addition again without adding it twice.
  requestId: string,
  body: Partial<AddToReadEntry>,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.POST("/api/v1/to-read/entries", {
      body: {
        targetKind: null,
        targetId: null,
        title: null,
        author: null,
        note: null,
        ...body,
      },
      params: { header: { ...csrf, "Idempotency-Key": requestId } },
    }),
  );
}

export function changeToReadNote(
  client: LegivumApiClient,
  entry: ToReadEntry,
  note: string,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.PUT("/api/v1/to-read/entries/{entryId}/note", {
      body: { expectedRevision: entry.revision, note },
      params: { path: { entryId: entry.id }, header: csrf },
    }),
  );
}

export function moveToReadEntry(
  client: LegivumApiClient,
  entryId: string,
  expectedListRevision: number | string,
  afterEntryId: string | null,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.PUT("/api/v1/to-read/entries/{entryId}/position", {
      body: { expectedListRevision, afterEntryId },
      params: { path: { entryId }, header: csrf },
    }),
  );
}

export function connectToReadEntry(
  client: LegivumApiClient,
  entry: ToReadEntry,
  match: ToReadMatch,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.PUT("/api/v1/to-read/entries/{entryId}/book", {
      body: {
        expectedRevision: entry.revision,
        targetKind: "LibraryCatalogEntry",
        targetId: match.catalogEntryId,
      },
      params: { path: { entryId: entry.id }, header: csrf },
    }),
  );
}

export function declineToReadMatch(
  client: LegivumApiClient,
  entry: ToReadEntry,
  match: ToReadMatch,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.POST("/api/v1/to-read/entries/{entryId}/decline-match", {
      body: { workId: match.workId },
      params: { path: { entryId: entry.id }, header: csrf },
    }),
  );
}

export function removeToReadEntry(
  client: LegivumApiClient,
  entryId: string,
  expectedRevision: number | string,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.POST("/api/v1/to-read/entries/{entryId}/remove", {
      body: { expectedRevision },
      params: { path: { entryId }, header: csrf },
    }),
  );
}

export function restoreToReadEntry(
  client: LegivumApiClient,
  entryId: string,
): Promise<ToReadChangeOutcome> {
  return change(() =>
    client.POST("/api/v1/to-read/entries/{entryId}/restore", {
      params: { path: { entryId }, header: csrf },
    }),
  );
}

async function change(
  send: () => Promise<{
    data?: ToReadChange;
    error?: unknown;
    response: Response;
  }>,
): Promise<ToReadChangeOutcome> {
  try {
    const { data, error, response } = await send();
    if (data !== undefined) {
      return {
        kind: "ok",
        entry: data.entry,
        listRevision: data.listRevision,
        added: response.status === 201,
      };
    }
    return { kind: failureKind(response.status, error) };
  } catch {
    return { kind: "error" };
  }
}

function failureKind(status: number, problem: unknown): ToReadFailureKind {
  if (status === 400) return "invalid";
  if (status === 401) return "unauthorized";
  if (status === 404) return "not-found";
  if (status !== 409) return "error";
  const code =
    typeof problem === "object" && problem !== null && "code" in problem
      ? problem.code
      : null;
  if (code === "legivum.planning.already_listed") return "already-listed";
  if (code === "legivum.planning.list_full") return "full";
  return "conflict";
}
