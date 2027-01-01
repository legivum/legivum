import type { Call } from "../http";
import type { Schemas, StoredReading, StoredSession } from "../localData";
import type { LocalChange } from "../localStore";
import type { Operation } from "../operationKinds";

type Body = Readonly<Record<string, unknown>>;

/** What a change did to the phone's own records. */
export interface Done {
  readonly call: Pick<Call, "path">;
  readonly body: Body;
  readonly before: readonly LocalChange[];
  readonly after: readonly LocalChange[];
}

export interface Outgoing {
  readonly method: "POST" | "PUT" | "DELETE";
  readonly path: string;
  readonly body: Body | null;
  readonly about: readonly string[];
}

interface Covered {
  readonly operation: Operation;
  readonly method: "POST" | "PUT" | "DELETE";
  readonly path: string;
  /** What the server is told: also what the phone decided meanwhile. */
  readonly outgoing: (done: Done, id: string) => Outgoing;
}

interface Recorded {
  readonly reading: StoredReading;
  readonly session: StoredSession;
}

/** What became of the one reading or session among the changed records. */
export function recordIn<K extends keyof Recorded>(
  changes: readonly LocalChange[],
  collection: K,
): Recorded[K] | undefined {
  const body = changes.find((change) => change.collection === collection)?.body;
  return body === null || body === undefined
    ? undefined
    : (JSON.parse(body) as Recorded[K]);
}

export const aboutReading = (id: string) => `reading ${id}`;
export const aboutSession = (id: string) => `session ${id}`;

const ATTEMPT = "/reading-attempts/:attempt";
const SESSION = "/reading-sessions/:session";

const attemptChange = (
  operation: Operation,
  path: string,
  more: (done: Done) => Body = () => ({}),
  method: "POST" | "PUT" = "POST",
): Covered => ({
  operation,
  method,
  path: `${ATTEMPT}/${path}`,
  outgoing: (done) => ({
    method,
    path: `/reading-attempts/${done.call.path.attempt ?? ""}/${path}`,
    body: { ...done.body, ...more(done) },
    about: aboutOf(done),
  }),
});

const sessionChange = (
  operation: Operation,
  path: string,
  more: (session: StoredSession | undefined) => Body = () => ({}),
  method: "POST" | "PUT" = "POST",
): Covered => ({
  operation,
  method,
  path: `${SESSION}${path}`,
  outgoing: (done) => ({
    method,
    path: `/reading-sessions/${done.call.path.session ?? ""}${path}`,
    body: { ...done.body, ...more(recordIn(done.after, "session")) },
    about: aboutOf(done),
  }),
});

/** A session also waits for the reading it belongs to. */
function aboutOf({ after, before }: Done): string[] {
  const about = new Set<string>();
  for (const { collection, id } of after) {
    if (collection === "reading") about.add(aboutReading(id));
    if (collection === "session") about.add(aboutSession(id));
  }
  for (const changes of [after, before]) {
    const readingId = recordIn(changes, "session")?.readingId;
    if (readingId != null) about.add(aboutReading(readingId));
  }
  return [...about];
}

const newAttempt = ({ before, after }: Done) => {
  const reading = recordIn(after, "reading");
  const known = new Set(
    recordIn(before, "reading")?.attempts.map(({ id }) => id),
  );
  return {
    reading,
    attempt: reading?.attempts.find(({ id }) => !known.has(id)),
  };
};

/** The changes the phone carries out itself and sends when it can. */
export const coveredChanges: readonly Covered[] = [
  {
    operation: "startReading",
    method: "POST",
    path: "/readings",
    outgoing: (done) => {
      const { reading, attempt } = newAttempt(done);
      return {
        method: "POST",
        path: "/readings",
        // The day it was started, not the day it is sent.
        body: {
          ...done.body,
          startedOn: attempt?.startedOn ?? null,
          readingId: reading?.id,
          attemptId: attempt?.id,
        },
        about: aboutOf(done),
      };
    },
  },
  attemptChange(
    "changeReadingStatus",
    "status",
    (done) => {
      const attemptId = done.call.path.attempt;
      const attempt = recordIn(done.after, "reading")?.attempts.find(
        ({ id }) => id === attemptId,
      );
      return { finishedOn: attempt?.finishedOn ?? null };
    },
    "PUT",
  ),
  attemptChange("correctReadingHistory", "history"),
  attemptChange("reopenReadingAttempt", "reopen"),
  attemptChange("trashReadingAttempt", "trash"),
  attemptChange("restoreReadingAttempt", "restore"),
  {
    operation: "applySyncReadingProgress",
    method: "PUT",
    path: "/sync/operations/:operation/reading-progress",
    outgoing: (done, id) => {
      const attempts = recordIn(done.after, "reading")?.attempts;
      const progress = attempts
        ?.find((attempt) => attempt.id === done.body.readingAttemptId)
        ?.progress.at(-1);
      return {
        method: "PUT",
        // The number that makes repeating it harmless.
        path: `/sync/operations/${done.call.path.operation ?? id}/reading-progress`,
        body: {
          ...done.body,
          observedAt: progress?.occurredAt ?? done.body.observedAt ?? null,
        },
        about: aboutOf(done),
      };
    },
  },
  {
    operation: "startReadingSession",
    method: "POST",
    path: "/reading-sessions",
    outgoing: (done) => {
      const session = recordIn(done.after, "session");
      return {
        method: "POST",
        path: "/reading-sessions",
        body: {
          ...done.body,
          sessionId: session?.id,
          startedAt: session?.startedAt,
        },
        about: aboutOf(done),
      };
    },
  },
  {
    operation: "recordReadingSession",
    method: "POST",
    path: "/reading-sessions/completed",
    outgoing: (done) => ({
      method: "POST",
      path: "/reading-sessions/completed",
      body: done.body,
      about: aboutOf(done),
    }),
  },
  sessionChange("stopReadingSession", "/stop", (session) => ({
    endedAt: session?.endedAt,
  })),
  sessionChange("correctReadingSession", "", undefined, "PUT"),
  sessionChange("trashReadingSession", "/trash"),
  sessionChange("restoreReadingSession", "/restore"),
];

/** The questions the phone can answer when the server does not. */
export const coveredQuestions = [
  { operation: "listReadings", path: "/readings" },
  { operation: "getReading", path: "/readings/:reading" },
  { operation: "listReadingSessions", path: "/reading-sessions" },
] as const satisfies readonly {
  readonly operation: Operation;
  readonly path: string;
}[];

/** One finished session in the place of a timer and its end. */
export const asFinishedSession = (
  session: StoredSession,
): Schemas["RecordReadingSessionRequest"] => ({
  sessionId: session.id,
  readingId: session.readingId,
  startedAt: session.startedAt,
  endedAt: session.endedAt ?? session.startedAt,
  timeZoneId: session.timeZoneId,
  utcOffsetMinutes: session.utcOffsetMinutes,
  note: session.note,
  timesKnown: session.timesKnown,
});
