import type { ReadingProgressUnit } from "../../../offline/localDataStore";
import { createUuidV7 } from "../../../offline/uuidV7";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type ReadingListItem = components["schemas"]["ReadingListItemResponse"];
export type ReadingDetail = components["schemas"]["ReadingDetailResponse"];
export type ReadingAttempt = components["schemas"]["ReadingAttemptResponse"];
export type StartReadingRequest = components["schemas"]["StartReadingRequest"];
export type ReadingStatus = ReadingAttempt["status"];
export type ReadingState = components["schemas"]["ReadingStateResponse"];
export type ReadingSession = components["schemas"]["ReadingSessionResponse"];
export type Rating = components["schemas"]["WorkRatingResponse"];
export type ProgressUnit =
  components["schemas"]["ReadingProgressResponse"]["unit"];

interface ReadFailure {
  readonly kind: "unauthorized" | "not-found" | "invalid" | "error";
}
interface MutationFailure {
  readonly kind:
    "invalid" | "unauthorized" | "not-found" | "conflict" | "error";
}

export type ListReadingsOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly ReadingListItem[];
      readonly nextCursor: string | null;
    }
  | ReadFailure;

export async function listReadings(
  client: LegivumApiClient,
  cursor?: string,
): Promise<ListReadingsOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/readings", {
      params: {
        query: { limit: 20, ...(cursor === undefined ? {} : { cursor }) },
      },
    });
    if (data !== undefined) {
      return { kind: "ok", items: data.items, nextCursor: data.nextCursor };
    }
    return readFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

/** The reading of a book on the shelf, if it is among the latest ones. */
export async function findReadingOfCopy(
  client: LegivumApiClient,
  copyId: string,
): Promise<string | null> {
  const outcome = await listReadings(client);
  if (outcome.kind !== "ok") return null;
  return outcome.items.find(({ book }) => book?.copyId === copyId)?.id ?? null;
}

export type GetReadingStatesOutcome =
  | { readonly kind: "ok"; readonly items: readonly ReadingState[] }
  | { readonly kind: "unauthorized" | "invalid" | "error" };

export async function getReadingStates(
  client: LegivumApiClient,
  workIds: readonly string[],
): Promise<GetReadingStatesOutcome> {
  if (workIds.length === 0) return { kind: "ok", items: [] };
  try {
    const { data, response } = await client.GET("/api/v1/reading-states", {
      params: { query: { workIds: workIds.join(",") } },
    });
    if (data !== undefined) return { kind: "ok", items: data.items };
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type RatingMutationOutcome =
  { readonly kind: "ok"; readonly rating: Rating | null } | MutationFailure;

export async function setWorkRating(
  client: LegivumApiClient,
  workId: string,
  stars: number,
  /** The rating this one replaces. */
  current: Rating | null,
): Promise<RatingMutationOutcome> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/work-ratings/{workId}",
      {
        body: { stars, expectedRevision: current?.revision ?? null },
        params: {
          path: { workId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", rating: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export async function removeWorkRating(
  client: LegivumApiClient,
  workId: string,
  current: Rating,
): Promise<RatingMutationOutcome> {
  try {
    const { response } = await client.DELETE("/api/v1/work-ratings/{workId}", {
      params: {
        path: { workId },
        query: { expectedRevision: current.revision },
        header: { "X-CSRF-Token": "managed-by-auth-provider" },
      },
    });
    if (response.ok) return { kind: "ok", rating: null };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export type GetReadingOutcome =
  { readonly kind: "ok"; readonly reading: ReadingDetail } | ReadFailure;

export async function getReading(
  client: LegivumApiClient,
  readingId: string,
): Promise<GetReadingOutcome> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/readings/{readingId}",
      { params: { path: { readingId } } },
    );
    if (data !== undefined) return { kind: "ok", reading: data };
    return readFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export type StartReadingOutcome =
  | { readonly kind: "created"; readonly reading: ReadingDetail }
  | MutationFailure;

export async function startReading(
  client: LegivumApiClient,
  body: StartReadingRequest,
): Promise<StartReadingOutcome> {
  try {
    const { data, response } = await client.POST("/api/v1/readings", {
      body,
      params: { header: { "X-CSRF-Token": "managed-by-auth-provider" } },
    });
    if (data !== undefined) return { kind: "created", reading: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export type AttemptMutationOutcome =
  { readonly kind: "ok"; readonly attempt: ReadingAttempt } | MutationFailure;

export async function appendReadingProgress(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
  unit: ProgressUnit,
  value: number,
  occurredAt: string | null = null,
): Promise<AttemptMutationOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/reading-attempts/{attemptId}/progress",
      {
        body: { expectedRevision, unit, value, occurredAt },
        params: {
          path: { attemptId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", attempt: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export async function changeReadingStatus(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
  status: ReadingStatus,
): Promise<AttemptMutationOutcome> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/reading-attempts/{attemptId}/status",
      {
        body: { expectedRevision, status, finishedOn: null },
        params: {
          path: { attemptId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", attempt: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

/** The day a reading ended, only its year, or neither when nobody remembers. */
export type ReadingFinish = Readonly<{
  finishedOn: string | null;
  finishedYear: number | null;
}>;

export async function correctReadingHistory(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
  status: "Completed" | "Abandoned",
  startedOn: string | null,
  finish: ReadingFinish,
): Promise<AttemptMutationOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/reading-attempts/{attemptId}/history",
      {
        body: { expectedRevision, status, startedOn, ...finish },
        params: {
          path: { attemptId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", attempt: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export async function reopenReadingAttempt(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
): Promise<AttemptMutationOutcome> {
  return mutateAttempt(client, attemptId, expectedRevision, "reopen");
}

export async function trashReadingAttempt(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
): Promise<AttemptMutationOutcome> {
  return mutateAttempt(client, attemptId, expectedRevision, "trash");
}

export async function restoreReadingAttempt(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
): Promise<AttemptMutationOutcome> {
  return mutateAttempt(client, attemptId, expectedRevision, "restore");
}

async function mutateAttempt(
  client: LegivumApiClient,
  attemptId: string,
  expectedRevision: number | string,
  action: "reopen" | "trash" | "restore",
): Promise<AttemptMutationOutcome> {
  try {
    const path = `/api/v1/reading-attempts/{attemptId}/${action}` as const;
    const { data, response } = await client.POST(path, {
      body: { expectedRevision },
      params: {
        path: { attemptId },
        header: { "X-CSRF-Token": "managed-by-auth-provider" },
      },
    });
    if (data !== undefined) return { kind: "ok", attempt: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

/**
 * Notes how far somebody is. The request has a number, so that repeating it
 * after a lost answer writes nothing twice.
 */
export async function saveReadingProgress(
  client: LegivumApiClient,
  progress: Readonly<{
    readingAttemptId: string;
    expectedRevision: number | string;
    unit: ReadingProgressUnit;
    value: number;
    observedAt: string | null;
  }>,
): Promise<"saved" | "overtaken" | "not-saved"> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/sync/operations/{operationId}/reading-progress",
      {
        body: progress,
        params: {
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
          path: { operationId: createUuidV7() },
        },
      },
    );
    if (data !== undefined) return "saved";
    return response.status === 409 ? "overtaken" : "not-saved";
  } catch {
    return "not-saved";
  }
}

export type ListReadingSessionsOutcome =
  | {
      readonly kind: "ok";
      readonly active: ReadingSession | null;
      readonly items: readonly ReadingSession[];
      readonly nextCursor: string | null;
    }
  | ReadFailure;

export async function listReadingSessions(
  client: LegivumApiClient,
  readingId: string,
  {
    limit,
    cursor,
    trashed = false,
  }: Readonly<{
    limit: number;
    cursor?: string | undefined;
    trashed?: boolean | undefined;
  }>,
): Promise<ListReadingSessionsOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/reading-sessions", {
      params: {
        query: {
          readingId,
          limit,
          trashed,
          ...(cursor === undefined ? {} : { cursor }),
        },
      },
    });
    if (data !== undefined) {
      return {
        kind: "ok",
        active: data.active,
        items: data.items,
        nextCursor: data.nextCursor,
      };
    }
    return readFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export type ReadingSessionMutationOutcome =
  { readonly kind: "ok"; readonly session: ReadingSession } | MutationFailure;

export async function startReadingSession(
  client: LegivumApiClient,
  readingId: string,
  timeZoneId: string,
  utcOffsetMinutes: number,
  note: string | null,
): Promise<ReadingSessionMutationOutcome> {
  try {
    const { data, response } = await client.POST("/api/v1/reading-sessions", {
      body: { readingId, timeZoneId, utcOffsetMinutes, note },
      params: { header: { "X-CSRF-Token": "managed-by-auth-provider" } },
    });
    if (data !== undefined) return { kind: "ok", session: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export async function stopReadingSession(
  client: LegivumApiClient,
  sessionId: string,
  expectedRevision: number | string,
  note: string | null,
): Promise<ReadingSessionMutationOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/reading-sessions/{sessionId}/stop",
      {
        body: { expectedRevision, note },
        params: {
          path: { sessionId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", session: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export interface ReadingSessionEntry {
  readonly readingId: string | null;
  readonly startedAt: string;
  readonly endedAt: string;
  readonly timeZoneId: string;
  readonly utcOffsetMinutes: number;
  readonly note: string | null;
  readonly timesKnown: boolean;
}

export async function recordReadingSession(
  client: LegivumApiClient,
  sessionId: string,
  entry: ReadingSessionEntry,
): Promise<ReadingSessionMutationOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/reading-sessions/completed",
      {
        body: { sessionId, ...entry },
        params: { header: { "X-CSRF-Token": "managed-by-auth-provider" } },
      },
    );
    if (data === undefined) return mutationFailure(response.status);
    // An earlier attempt whose answer was lost had already saved the session,
    // perhaps before the reader changed the form: save what it says now.
    return response.status === 200
      ? await correctReadingSession(client, sessionId, data.revision, entry)
      : { kind: "ok", session: data };
  } catch {
    return { kind: "error" };
  }
}

export async function correctReadingSession(
  client: LegivumApiClient,
  sessionId: string,
  expectedRevision: number | string,
  entry: ReadingSessionEntry,
): Promise<ReadingSessionMutationOutcome> {
  try {
    const { data, response } = await client.PUT(
      "/api/v1/reading-sessions/{sessionId}",
      {
        body: { expectedRevision, ...entry },
        params: {
          path: { sessionId },
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
        },
      },
    );
    if (data !== undefined) return { kind: "ok", session: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

export async function moveReadingSession(
  client: LegivumApiClient,
  sessionId: string,
  expectedRevision: number | string,
  action: "trash" | "restore",
): Promise<ReadingSessionMutationOutcome> {
  try {
    const path = `/api/v1/reading-sessions/{sessionId}/${action}` as const;
    const { data, response } = await client.POST(path, {
      body: { expectedRevision },
      params: {
        path: { sessionId },
        header: { "X-CSRF-Token": "managed-by-auth-provider" },
      },
    });
    if (data !== undefined) return { kind: "ok", session: data };
    return mutationFailure(response.status);
  } catch {
    return { kind: "error" };
  }
}

function readFailure(status: number): ReadFailure {
  if (status === 400) return { kind: "invalid" };
  if (status === 401) return { kind: "unauthorized" };
  if (status === 404) return { kind: "not-found" };
  return { kind: "error" };
}

function mutationFailure(status: number): MutationFailure {
  if (status === 400) return { kind: "invalid" };
  if (status === 401) return { kind: "unauthorized" };
  if (status === 404) return { kind: "not-found" };
  if (status === 409) return { kind: "conflict" };
  return { kind: "error" };
}
