import {
  bodyOf,
  compare,
  json,
  limitOf,
  nothing,
  pageOf,
  problem,
  type Call,
  type Route,
} from "./http";
import type {
  LocalData,
  Schemas,
  StoredAttempt,
  StoredProgress,
  StoredRating,
  StoredReading,
} from "./localData";
import type { LocalChange } from "./localStore";
import {
  InvalidRequest,
  isId,
  oneOf,
  optionalDay,
  optionalNumber,
  requiredId,
  revision,
} from "./rules";

const STATUSES = ["Reading", "Paused", "Completed", "Abandoned"] as const;
const UNITS = ["Page", "Percent", "Location", "Seconds"] as const;
const MAXIMUM_ATTEMPTS = 100;
const MAXIMUM_PROGRESS = 500;
const EARLIEST_YEAR = 1900;

const missing = () => problem(404, "reading.not_found");
const changedMeanwhile = () => problem(409, "reading.revision_conflict");
const wrongState = () => problem(409, "reading.state_conflict");

const isOpen = (
  attempt: StoredAttempt,
): attempt is StoredAttempt & { readonly status: "Reading" | "Paused" } =>
  attempt.trashedAt === null &&
  (attempt.status === "Reading" || attempt.status === "Paused");
/** What a phone may name itself when it has no connection. */
const givenId = (value: unknown) =>
  value === null || value === undefined ? undefined : requiredId(value);
const isEnded = ({ trashedAt, status }: StoredAttempt) =>
  trashedAt === null && (status === "Completed" || status === "Abandoned");
export const openAttemptOf = (reading: StoredReading | undefined) =>
  reading?.attempts.find(isOpen);

/** Whether a change is not possible in the state the record is in. */
class WrongState extends Error {}

export function readingRoutes(
  data: LocalData,
  /** What else changes when a work was read to the end. */
  onFinished: (
    workId: string,
    attemptId: string,
    time: string,
  ) => readonly LocalChange[],
): readonly Route[] {
  const ratingAnswer = (
    rating: StoredRating | undefined,
  ): Schemas["WorkRatingResponse"] | null =>
    rating === undefined
      ? null
      : {
          stars: rating.quarterStars / 4,
          revision: rating.revision,
          updatedAt: rating.updatedAt,
        };

  const newestFirst = (progress: readonly StoredProgress[]) =>
    [...progress].sort((a, b) => b.ordinal - a.ordinal);

  const attemptAnswer = (
    { progress, ...attempt }: StoredAttempt,
    shown: readonly StoredProgress[] = newestFirst(progress).slice(
      0,
      MAXIMUM_PROGRESS,
    ),
    isProgressTruncated = false,
  ): Schemas["ReadingAttemptResponse"] => ({
    ...attempt,
    latestProgress: progress.at(-1) ?? null,
    progress: [...shown],
    isProgressTruncated,
  });

  const bookAnswer = (workId: string) => data.workOf(workId)?.book ?? null;

  const titleOf = ({ workId, title }: StoredReading) =>
    data.workOf(workId)?.title ?? title;

  const detail = (reading: StoredReading, status = 200) => {
    const attempts = [...reading.attempts].sort(
      (a, b) =>
        Number(isOpen(b)) - Number(isOpen(a)) ||
        compare(b.createdAt, a.createdAt) ||
        compare(b.id, a.id),
    );
    const shown = attempts.slice(0, MAXIMUM_ATTEMPTS);
    const progress = shown
      .flatMap((attempt) => attempt.progress)
      .sort((a, b) => compare(b.recordedAt, a.recordedAt));
    const kept = new Set(progress.slice(0, MAXIMUM_PROGRESS));
    return json(
      {
        id: reading.id,
        workId: reading.workId,
        title: titleOf(reading),
        createdAt: reading.createdAt,
        updatedAt: reading.updatedAt,
        attempts: shown.map((attempt) =>
          attemptAnswer(
            attempt,
            newestFirst(attempt.progress.filter((item) => kept.has(item))),
            progress.length > MAXIMUM_PROGRESS,
          ),
        ),
        isHistoryTruncated: attempts.length > MAXIMUM_ATTEMPTS,
        book: bookAnswer(reading.workId),
        rating: ratingAnswer(data.get("rating", reading.workId)),
      } satisfies Schemas["ReadingDetailResponse"],
      status,
    );
  };

  const checkFinish = (
    startedOn: string | null,
    finishedOn: string | null,
    finishedYear: number | null,
  ) => {
    const today = data.today();
    const later = (a: string | null, b: string | null) =>
      a !== null && b !== null && a > b;
    if (
      later(startedOn, today) ||
      later(finishedOn, today) ||
      later(startedOn, finishedOn) ||
      (finishedYear !== null &&
        (finishedOn !== null ||
          finishedYear < EARLIEST_YEAR ||
          finishedYear > Number(today.slice(0, 4)) ||
          Number(startedOn?.slice(0, 4) ?? 0) > finishedYear))
    )
      throw new InvalidRequest();
  };

  const optionalYear = (value: unknown) =>
    optionalNumber(value, -2_147_483_648, 2_147_483_647);

  const start = async (call: Call) => {
    const body = await bodyOf<Schemas["StartReadingRequest"]>(call);
    const kind = oneOf(body.targetKind, [
      "LibraryCatalogEntry",
      "SharedEdition",
    ]);
    const target = requiredId(body.targetId);
    const status = oneOf(body.status ?? "Reading", ["Reading", "Completed"]);
    const copyId =
      body.copyId === null || body.copyId === undefined
        ? null
        : requiredId(body.copyId);
    const attemptId = givenId(body.attemptId);
    const repeated = data
      .all("reading")
      .find(({ attempts }) => attempts.some(({ id }) => id === attemptId));
    if (repeated !== undefined) return detail(repeated);
    const given = {
      startedOn: optionalDay(body.startedOn),
      finishedOn: optionalDay(body.finishedOn),
      finishedYear: optionalYear(body.finishedYear),
    };
    const book = kind === "SharedEdition" ? undefined : data.targetOf(target);
    if (book === undefined || (copyId !== null && copyId !== book.copyId))
      return missing();
    if (
      status === "Reading" &&
      (given.finishedOn !== null || given.finishedYear !== null)
    )
      throw new InvalidRequest();
    const { workId, editionId, title } = book;
    const before = data
      .all("reading")
      .find((reading) => reading.workId === workId);
    if (openAttemptOf(before) !== undefined) return wrongState();
    const startedOn =
      given.startedOn ?? (status === "Reading" ? data.today() : null);
    checkFinish(startedOn, given.finishedOn, given.finishedYear);
    const time = data.time(before?.updatedAt);
    const attempt: StoredAttempt = {
      id: attemptId ?? data.newId(),
      editionId,
      copyId,
      status,
      startedOn,
      finishedOn: given.finishedOn,
      finishedYear: given.finishedYear,
      trashedAt: null,
      // The server begins a finished reading and then ends it.
      revision: status === "Completed" ? 2 : 1,
      createdAt: time,
      updatedAt: time,
      progress: [],
    };
    const reading: StoredReading = {
      id: before?.id ?? givenId(body.readingId) ?? data.newId(),
      workId,
      title: before?.title ?? title,
      createdAt: before?.createdAt ?? time,
      updatedAt: time,
      attempts: [...(before?.attempts ?? []), attempt],
    };
    await data.save([
      data.put("reading", reading),
      ...(status === "Completed" ? onFinished(workId, attempt.id, time) : []),
    ]);
    return detail(reading, 201);
  };

  const itemOf = (
    reading: StoredReading,
  ): Schemas["ReadingListItemResponse"] => {
    const open = openAttemptOf(reading);
    // Of several readings the latest one; an unknown end comes last.
    const finish =
      open !== undefined
        ? undefined
        : reading.attempts
            .filter(({ trashedAt }) => trashedAt === null)
            .map(({ finishedOn, finishedYear }) => ({
              finishedOn,
              finishedYear,
              year: Number(finishedOn?.slice(0, 4) ?? finishedYear ?? 0),
            }))
            .sort(
              (a, b) =>
                b.year - a.year ||
                compare(b.finishedOn ?? "", a.finishedOn ?? ""),
            )[0];
    return {
      id: reading.id,
      workId: reading.workId,
      title: titleOf(reading),
      activityAt: reading.updatedAt,
      currentAttempt: open === undefined ? null : attemptAnswer(open, []),
      book: bookAnswer(reading.workId),
      rating: ratingAnswer(data.get("rating", reading.workId)),
      finishedOn: finish?.finishedOn ?? null,
      finishedYear: finish?.finishedYear ?? null,
    };
  };

  const list = (call: Call) => {
    const limit = limitOf(call, 20, 50, "reading.invalid_request");
    const page = pageOf({
      call,
      limit,
      invalidCursor: "reading.invalid_request",
      items: [
        ...data.all("reading").map(itemOf),
        ...data
          .all("row")
          .filter(({ id }) => data.get("reading", id) === undefined)
          .map(({ item }) => item),
      ],
      // Open readings first: the first page is where a reader looks for the
      // book they are in.
      keyOf: ({ currentAttempt, activityAt, id }) => [
        currentAttempt === null ? 0 : 1,
        activityAt,
        id,
      ],
      descending: true,
    });
    return json({
      items: [...page.items],
      nextCursor: page.nextCursor,
    } satisfies Schemas["ReadingListResponse"]);
  };

  const one = ({ path }: Call) => {
    const reading = data.get("reading", path.reading);
    return reading === undefined ? missing() : detail(reading);
  };

  const states = ({ query }: Call) => {
    const workIds = (query.get("workIds") ?? "").split(",");
    if (
      workIds.length > 50 ||
      !workIds.every(isId) ||
      new Set(workIds).size !== workIds.length
    )
      throw new InvalidRequest();
    return json({
      items: workIds.flatMap((workId) => {
        const reading = data
          .all("reading")
          .find((candidate) => candidate.workId === workId);
        const rating = ratingAnswer(data.get("rating", workId));
        return reading === undefined && rating === null
          ? []
          : [
              {
                workId,
                readingId: reading?.id ?? null,
                currentStatus: openAttemptOf(reading)?.status ?? null,
                hasCompleted:
                  reading?.attempts.some(
                    ({ trashedAt, status }) =>
                      trashedAt === null && status === "Completed",
                  ) ?? false,
                rating,
              },
            ];
      }),
    } satisfies Schemas["ReadingStateListResponse"]);
  };

  /** Changes one reading of a work and tells what else has to change with it. */
  const changeAttempt = async (
    attemptId: string | undefined,
    expected: number,
    change: (
      attempt: StoredAttempt,
      time: string,
      reading: StoredReading,
    ) => StoredAttempt,
    alsoKeep: (attempt: StoredAttempt) => readonly LocalChange[] = () => [],
  ): Promise<StoredAttempt | "missing" | "changed" | "wrong-state"> => {
    const reading = data
      .all("reading")
      .find(({ attempts }) => attempts.some(({ id }) => id === attemptId));
    const before = reading?.attempts.find(({ id }) => id === attemptId);
    if (reading === undefined || before === undefined) return "missing";
    if (before.revision !== expected) return "changed";
    const time = data.time(reading.updatedAt);
    let attempt: StoredAttempt;
    try {
      attempt = change(before, time, reading);
    } catch (error) {
      if (error instanceof WrongState) return "wrong-state";
      throw error;
    }
    if (attempt !== before)
      attempt = {
        ...attempt,
        revision: before.revision + 1,
        updatedAt: time,
      };
    const finished =
      before.status !== "Completed" && attempt.status === "Completed";
    await data.save([
      data.put("reading", {
        ...reading,
        updatedAt: time,
        attempts: reading.attempts.map((item) =>
          item === before ? attempt : item,
        ),
      }),
      ...(finished ? onFinished(reading.workId, attempt.id, time) : []),
      ...alsoKeep(attempt),
    ]);
    return attempt;
  };

  const answerChange = (
    outcome: Awaited<ReturnType<typeof changeAttempt>>,
  ): Response =>
    outcome === "missing"
      ? missing()
      : outcome === "changed"
        ? changedMeanwhile()
        : outcome === "wrong-state"
          ? wrongState()
          : json(attemptAnswer(outcome));

  const changeStatus = async (call: Call) => {
    const body = await bodyOf<Schemas["ChangeReadingStatusRequest"]>(call);
    const status = oneOf(body.status, STATUSES);
    const given = optionalDay(body.finishedOn);
    return answerChange(
      await changeAttempt(
        call.path.attempt,
        revision(body.expectedRevision),
        (attempt) => {
          if (!isOpen(attempt)) throw new WrongState();
          const ends = status === "Completed" || status === "Abandoned";
          const finishedOn = ends ? (given ?? data.today()) : null;
          checkFinish(ends ? attempt.startedOn : null, finishedOn, null);
          return attempt.status === status
            ? attempt
            : { ...attempt, status, finishedOn, finishedYear: null };
        },
      ),
    );
  };

  const correct = async (call: Call) => {
    const body = await bodyOf<Schemas["CorrectReadingHistoryRequest"]>(call);
    const status = oneOf(body.status, STATUSES);
    const dates = {
      startedOn: optionalDay(body.startedOn),
      finishedOn: optionalDay(body.finishedOn),
      finishedYear: optionalYear(body.finishedYear),
    };
    return answerChange(
      await changeAttempt(
        call.path.attempt,
        revision(body.expectedRevision),
        (attempt) => {
          if (!isEnded(attempt)) throw new WrongState();
          if (status !== "Completed" && status !== "Abandoned")
            throw new InvalidRequest();
          checkFinish(dates.startedOn, dates.finishedOn, dates.finishedYear);
          return { ...attempt, status, ...dates };
        },
      ),
    );
  };

  const simpleChange =
    (
      change: (
        attempt: StoredAttempt,
        time: string,
        reading: StoredReading,
      ) => StoredAttempt,
    ) =>
    async (call: Call) => {
      const body = await bodyOf<Schemas["ReadingAttemptRevisionRequest"]>(call);
      return answerChange(
        await changeAttempt(
          call.path.attempt,
          revision(body.expectedRevision),
          change,
        ),
      );
    };

  const withoutOtherOpen = (
    attempt: StoredAttempt,
    reading: StoredReading,
  ): StoredAttempt => {
    const other = openAttemptOf(reading);
    if (isOpen(attempt) && other !== undefined && other.id !== attempt.id)
      throw new WrongState();
    return attempt;
  };

  const reopen = simpleChange((attempt, _time, reading) => {
    if (!isEnded(attempt)) throw new WrongState();
    return withoutOtherOpen(
      { ...attempt, status: "Paused", finishedOn: null, finishedYear: null },
      reading,
    );
  });
  const trash = simpleChange((attempt, trashedAt) => {
    if (attempt.trashedAt !== null) throw new WrongState();
    return { ...attempt, trashedAt };
  });
  const restore = simpleChange((attempt, _time, reading) => {
    if (attempt.trashedAt === null) throw new WrongState();
    return withoutOtherOpen({ ...attempt, trashedAt: null }, reading);
  });

  const withProgress =
    (given: {
      readonly unit: unknown;
      readonly value: unknown;
      readonly occurredAt: string | null | undefined;
    }) =>
    (attempt: StoredAttempt, recordedAt: string): StoredAttempt => {
      if (attempt.trashedAt !== null) throw new WrongState();
      const unit = oneOf(given.unit, UNITS);
      const value = Number(given.value);
      const valid =
        unit === "Percent"
          ? value >= 0 &&
            value <= 100 &&
            Math.abs(value * 1000 - Math.round(value * 1000)) < 1e-6
          : Number.isInteger(value) && value >= 0 && value <= 100_000_000;
      const occurred =
        given.occurredAt === null || given.occurredAt === undefined
          ? Date.parse(recordedAt)
          : // The server takes only times of the world clock.
            /(?:Z|[+-]00:00)$/u.test(given.occurredAt)
            ? Date.parse(given.occurredAt)
            : Number.NaN;
      // A `null` in the request is no number, though JavaScript makes one of it.
      if (
        !valid ||
        given.value === null ||
        Number.isNaN(occurred) ||
        occurred > Date.parse(recordedAt)
      )
        throw new InvalidRequest();
      return {
        ...attempt,
        progress: [
          ...attempt.progress,
          {
            id: data.newId(),
            ordinal: (attempt.progress.at(-1)?.ordinal ?? 0) + 1,
            unit,
            value,
            occurredAt: new Date(occurred).toISOString(),
            recordedAt,
          },
        ],
      };
    };

  const addProgress = async (call: Call) => {
    const body = await bodyOf<Schemas["AppendReadingProgressRequest"]>(call);
    return answerChange(
      await changeAttempt(
        call.path.attempt,
        revision(body.expectedRevision),
        withProgress({ ...body, occurredAt: body.occurredAt }),
      ),
    );
  };

  /** How the app's own waiting list hands progress over, once and only once. */
  const syncProgress = async (call: Call) => {
    const body =
      await bodyOf<Schemas["ApplyReadingProgressOperationRequest"]>(call);
    const operation = call.path.operation ?? "";
    if (!isId(operation) || operation.charAt(14) !== "7")
      throw new InvalidRequest("sync.invalid_operation_id");
    const attemptId = requiredId(body.readingAttemptId);
    const expected = revision(body.expectedRevision);
    const content = JSON.stringify([
      attemptId,
      expected,
      oneOf(body.unit, UNITS),
      Number(body.value),
      body.observedAt ?? null,
    ]);
    const answer = (resultingRevision: number) =>
      json({
        outcome: "Applied",
        resultingRevision,
      } satisfies Schemas["ApplyReadingProgressOperationResponse"]);
    const known = data.get("request", operation);
    if (known !== undefined)
      return known.content === content
        ? answer(Number(known.result))
        : problem(409, "sync.operation_id_reused");
    const outcome = await changeAttempt(
      attemptId,
      expected,
      withProgress({
        unit: body.unit,
        value: body.value,
        occurredAt: body.observedAt,
      }),
      () => [
        data.put("request", {
          id: operation,
          content,
          result: (expected + 1).toString(),
        }),
      ],
    );
    return outcome === "missing"
      ? problem(404, "sync.not_found")
      : outcome === "changed"
        ? problem(409, "sync.revision_conflict")
        : outcome === "wrong-state"
          ? problem(409, "sync.state_conflict")
          : answer(outcome.revision);
  };

  const rate = async (call: Call) => {
    const body = await bodyOf<Schemas["SetWorkRatingRequest"]>(call);
    const workId = requiredId(call.path.work);
    const expected =
      body.expectedRevision === null || body.expectedRevision === undefined
        ? undefined
        : revision(body.expectedRevision);
    const quarterStars = Number(body.stars) * 4;
    if (
      !Number.isInteger(quarterStars) ||
      quarterStars < 1 ||
      quarterStars > 20
    )
      throw new InvalidRequest();
    const before = data.get("rating", workId);
    if (
      before === undefined &&
      data.bookOfWork(workId) === undefined &&
      !data.all("reading").some((reading) => reading.workId === workId)
    )
      return missing();
    // The rating that is asked for is already there: nothing to do.
    if (before?.quarterStars === quarterStars)
      return json(ratingAnswer(before));
    if (before?.revision !== expected) return changedMeanwhile();
    const time = data.time(before?.updatedAt);
    const rating = {
      id: workId,
      quarterStars,
      revision: (before?.revision ?? 0) + 1,
      createdAt: before?.createdAt ?? time,
      updatedAt: time,
    };
    await data.save([data.put("rating", rating)]);
    return json(ratingAnswer(rating));
  };

  const unrate = async ({ path, query }: Call) => {
    const workId = requiredId(path.work);
    const expected = revision(query.get("expectedRevision") ?? undefined);
    const rating = data.get("rating", workId);
    if (rating === undefined) return nothing();
    if (rating.revision !== expected) return changedMeanwhile();
    await data.save([{ collection: "rating", id: workId, body: null }]);
    return nothing();
  };

  const attempt = "/reading-attempts/:attempt";
  const invalid = "reading.invalid_request";
  const post = (path: string, answer: Route["answer"]): Route => ({
    method: "POST",
    path: `${attempt}/${path}`,
    invalid,
    answer,
  });
  return [
    { method: "GET", path: "/readings", answer: list },
    { method: "POST", path: "/readings", invalid, answer: start },
    { method: "GET", path: "/readings/:reading", answer: one },
    { method: "GET", path: "/reading-states", invalid, answer: states },
    { method: "PUT", path: `${attempt}/status`, invalid, answer: changeStatus },
    post("progress", addProgress),
    post("history", correct),
    post("reopen", reopen),
    post("trash", trash),
    post("restore", restore),
    {
      method: "PUT",
      path: "/sync/operations/:operation/reading-progress",
      invalid: "sync.invalid_request",
      answer: syncProgress,
    },
    { method: "PUT", path: "/work-ratings/:work", invalid, answer: rate },
    { method: "DELETE", path: "/work-ratings/:work", invalid, answer: unrate },
  ];
}
