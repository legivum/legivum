/** The times of a change that the server compares with its own clock. */
const TIMES = ["startedAt", "endedAt", "observedAt"] as const;

type Body = Readonly<Record<string, unknown>>;

/**
 * The header tells whole seconds, and an answer takes time. What can be that is no
 * difference: both clocks may be right.
 */
const PRECISION = 2_000;

/** How far this phone's clock is from the server's, by the server's answers. */
export class ServerClock {
  // Nothing is known before the first answer, and NaN is neither more nor less.
  #difference = NaN;
  #isCertain = false;
  /** Between the clock that can be set and the one that only counts on. */
  #offset = NaN;

  /** In milliseconds, above 0 when this phone is ahead; 0 unless certain. */
  get difference(): number {
    return this.#isCertain ? this.#difference : 0;
  }

  /** Not when this phone's clock was set since the last answer, or slept. */
  isKnown(now: number): boolean {
    return Math.abs(now - performance.now() - this.#offset) < PRECISION / 2;
  }

  learn(response: Response, askedAt: number, answeredAt: number): void {
    const said = Date.parse(response.headers.get("Date") ?? "");
    if (Number.isNaN(said)) return;
    const least = askedAt - said - 1000;
    const most = answeredAt - said;
    this.#offset = answeredAt - performance.now();
    this.#isCertain = least > PRECISION || most < -PRECISION;
    // The same for as long as it can be true: a start and its end move alike.
    if (!(this.#difference >= least && this.#difference <= most))
      this.#difference = most;
  }
}

/** All times moved back alike, so that what lies between them stays as long. */
export const earlier = (body: Body, by: number): Body => ({
  ...body,
  ...Object.fromEntries(
    TIMES.flatMap((name) => {
      const time = Date.parse(String(body[name]));
      return Number.isNaN(time)
        ? []
        : [[name, new Date(time - by).toISOString()]];
    }),
  ),
});

/** By how much the latest time of a body lies after a moment; at least 0. */
export const beyond = (body: Body, moment: number): number =>
  TIMES.reduce((most, name) => {
    const time = Date.parse(String(body[name]));
    return Number.isNaN(time) ? most : Math.max(most, time - moment);
  }, 0);

/**
 * A body the server refused because it ends so much after its present. Two times
 * move alike; a single one was only now, and the server's present can never lie
 * before what it took a moment ago.
 */
export const taken = (body: Body, by: number): Body => {
  const given = TIMES.filter((name) => typeof body[name] === "string");
  return given.length > 1
    ? earlier(body, by)
    : { ...body, ...Object.fromEntries(given.map((name) => [name, null])) };
};
