import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type ReadingNote = components["schemas"]["ReadingNoteResponse"];
export type ReadingNoteListItem =
  components["schemas"]["ReadingNoteListItemResponse"];

export type NoteContent = Readonly<{
  quote: string | null;
  text: string | null;
  page: number | null;
}>;

export type NoteFailure =
  "invalid" | "conflict" | "limit" | "not-found" | "error";

export const NOTE_LIMITS = { quote: 5_000, text: 10_000, page: 100_000 };

const csrf = { "X-CSRF-Token": "managed-by-auth-provider" } as const;

/** Notes on one book by page, or `null` when they could not be read. */
export async function listBookNotes(
  client: LegivumApiClient,
  workId: string,
): Promise<readonly ReadingNote[] | null> {
  try {
    const { data } = await client.GET("/api/v1/works/{workId}/reading-notes", {
      params: { path: { workId } },
    });
    return data?.items ?? null;
  } catch {
    return null;
  }
}

export async function listReadingNotes(
  client: LegivumApiClient,
  query: string,
  cursor?: string,
): Promise<Readonly<{
  items: readonly ReadingNoteListItem[];
  nextCursor: string | null;
}> | null> {
  try {
    const { data } = await client.GET("/api/v1/reading-notes", {
      params: {
        query: {
          limit: 20,
          ...(query === "" ? {} : { query }),
          ...(cursor === undefined ? {} : { cursor }),
        },
      },
    });
    return data ?? null;
  } catch {
    return null;
  }
}

/**
 * Writes a new note under the caller's ID, or changes the one it was read
 * from. When the answer to a new note was lost, the next try finds it there
 * and changes it instead of writing a second one.
 */
export async function saveReadingNote(
  client: LegivumApiClient,
  noteId: string,
  workId: string,
  content: NoteContent,
  known: ReadingNote | null,
): Promise<"ok" | NoteFailure> {
  const outcome = await put(
    client,
    noteId,
    workId,
    content,
    known?.revision ?? null,
  );
  if (outcome !== "conflict" || known !== null) return outcome;
  const written = (await listBookNotes(client, workId))?.find(
    ({ id }) => id === noteId,
  );
  return written === undefined
    ? outcome
    : put(client, noteId, workId, content, written.revision);
}

async function put(
  client: LegivumApiClient,
  noteId: string,
  workId: string,
  content: NoteContent,
  expectedRevision: ReadingNote["revision"] | null,
): Promise<"ok" | NoteFailure> {
  try {
    const { error, response } = await client.PUT(
      "/api/v1/reading-notes/{noteId}",
      {
        body: { workId, ...content, expectedRevision },
        params: { path: { noteId }, header: csrf },
      },
    );
    if (response.ok) return "ok";
    if (response.status === 409)
      return error?.code === "legivum.reading.note_limit_reached"
        ? "limit"
        : "conflict";
    if (response.status === 404) return "not-found";
    return response.status === 400 ? "invalid" : "error";
  } catch {
    return "error";
  }
}

export async function removeReadingNote(
  client: LegivumApiClient,
  note: ReadingNote,
): Promise<"ok" | "conflict" | "error"> {
  try {
    const { response } = await client.DELETE("/api/v1/reading-notes/{noteId}", {
      params: {
        path: { noteId: note.id },
        query: { expectedRevision: note.revision },
        header: csrf,
      },
    });
    if (response.ok) return "ok";
    return response.status === 409 ? "conflict" : "error";
  } catch {
    return "error";
  }
}
