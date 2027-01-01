/** The times of a change that the server compares with its own clock. */
const TIMES = ["startedAt", "endedAt", "observedAt"] as const;

type Body = Readonly<Record<string, unknown>>;

/** How far this phone's clock is ahead of the server's, by its answers. */
export class ServerClock {
  #difference: number | null = null;
  #isAhead = false;

  get isKnown(): boolean {
    return this.#difference !== null;
  }

  /** In milliseconds; 0 unless it is certain. */
  get ahead(): number {
    return this.#isAhead ? (this.#difference ?? 0) : 0;
  }

  learn(response: Response, askedAt: number, answeredAt: number): void {
    const said = Date.parse(response.headers.get("Date") ?? "");
    if (Number.isNaN(said)) return;
    // It tells whole seconds, and some time went by on the way.
    const least = askedAt - said - 1000;
    const most = answeredAt - said;
    this.#isAhead = least > 0;
    // The same for as long as it can be true: a start and its end must move alike.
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
