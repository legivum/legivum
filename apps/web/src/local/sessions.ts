import {
  bodyOf,
  json,
  limitOf,
  pageOf,
  problem,
  type Call,
  type Route,
} from "./http";
import type { LocalData, Schemas, StoredSession } from "./localData";
import {
  InvalidRequest,
  isId,
  optionalPlainText,
  requiredId,
  requiredMoment,
  timeZoneAt,
} from "./rules";

const MAXIMUM_NOTE = 2000;

const missing = () => problem(404, "reading.not_found");
const changedMeanwhile = () => problem(409, "reading.revision_conflict");
const wrongState = () => problem(409, "reading.session_conflict");

/** The times of a session are known unless the request says otherwise. */
const isNotDenied = (value: unknown) => value !== false;

/** What a phone may say itself about a timer it started without a connection. */
const givenId = (value: unknown) =>
  value === null || value === undefined ? undefined : requiredId(value);
const givenMoment = (value: unknown) =>
  value === null || value === undefined ? undefined : requiredMoment(value);

export function sessionRoutes(data: LocalData): readonly Route[] {
  const running = () =>
    data.all("session").find(({ endedAt }) => endedAt === null);

  const answerOf = (
    session: StoredSession,
    overlapsAnother: boolean | null = null,
  ): Schemas["ReadingSessionResponse"] => ({
    id: session.id,
    readingId: session.readingId,
    readingTitle:
      session.readingId === null ? null : data.readingTitle(session.readingId),
    startedAt: session.startedAt,
    endedAt: session.endedAt,
    durationSeconds:
      session.endedAt === null
        ? null
        : Math.trunc(
            (Date.parse(session.endedAt) - Date.parse(session.startedAt)) /
              1000,
          ),
    timeZoneId: session.timeZoneId,
    utcOffsetMinutes: session.utcOffsetMinutes,
    note: session.note,
    source: session.source,
    revision: session.revision,
    timesKnown: session.timesKnown,
    overlapsAnother,
  });

  // A running timer ends in the future as far as overlaps are concerned.
  // Without clock times there is nothing to compare.
  const overlaps = (session: StoredSession) =>
    session.timesKnown &&
    session.endedAt !== null &&
    session.startedAt < session.endedAt &&
    data
      .all("session")
      .some(
        (other) =>
          other.id !== session.id &&
          other.trashedAt === null &&
          other.timesKnown &&
          other.startedAt < (session.endedAt ?? "") &&
          (other.endedAt === null || other.endedAt > session.startedAt),
      );

  const keep = async (session: StoredSession, status = 200) => {
    await data.save([data.put("session", session)]);
    return json(answerOf(session, overlaps(session)), status);
  };

  /** `undefined` when the reading does not exist. */
  const readingOf = (value: unknown): string | null | undefined => {
    if (value === null || value === undefined) return null;
    const id = requiredId(value);
    return data.get("reading", id) === undefined ? undefined : id;
  };

  /** Planned reading is no session, so neither end may lie in the future. */
  const interval = (startedAt: string, endedAt: string) => {
    if (endedAt < startedAt || endedAt > data.time())
      throw new InvalidRequest();
    return { startedAt, endedAt };
  };

  const list = (call: Call) => {
    const invalid = "reading.invalid_request";
    const limit = limitOf(call, 20, 50, invalid);
    const readingId = call.query.get("readingId");
    const trashed = call.query.get("trashed") === "true";
    if (readingId !== null && !isId(readingId)) throw new InvalidRequest();
    if (readingId !== null && readingOf(readingId) === undefined)
      return missing();
    const page = pageOf({
      call,
      limit,
      invalidCursor: invalid,
      descending: true,
      keyOf: ({ startedAt, id }) => [startedAt, id],
      items: data
        .all("session")
        .filter(
          (session) =>
            session.endedAt !== null &&
            (session.trashedAt !== null) === trashed &&
            (readingId === null || session.readingId === readingId),
        ),
    });
    const active = running();
    return json({
      active: active === undefined ? null : answerOf(active),
      items: page.items.map((session) => answerOf(session)),
      nextCursor: page.nextCursor,
    } satisfies Schemas["ReadingSessionListResponse"]);
  };

  const start = async (call: Call) => {
    const body = await bodyOf<Schemas["StartReadingSessionRequest"]>(call);
    const readingId = readingOf(body.readingId);
    if (readingId === undefined) return missing();
    const given = givenId(body.sessionId);
    const known = data.get("session", given) ?? running();
    if (known !== undefined) return json(answerOf(known));
    const time = data.time();
    const { startedAt } = interval(givenMoment(body.startedAt) ?? time, time);
    const session: StoredSession = {
      id: given ?? data.newId(),
      readingId,
      startedAt,
      endedAt: null,
      ...timeZoneAt(startedAt, body.timeZoneId, body.utcOffsetMinutes),
      note: optionalPlainText(body.note, MAXIMUM_NOTE),
      source: "Web",
      timesKnown: true,
      trashedAt: null,
      revision: 1,
      createdAt: time,
      updatedAt: time,
    };
    await data.save([data.put("session", session)]);
    return json(answerOf(session), 201);
  };

  const record = async (call: Call) => {
    const body = await bodyOf<Schemas["RecordReadingSessionRequest"]>(call);
    const readingId = readingOf(body.readingId);
    if (readingId === undefined) return missing();
    const id = requiredId(body.sessionId);
    const known = data.get("session", id);
    if (known !== undefined) return json(answerOf(known));
    const times = interval(
      requiredMoment(body.startedAt),
      requiredMoment(body.endedAt),
    );
    const time = data.time();
    return keep(
      {
        id,
        readingId,
        ...times,
        ...timeZoneAt(times.startedAt, body.timeZoneId, body.utcOffsetMinutes),
        note: optionalPlainText(body.note, MAXIMUM_NOTE),
        source: "Manual",
        timesKnown: isNotDenied(body.timesKnown),
        trashedAt: null,
        revision: 1,
        createdAt: time,
        updatedAt: time,
      },
      201,
    );
  };

  const change = async (
    call: Call,
    expectedRevision: unknown,
    next: (
      session: StoredSession,
      time: string,
    ) => Partial<StoredSession> | "wrong-state",
  ) => {
    const session = data.get("session", call.path.session);
    if (session === undefined) return missing();
    if (session.revision !== Number(expectedRevision))
      return changedMeanwhile();
    const time = data.time(session.updatedAt);
    const changes = next(session, time);
    return changes === "wrong-state"
      ? wrongState()
      : keep({
          ...session,
          ...changes,
          revision: session.revision + 1,
          updatedAt: time,
        });
  };

  const stop = async (call: Call) => {
    const body = await bodyOf<Schemas["StopReadingSessionRequest"]>(call);
    return change(call, body.expectedRevision, (session, time) =>
      session.endedAt !== null
        ? "wrong-state"
        : {
            // A clock that was set back cannot end it before it began.
            endedAt: interval(
              session.startedAt,
              givenMoment(body.endedAt) ??
                (time < session.startedAt ? session.startedAt : time),
            ).endedAt,
            note: optionalPlainText(body.note, MAXIMUM_NOTE),
          },
    );
  };

  const isPresent = ({ endedAt, trashedAt }: StoredSession) =>
    endedAt !== null && trashedAt === null;

  const correct = async (call: Call) => {
    const body = await bodyOf<Schemas["CorrectReadingSessionRequest"]>(call);
    const readingId = readingOf(body.readingId);
    if (readingId === undefined) return missing();
    return change(call, body.expectedRevision, (session) => {
      if (!isPresent(session)) return "wrong-state";
      const times = interval(
        requiredMoment(body.startedAt),
        requiredMoment(body.endedAt),
      );
      return {
        readingId,
        ...times,
        ...timeZoneAt(times.startedAt, body.timeZoneId, body.utcOffsetMinutes),
        note: optionalPlainText(body.note, MAXIMUM_NOTE),
        timesKnown: isNotDenied(body.timesKnown),
      };
    });
  };

  const move = (trash: boolean) => async (call: Call) => {
    const body = await bodyOf<Schemas["ReadingSessionRevisionRequest"]>(call);
    return change(call, body.expectedRevision, (session, time) =>
      (trash ? isPresent(session) : session.trashedAt !== null)
        ? { trashedAt: trash ? time : null }
        : "wrong-state",
    );
  };

  const invalid = "reading.invalid_request";
  const path = "/reading-sessions";
  const one = `${path}/:session`;
  return [
    { method: "GET", path, invalid, answer: list },
    { method: "POST", path, invalid, answer: start },
    { method: "POST", path: `${path}/completed`, invalid, answer: record },
    { method: "PUT", path: one, invalid, answer: correct },
    { method: "POST", path: `${one}/stop`, invalid, answer: stop },
    { method: "POST", path: `${one}/trash`, invalid, answer: move(true) },
    { method: "POST", path: `${one}/restore`, invalid, answer: move(false) },
  ];
}
