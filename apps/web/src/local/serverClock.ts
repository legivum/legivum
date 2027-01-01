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
  #difference: number | null = null;
  #isCertain = false;
  /** Both clocks of this phone at the last answer: one can be set, one cannot. */
  #heardAt = { wall: 0, steady: 0 };

  /** In milliseconds, above 0 when this phone is ahead; 0 unless certain. */
  get difference(): number {
    return this.#isCertain ? (this.#difference ?? 0) : 0;
  }

  /** Not when this phone's clock was set since the last answer, or slept. */
  isKnown(now: number): boolean {
    const { wall, steady } = this.#heardAt;
    return (
      this.#difference !== null &&
      Math.abs(now - wall - (performance.now() - steady)) < PRECISION / 2
    );
  }

  learn(response: Response, askedAt: number, answeredAt: number): void {
    const said = Date.parse(response.headers.get("Date") ?? "");
    if (Number.isNaN(said)) return;
    const least = askedAt - said - 1000;
    const most = answeredAt - said;
    this.#heardAt = { wall: answeredAt, steady: performance.now() };
    this.#isCertain = least > PRECISION || most < -PRECISION;
    // The same for as long as it can be true: a start and its end move alike.
    if (
      this.#difference === null ||
      this.#difference < least ||
      this.#difference > most
    )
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
