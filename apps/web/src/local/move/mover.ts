import { createUuidV7 } from "../../offline/uuidV7";
import type { LocalBackend } from "../localBackend";
import type { LocalData } from "../localData";
import { compareWithServer, type Comparison } from "./moveComparison";
import type { MovedKind, Step, StoredMove, StoredSent } from "./moveRecords";
import { sentId } from "./moveRecords";
import { fingerprint, KINDS, Steps } from "./steps";
import { takeBack, type TakeBackPlan, type TakenBack } from "./takeBack";

/** The server the books go to, and who is signed in there. */
export interface MoveServer {
  readonly origin: string;
  readonly accountId: string;
  readonly username: string;
  readonly fetch: typeof globalThis.fetch;
}

export type Ask = (
  method: string,
  path: string,
  body?: unknown,
) => Promise<Readonly<Record<string, unknown>>>;

interface Count {
  readonly done: number;
  readonly all: number;
}

export interface GoalQuestion {
  readonly year: number;
  readonly phone: number;
  readonly server: number;
}

export type MovePhase =
  | { readonly kind: "none" }
  | { readonly kind: "stopped" }
  | { readonly kind: "copying" }
  /** The server does not answer; it is asked again at this time. */
  | { readonly kind: "waiting"; readonly until: number }
  | { readonly kind: "signed-out" }
  | { readonly kind: "other-account" }
  | { readonly kind: "timer" }
  | { readonly kind: "goals"; readonly questions: readonly GoalQuestion[] }
  | { readonly kind: "comparing" }
  | { readonly kind: "compared"; readonly comparison: Comparison }
  | { readonly kind: "taking-back" }
  | { readonly kind: "failed" };

export interface MoveState {
  readonly phase: MovePhase;
  readonly records: Count;
  readonly photos: Count;
}

const FIRST_DELAY = 2_000;
const LONGEST_DELAY = 5 * 60_000;
/** Of a photo over a slow line; the server itself gives up after half of it. */
const PATIENCE = 60_000;
/** More of the same steps about one record would never end. */
const MOST_REPEATS = 6;
const KEEP_DAYS = 30;

/** No answer, or one that is worth asking again for. */
class Unanswered extends Error {}
class SignedOut extends Error {}
export class Refused extends Error {
  readonly status: number;
  readonly code: string;
  constructor(status: number, code: string) {
    super(`${status.toString()} ${code}`);
    this.status = status;
    this.code = code;
  }
}

const WORTH_ASKING_AGAIN = (status: number) =>
  status === 408 || status === 429 || status >= 500;

/**
 * Copies the books of this phone to a server, one request after the other.
 * Before a request is sent it is written down, and its answer is kept before the
 * next one: the app may be closed anywhere in between.
 */
export class Mover {
  readonly #backend: LocalBackend;
  readonly #data: LocalData;
  readonly #connect: () => Promise<MoveServer | "signed-out" | "unreachable">;
  readonly #steps: Steps;
  readonly #listeners = new Set<() => void>();
  #server: MoveServer | null = null;
  #state: MoveState;
  #running: Promise<void> | null = null;
  #stopping = false;
  #failures = 0;
  #timer: ReturnType<typeof setTimeout> | null = null;

  constructor(
    backend: LocalBackend,
    connect: () => Promise<MoveServer | "signed-out" | "unreachable">,
  ) {
    this.#backend = backend;
    this.#data = backend.data;
    this.#connect = connect;
    this.#steps = new Steps(this.#data, () => this.#move());
    this.#state = {
      phase: { kind: this.move === null ? "none" : "stopped" },
      ...this.#counts(),
    };
  }

  get move(): StoredMove | null {
    return this.#data.all("move")[0] ?? null;
  }

  #move(): StoredMove {
    const { move } = this;
    if (move === null) throw new Error("Nothing is being copied.");
    return move;
  }

  get state(): MoveState {
    return this.#state;
  }

  subscribe = (listener: () => void) => {
    this.#listeners.add(listener);
    return () => {
      this.#listeners.delete(listener);
    };
  };

  #say(state: Partial<MoveState>): void {
    this.#state = { ...this.#state, ...state };
    for (const listener of this.#listeners) listener();
  }

  timerRuns(): boolean {
    return this.#data.all("session").some(({ endedAt }) => endedAt === null);
  }

  /** Something on the phone is new or different since it was copied. */
  get hasMoreToSend(): boolean {
    this.#steps.refresh();
    return [...KINDS, "cover" as const].some((kind) =>
      this.#steps
        .records(kind)
        .some((record) => this.#steps.next(kind, record) !== null),
    );
  }

  async #keep(changes: Partial<StoredMove>, sent?: StoredSent | string) {
    await this.#data.save([
      this.#data.put("move", { ...this.#move(), ...changes }),
      ...(sent === undefined
        ? []
        : typeof sent === "string"
          ? [{ collection: "sent" as const, id: sent, body: null }]
          : [this.#data.put("sent", sent)]),
    ]);
  }

  /** The first start. What the person decided about goals comes with it. */
  async start(server: MoveServer, goals: StoredMove["goals"]): Promise<void> {
    if (this.move === null) {
      const id = createUuidV7(Date.now());
      await this.#data.save([
        this.#data.put("move", {
          id,
          phoneCopyId: createUuidV7(Date.now()),
          instanceOrigin: server.origin,
          accountId: server.accountId,
          username: server.username,
          startedAt: new Date().toISOString(),
          state: "copying",
          goals,
          pending: null,
        }),
      ]);
    }
    this.goOn();
  }

  async decideGoals(goals: StoredMove["goals"]): Promise<void> {
    await this.#keep({ goals: { ...this.#move().goals, ...goals } });
    this.goOn();
  }

  /** Once the app is open again: only what the person did not stop. */
  resume(): void {
    const state = this.move?.state;
    if (state === "copying") this.goOn();
  }

  goOn = (): void => {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
    this.#stopping = false;
    this.#running ??= this.#run().finally(() => {
      this.#running = null;
      this.#backend.release();
    });
  };

  /** When nothing is being sent any more, or nothing for now. */
  settled(): Promise<void> {
    return this.#running ?? Promise.resolve();
  }

  /** The app goes: nothing more is sent, and the next start goes on. */
  close(): void {
    this.#stopping = true;
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
  }

  /** After the request under way, whose answer is still kept. */
  async stop(): Promise<void> {
    this.#stopping = true;
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
    await this.#running;
    if (this.#move().state === "copying")
      await this.#keep({ state: "stopped" });
    this.#say({ phase: { kind: "stopped" } });
  }

  async #run(): Promise<void> {
    try {
      // Half of it is gone there, so only the rest can go.
      if (this.#move().state === "taking-back") {
        this.#say({ phase: { kind: "stopped" } });
        return;
      }
      if (!(await this.#reach())) return;
      if (this.timerRuns()) {
        this.#say({ phase: { kind: "timer" } });
        return;
      }
      const questions = await this.goalQuestions();
      if (questions.length > 0) {
        this.#say({ phase: { kind: "goals", questions } });
        return;
      }
      await this.#backend.hold();
      // A timer may have been started in the last moment.
      if (this.timerRuns()) {
        this.#say({ phase: { kind: "timer" } });
        return;
      }
      await this.#keep({ state: "copying" });
      this.#steps.refresh();
      this.#say({ phase: { kind: "copying" }, ...this.#counts() });
      await this.#settle();
      for (const kind of KINDS) {
        await this.#sendAll(kind);
        // A chosen cover belongs to the book; its photo can wait.
        if (kind === "book") await this.#sendAll("cover", "without-photos");
      }
      await this.#arrangeList();
      await this.#sendAll("cover", "with-photos");
      if (this.#stopping) return;
      await this.#keep({ state: "copied" });
      await this.#compare();
    } catch (error) {
      this.#fail(error);
    }
  }

  #fail(error: unknown): void {
    if (error instanceof SignedOut) {
      this.#server = null;
      this.#say({ phase: { kind: "signed-out" } });
    } else if (error instanceof Unanswered) this.#wait();
    else {
      console.error("Copying to the server stopped.", error);
      this.#say({ phase: { kind: "failed" } });
    }
  }

  /** As long as between the changes of a phone that has a server. */
  #wait(): void {
    this.#failures += 1;
    const delay = Math.min(
      LONGEST_DELAY,
      FIRST_DELAY * 2 ** Math.min(this.#failures - 1, 20),
    );
    this.#say({ phase: { kind: "waiting", until: Date.now() + delay } });
    if (!this.#stopping) this.#timer = setTimeout(this.goOn, delay);
  }

  /** `false` when it cannot go on; the phase then says why. */
  async #reach(): Promise<boolean> {
    if (this.#server !== null) return true;
    const server = await this.#connect();
    if (server === "unreachable") throw new Unanswered();
    if (server === "signed-out") throw new SignedOut();
    const { accountId, instanceOrigin } = this.#move();
    if (server.accountId !== accountId || server.origin !== instanceOrigin) {
      this.#say({ phase: { kind: "other-account" } });
      return false;
    }
    this.#server = server;
    return true;
  }

  /** Somebody signed in again: the next request asks for the session anew. */
  reconnect(): void {
    this.#server = null;
    this.goOn();
  }

  async #request(
    method: string,
    path: string,
    { body, key }: { readonly body?: BodyInit; readonly key?: string } = {},
  ): Promise<Readonly<Record<string, unknown>>> {
    const server = this.#server;
    if (server === null) throw new SignedOut();
    let response: Response;
    let answer: unknown = null;
    const askedAt = Date.now();
    try {
      response = await server.fetch(`${server.origin}/api/v1${path}`, {
        method,
        signal: AbortSignal.timeout(PATIENCE),
        ...(body === undefined ? {} : { body }),
        headers: {
          ...(typeof body === "string"
            ? { "Content-Type": "application/json" }
            : body === undefined
              ? {}
              : { "Content-Type": "image/jpeg" }),
          ...(key === undefined ? {} : { "Idempotency-Key": key }),
        },
      });
      this.#steps.clock.learn(response, askedAt, Date.now());
      if (response.status !== 204) answer = await response.json();
    } catch (error) {
      if (error instanceof Error && /authentication/iu.test(error.message))
        throw new SignedOut();
      throw new Unanswered();
    }
    if (response.status === 401) throw new SignedOut();
    if (WORTH_ASKING_AGAIN(response.status)) throw new Unanswered();
    const told = (answer ?? {}) as Readonly<Record<string, unknown>>;
    if (!response.ok)
      throw new Refused(
        response.status,
        typeof told.code === "string" ? told.code : "",
      );
    this.#failures = 0;
    return told;
  }

  readonly ask: Ask = (method, path, body) =>
    this.#request(
      method,
      path,
      body === undefined ? {} : { body: JSON.stringify(body) },
    );

  async #sendAll(
    kind: MovedKind,
    photos: "with-photos" | "without-photos" = "with-photos",
  ): Promise<void> {
    for (const record of this.#steps.records(kind)) {
      const repeats = new Map<string, number>();
      let step = this.#steps.next(kind, record, photos);
      const hadSteps = step !== null;
      while (step !== null) {
        if (this.#stopping) return;
        const what = `${step.name} ${step.attempt ?? ""}`;
        const times = (repeats.get(what) ?? 0) + 1;
        if (step.name !== "progress") repeats.set(what, times);
        if (times > MOST_REPEATS) {
          await this.#refuse(step, "does_not_settle");
          break;
        }
        await this.#send(step, false);
        step = this.#steps.next(kind, record, photos);
      }
      if (hadSteps) this.#advance(kind);
    }
  }

  #advance(kind: MovedKind): void {
    const { records } = this.#state;
    this.#say(
      kind === "cover"
        ? { photos: this.#steps.photos() }
        : {
            records: {
              ...records,
              done: Math.min(records.all, records.done + 1),
            },
          },
    );
  }

  #counts(): Pick<MoveState, "records" | "photos"> {
    const nothing = { done: 0, all: 0 };
    if (this.move === null) return { records: nothing, photos: nothing };
    const all = KINDS.flatMap((kind) =>
      this.#steps.records(kind).map((record) => ({ kind, record })),
    );
    const done = all.filter(
      ({ kind, record }) =>
        this.#steps.sent(kind, record) !== undefined &&
        this.#steps.next(kind, record) === null,
    );
    return {
      records: { done: done.length, all: all.length },
      photos: this.#steps.photos(),
    };
  }

  /** The request whose answer the app did not live to see. */
  async #settle(): Promise<void> {
    const { pending } = this.#move();
    if (pending !== null) await this.#send(pending, true);
  }

  async #send(step: Step, again: boolean): Promise<void> {
    let body: BodyInit | undefined;
    if (step.picture !== undefined) {
      const picture = await this.#data.store
        .readPicture(step.picture)
        .catch(() => null);
      if (picture === null) {
        // Replaced since, or the phone lost it.
        if (again) await this.#lookAt(step);
        else this.#steps.lost.add(step.picture);
        return;
      }
      body = picture;
    } else if (step.body !== undefined) body = JSON.stringify(step.body);
    if (!again) await this.#keep({ pending: step });
    let answer: Readonly<Record<string, unknown>>;
    try {
      answer = await this.#request(step.method, step.path, {
        ...(body === undefined ? {} : { body }),
        ...(step.key === undefined ? {} : { key: step.key }),
      });
    } catch (error) {
      if (!(error instanceof Refused)) throw error;
      if (error.status === 409 || error.status === 404)
        await this.#lookAt(step, error);
      else await this.#refuse(step, error.code);
      return;
    }
    await this.#done(step, answer);
  }

  async #done(step: Step, answer: Readonly<Record<string, unknown>>) {
    await this.#keep(
      { pending: null },
      this.#steps.apply(step, answer) ?? sentId(step.kind, step.record),
    );
  }

  async #refuse(step: Step, why: string): Promise<void> {
    const before = this.#steps.sent(step.kind, step.record);
    await this.#keep(
      { pending: null },
      {
        ...before,
        id: sentId(step.kind, step.record),
        kind: step.kind,
        record: step.record,
        refused: { ...before?.refused, [fingerprint(step)]: why },
      },
    );
  }

  /**
   * The server has something else than expected. Either this very step arrived
   * and its answer was lost, or somebody changed the record there; then theirs
   * stays.
   */
  async #lookAt(step: Step, error?: Refused): Promise<void> {
    const sent = this.#steps.sent(step.kind, step.record);
    const arrived = await this.#arrived(step, sent);
    if (arrived !== null) await this.#done(step, arrived);
    // One more reading while another one runs there: nothing of it is there.
    else if (
      step.name === "attempt" ||
      (sent?.serverId === undefined && sent?.revision === undefined)
    )
      await this.#refuse(step, error?.code ?? "unknown");
    else await this.#keep({ pending: null }, { ...sent, theirs: true });
  }

  /** What the step would have been answered, if the record says it arrived. */
  async #arrived(
    step: Step,
    sent: StoredSent | undefined,
  ): Promise<Readonly<Record<string, unknown>> | null> {
    const body = step.body ?? {};
    const says = (record: Readonly<Record<string, unknown>>) =>
      Object.entries(body).every(
        ([name, value]) =>
          name.startsWith("expected") ||
          name === "writtenAt" ||
          JSON.stringify(record[name] ?? null) ===
            JSON.stringify(value === "" ? null : (value ?? null)),
      );
    const next = (
      record: Readonly<Record<string, unknown>>,
      revision?: number,
    ) => record.revision === (revision ?? 0) + 1;
    const look = async (path: string) => {
      try {
        return await this.ask("GET", path);
      } catch (error) {
        if (error instanceof Refused) return null;
        throw error;
      }
    };
    switch (step.kind) {
      case "book": {
        if (step.name === "add" || step.name === "look") return null;
        const path = step.path.replace(/\/(archive|restore)$/u, "");
        const record = await look(path);
        if (record === null) return null;
        if (step.name === "details")
          return next(record, sent?.editionRevision) && says(record)
            ? record
            : null;
        if (!next(record, sent?.revision)) return null;
        if (step.name === "copy")
          return says({
            ...record,
            locationId:
              (record.location as { readonly id: string } | null)?.id ?? null,
          })
            ? record
            : null;
        return record.state ===
          (step.name === "archive" ? "Archived" : "Active")
          ? record
          : null;
      }
      case "cover": {
        const record = await look(
          step.path.replace(/\?.*$/u, "").replace(/\/(design|spine)$/u, ""),
        );
        if (record === null || !next(record, sent?.revision)) return null;
        const there =
          step.name === "design"
            ? record.design === body.design
            : record[step.name === "spine" ? "spinePresent" : "present"] ===
              (step.method === "PUT");
        return there ? record : null;
      }
      case "reading": {
        const id = sent?.serverId;
        const reading = id === undefined ? null : await look(`/readings/${id}`);
        const attempt = (
          (reading?.attempts ?? []) as readonly Readonly<
            Record<string, unknown>
          >[]
        ).find((item) => item.id === step.attempt);
        const known = sent?.attempts?.[step.attempt ?? ""];
        if (attempt === undefined || !next(attempt, known?.revision))
          return null;
        const arrived =
          step.name === "trash"
            ? attempt.trashedAt !== null
            : step.name === "untrash"
              ? attempt.trashedAt === null
              : step.name === "reopen"
                ? attempt.status === "Paused"
                : step.name !== "progress" &&
                  (body.finishedOn == null
                    ? attempt.status === body.status
                    : says(attempt));
        return arrived ? attempt : null;
      }
      case "session": {
        const record = await this.#findSession(step.record);
        if (record === null || !next(record, sent?.revision)) return null;
        return step.name === "change"
          ? says(record)
            ? record
            : null
          : record.trashed === (step.name === "trash")
            ? record
            : null;
      }
      case "goal": {
        const record = await look(step.path);
        return record?.targetBooks === body.targetBooks ? record : null;
      }
      default:
        // Ratings, notes and the list take the same words again as done.
        return null;
    }
  }

  /** Sessions can only be listed; the newest stand first. */
  async #findSession(id: string) {
    for (const trashed of [false, true]) {
      let cursor: string | null = null;
      do {
        const page = await this.ask(
          "GET",
          `/reading-sessions?limit=50&trashed=${String(trashed)}${cursor === null ? "" : `&cursor=${encodeURIComponent(cursor)}`}`,
        );
        const found = (
          page.items as readonly Readonly<Record<string, unknown>>[]
        ).find((item) => item.id === id);
        if (found !== undefined) return { ...found, trashed };
        cursor = (page.nextCursor as string | null) ?? null;
      } while (cursor !== null);
    }
    return null;
  }

  /** New entries went to the end in order; this is for an order changed since. */
  async #arrangeList(): Promise<void> {
    const wanted = this.#steps.listOrder();
    if (wanted.length < 2) return;
    for (let index = 1; index < wanted.length; index += 1) {
      if (this.#stopping) return;
      const list = await this.ask("GET", "/to-read");
      const ours = new Set(wanted);
      const there = (list.items as readonly { readonly id: string }[])
        .map(({ id }) => id)
        .filter((id) => ours.has(id));
      if (there.length < wanted.length) return;
      index = there.findIndex((id, at) => id !== wanted[at]);
      if (index < 0) return;
      // A wrong first one is put right by moving the others behind it.
      const [entry, after] =
        index === 0
          ? [there[0], wanted[0]]
          : [wanted[index], wanted[index - 1]];
      if (entry === undefined || after === undefined) return;
      try {
        await this.ask("PUT", `/to-read/entries/${entry}/position`, {
          expectedListRevision: list.revision,
          afterEntryId: after,
        });
      } catch (error) {
        // Somebody arranges the list there right now.
        if (error instanceof Refused) return;
        throw error;
      }
    }
  }

  /** Years for which the server has another goal, and nobody has chosen. */
  async goalQuestions(
    server: MoveServer | null = this.#server,
    decided: StoredMove["goals"] = this.move?.goals ?? {},
  ): Promise<readonly GoalQuestion[]> {
    this.#server ??= server;
    const questions: GoalQuestion[] = [];
    for (const { id, year, target } of this.#data.all("goal")) {
      if (
        target === null ||
        decided[String(year)] !== undefined ||
        this.#steps.sent("goal", id) !== undefined
      )
        continue;
      const goal = await this.ask("GET", `/reading-goals/${String(year)}`);
      const there = goal.targetBooks as number | null;
      if (there !== null && there !== target)
        questions.push({ year, phone: target, server: there });
    }
    return questions;
  }

  async #compare(): Promise<void> {
    this.#say({ phase: { kind: "comparing" }, ...this.#counts() });
    const comparison = await compareWithServer(
      this.#data,
      this.#steps,
      this.ask,
    );
    // Changed there since: theirs stays, and taking back leaves it alone.
    await this.#data.save(
      comparison.theirs.flatMap((id) => {
        const sent = this.#data.get("sent", id);
        return sent === undefined
          ? []
          : [this.#data.put("sent", { ...sent, theirs: true })];
      }),
    );
    this.#say({ phase: { kind: "compared", comparison }, ...this.#counts() });
  }

  /** Forgets what was said about the missing ones, so that they go again. */
  async sendMissing(comparison: Comparison): Promise<void> {
    await this.#data.save(
      comparison.missing.flatMap(({ id, attempts }) => {
        const sent = this.#data.get("sent", id);
        if (sent === undefined) return [];
        if (attempts === undefined)
          return [{ collection: "sent" as const, id, body: null }];
        const kept = Object.entries(sent.attempts ?? {}).filter(
          ([attempt]) => !attempts.includes(attempt),
        );
        return [
          this.#data.put("sent", {
            ...sent,
            refused: {},
            attempts: Object.fromEntries(kept),
          }),
        ];
      }),
    );
    this.goOn();
  }

  /** From now on the app works with the server; the old copy stays. */
  async switchOver(): Promise<boolean> {
    await this.#backend.hold();
    try {
      const { profile } = this.#backend;
      if (
        profile === null ||
        this.#state.phase.kind !== "compared" ||
        this.#state.phase.comparison.missing.length > 0 ||
        this.timerRuns() ||
        this.hasMoreToSend
      )
        return false;
      const now = new Date();
      const keepUntil = new Date(now);
      keepUntil.setDate(keepUntil.getDate() + KEEP_DAYS);
      await this.#data.save([
        this.#data.put("profile", {
          ...profile,
          moved: {
            at: now.toISOString(),
            keepUntil: keepUntil.toISOString(),
            instanceOrigin: this.#move().instanceOrigin,
          },
        }),
        ...this.#forgotten(),
      ]);
      return true;
    } finally {
      this.#backend.release();
    }
  }

  #forgotten() {
    return (["move", "sent"] as const).flatMap((collection) =>
      this.#data
        .all(collection)
        .map(({ id }) => ({ collection, id, body: null })),
    );
  }

  /** What taking back would remove and what would stay. Changes nothing. */
  planTakeBack(): Promise<TakeBackPlan> {
    return this.#withServer(async () => {
      await this.#settle();
      const plan = await takeBack.plan(this.#data, this.ask);
      // Who changes their mind finds it stopped, and can go on.
      if (this.#state.phase.kind !== "compared")
        this.#say({ phase: { kind: "stopped" } });
      return plan;
    });
  }

  async takeBack(plan: TakeBackPlan): Promise<TakenBack> {
    return this.#withServer(async () => {
      await this.#keep({ state: "taking-back" });
      this.#say({ phase: { kind: "taking-back" } });
      const result = await takeBack.run(this.#data, this.ask, plan);
      await this.#data.save(this.#forgotten());
      this.#server = null;
      this.#say({ phase: { kind: "none" }, ...this.#counts() });
      return result;
    });
  }

  async #withServer<T>(work: () => Promise<T>): Promise<T> {
    // Nor may it go on by itself meanwhile.
    this.close();
    await this.#running;
    await this.#backend.hold();
    try {
      if (!(await this.#reach())) throw new SignedOut();
      return await work();
    } catch (error) {
      if (error instanceof SignedOut) this.#server = null;
      if (this.move !== null) {
        if (error instanceof SignedOut)
          this.#say({ phase: { kind: "signed-out" } });
        else this.#say({ phase: { kind: "stopped" } });
      }
      throw error;
    } finally {
      this.#backend.release();
    }
  }
}
