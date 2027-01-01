import { bodyOf, json, nothing, problem, type Call, type Route } from "./http";
import type { LocalData, Schemas, StoredReading } from "./localData";
import { InvalidRequest, optionalNumber, revision } from "./rules";

const MAXIMUM_TARGET = 1_000;
const EARLIEST_YEAR = 1900;
const DAY = 24 * 60 * 60 * 1000;

const conflict = () => problem(409, "planning.revision_conflict");

/** The readings of a work that ended in a year; each of them counts. */
export const finishedIn = (
  year: number,
  reading: Pick<StoredReading, "attempts"> | undefined,
): number =>
  reading?.attempts.filter(
    ({ status, trashedAt, finishedOn, finishedYear }) =>
      trashedAt === null &&
      status === "Completed" &&
      (finishedYear === year || Number(finishedOn?.slice(0, 4)) === year),
  ).length ?? 0;

/** How many books somebody wants to finish in a year. */
export function goalRoutes(
  data: LocalData,
  /** How many they have finished. */
  countIn: (year: number) => number,
): readonly Route[] {
  /** Up to the next one; somewhere on earth it may be tomorrow already. */
  const yearOf = ({ path }: Call) => {
    const year = Number(path.year);
    const latest = new Date(data.now().getTime() + DAY).getUTCFullYear() + 1;
    if (!Number.isInteger(year) || year < EARLIEST_YEAR || year > latest)
      throw new InvalidRequest();
    return year;
  };

  const answer = (year: number) => {
    const goal = data.goalOf(year);
    return json({
      year,
      targetBooks: goal?.target ?? null,
      finishedBooks: countIn(year),
      revision: goal?.revision ?? null,
    } satisfies Schemas["YearlyGoalResponse"]);
  };

  const set = async (call: Call) => {
    const year = yearOf(call);
    const body = await bodyOf<Schemas["SetYearlyGoalRequest"]>(call);
    const target = optionalNumber(body.targetBooks, 1, MAXIMUM_TARGET);
    if (target === null) throw new InvalidRequest();
    const expected =
      body.expectedRevision === null || body.expectedRevision === undefined
        ? null
        : revision(body.expectedRevision);
    const before = data.goalOf(year);
    // The goal that is asked for is already there: nothing to do.
    if (before?.target === target) return answer(year);
    if ((before?.revision ?? null) !== expected) return conflict();
    const time = data.time(before?.updatedAt);
    await data.save([
      data.put("goal", {
        id: data.newId(),
        createdAt: time,
        ...before,
        year,
        target,
        revision: (before?.revision ?? 0) + 1,
        updatedAt: time,
      }),
    ]);
    return answer(year);
  };

  const remove = async (call: Call) => {
    const year = yearOf(call);
    const expected = revision(call.query.get("expectedRevision") ?? undefined);
    const goal = data.goalOf(year);
    if (goal?.revision == null) return nothing();
    if (goal.revision !== expected) return conflict();
    await data.save([
      goal.counted === undefined
        ? { collection: "goal", id: goal.id, body: null }
        : data.put("goal", { ...goal, target: null, revision: null }),
    ]);
    return nothing();
  };

  const path = "/reading-goals/:year";
  const invalid = "planning.invalid_request";
  return [
    {
      method: "GET",
      path,
      invalid,
      answer: (call) => answer(yearOf(call)),
    },
    { method: "PUT", path, invalid, answer: set },
    { method: "DELETE", path, invalid, answer: remove },
  ];
}
