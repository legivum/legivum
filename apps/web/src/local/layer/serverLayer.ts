import { createUuidV7 } from "../../offline/uuidV7";
import { json, match, problem, type Call, type Route } from "../http";
import {
  LocalData,
  type Schemas,
  type StoredChange,
  type StoredProgress,
  type StoredSession,
} from "../localData";
import type {
  LocalChange,
  LocalCollection,
  LocalStore,
  RecordStore,
} from "../localStore";
import { readingRoutes } from "../reading";
import { InvalidRequest } from "../rules";
import { beyond, earlier, ServerClock } from "../serverClock";
import { sessionRoutes } from "../sessions";
import { Absorber } from "./absorb";
import {
  aboutReading,
  aboutSession,
  asFinishedSession,
  coveredChanges,
  coveredQuestions,
  recordIn,
  type Outgoing,
} from "./outgoing";

const ROOT = "/api/v1";
/** How long a question may take when the phone knows the answer too. */
const PATIENCE = 4_000;
const FIRST_DELAY = 2_000;
const LONGEST_DELAY = 5 * 60_000;
const FRESH_FOR = 15 * 60_000;
const SYNC = "00000000-0000-7000-8000-000000000001";

type Remote = typeof globalThis.fetch;

type ChangeRoute = Route & {
  readonly outgoing: (typeof coveredChanges)[number]["outgoing"];
  readonly operation: StoredChange["operation"];
};

export interface WaitingChange {
  readonly id: string;
  readonly operation: StoredChange["operation"];
  readonly title: string | null;
  readonly createdAt: string;
  readonly state: StoredChange["state"];
  /** Later changes to the same record; they go with it. */
  readonly followers: number;
  /** The page somebody noted, and the one everybody else sees. */
  readonly place: Place | null;
  readonly placeThere: Place | null;
}

export type Place = Pick<StoredProgress, "unit" | "value">;

export interface ServerLayerOptions {
  readonly store: RecordStore;
  /** The server's address; requests keep it. */
  readonly origin: string;
  readonly now?: () => Date;
  /** Lets one tab at a time change the records; not needed in the app. */
  readonly exclusively?: <T>(work: () => Promise<T>) => Promise<T>;
  readonly random?: () => number;
}

/** The server did not say anything about the request. */
class Unanswered extends Error {}

/**
 * Stands between the screens and the server: answers from the phone when the
 * server does not, and keeps every change until the server has it. See
 * docs/one-layer.md.
 */
export class ServerLayer {
  readonly #data: LocalData;
  readonly #absorber: Absorber;
  readonly #origin: string;
  readonly #now: () => Date;
  readonly #clock = new ServerClock();
  readonly #random: () => number;
  readonly #exclusively: <T>(work: () => Promise<T>) => Promise<T>;
  readonly #questions: readonly Route[];
  readonly #changes: readonly ChangeRoute[];
  readonly #listeners = new Set<() => void>();
  /** The server's word on changes somebody still waits for. */
  readonly #answers = new Map<string, Response>();
  /** The changes whose screen still waits for the server's answer. */
  readonly #awaited = new Set<string>();
  #decisions = 0;
  #remote: Remote | null = null;
  #maySend = false;
  #last: Promise<unknown> = Promise.resolve();
  /** Counts changes, so that an answer from before one is not kept. */
  #version = 0;
  #isStale = false;
  #sending: Promise<void> | null = null;
  #timer: ReturnType<typeof setTimeout> | null = null;
  #failures = 0;
  #isClosed = false;

  private constructor({
    store,
    origin,
    now = () => new Date(),
    exclusively = (work) => work(),
    random = Math.random,
  }: ServerLayerOptions) {
    this.#data = new LocalData(withoutPictures(store), now, true);
    this.#absorber = new Absorber(this.#data, (about) =>
      this.#data.all("change").some((change) => change.about.includes(about)),
    );
    this.#origin = origin;
    this.#now = now;
    this.#random = random;
    this.#exclusively = exclusively;
    const routes = [
      ...readingRoutes(this.#data, () => []),
      ...sessionRoutes(this.#data),
    ];
    this.#questions = coveredQuestions.map(({ path }) =>
      routeOf(routes, "GET", path),
    );
    this.#changes = coveredChanges.map((covered) => ({
      ...routeOf(routes, covered.method, covered.path),
      outgoing: covered.outgoing,
      operation: covered.operation,
    }));
  }

  static async open(options: ServerLayerOptions): Promise<ServerLayer> {
    const layer = new ServerLayer(options);
    await layer.#data.load();
    return layer;
  }

  /**
   * How to reach the server. Questions may always be tried; changes wait until
   * it has confirmed the session.
   */
  connect(remote: Remote, isVerified = true): void {
    this.#remote = remote;
    this.#maySend = isVerified;
    if (isVerified) {
      this.hurry();
      void this.#refreshWhenOld();
    }
  }

  /** Another tab changed the records. */
  forget(): void {
    this.#isStale = true;
    void this.#renew().then(
      () => {
        this.#announce();
      },
      () => undefined,
    );
  }

  close(): void {
    this.#isClosed = true;
    this.#remote = null;
    this.#maySend = false;
    if (this.#timer !== null) clearTimeout(this.#timer);
  }

  subscribe = (listener: () => void): (() => void) => {
    this.#listeners.add(listener);
    return () => this.#listeners.delete(listener);
  };

  get waiting(): readonly WaitingChange[] {
    const changes = this.#inOrder();
    return changes.map((change, index) => ({
      id: change.id,
      operation: change.operation,
      title: change.title,
      createdAt: change.createdAt,
      state: change.state,
      followers: followersOf(change, changes.slice(index + 1)).length,
      ...this.#placesOf(change),
    }));
  }

  /** How often somebody decided what counts; screens ask again then. */
  get decisions(): number {
    return this.#decisions;
  }

  #placesOf({ operation, body, placeThere }: StoredChange) {
    if (operation !== "applySyncReadingProgress" || body === null)
      return { place: null, placeThere: null };
    const { unit, value } = body as unknown as Place;
    return { place: { unit, value }, placeThere: placeThere ?? null };
  }

  /** Something changed for the better: try again at once. */
  hurry = (): void => {
    this.#failures = 0;
    void this.#send(true);
  };

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    const request = new Request(input, init);
    const url = new URL(request.url);
    const find = <R extends Route>(routes: readonly R[]) => {
      for (const route of routes) {
        if (route.method !== request.method) continue;
        const path = match(ROOT + route.path, url.pathname);
        if (path !== null)
          return { route, call: { path, query: url.searchParams, request } };
      }
      return undefined;
    };
    const question = find(this.#questions);
    if (question !== undefined)
      return this.#ask(request, question.route, question.call);
    const change = find(this.#changes);
    if (change !== undefined)
      return this.#change(request, change.route, change.call);
    return this.#toServer(request);
  };

  /** Keeps an answer that came before the phone's records were open. */
  async learn(url: string, response: Response): Promise<void> {
    const { pathname } = new URL(url);
    if (!this.#questions.some(({ path }) => match(ROOT + path, pathname)))
      return;
    const body: unknown = await response.json().catch(() => null);
    if (body !== null)
      await this.#keepAnswer(url, body, this.#version).catch(() => undefined);
  }

  async #toServer(request: Request): Promise<Response> {
    if (this.#remote === null)
      throw new TypeError("The server did not answer.");
    const askedAt = this.#now().getTime();
    const response = await this.#remote(request);
    this.#clock.learn(response, askedAt, this.#now().getTime());
    return response;
  }

  // --- Questions -----------------------------------------------------------

  async #ask(request: Request, route: Route, call: Call): Promise<Response> {
    request.signal.throwIfAborted();
    const own = async () => {
      await this.#renew();
      return this.#knows(route, call) ? await this.#answer(route, call) : null;
    };
    // A mark the phone made in a list of its own says nothing to the server.
    if (call.query.get("cursor")?.startsWith("[") === true) {
      const answer = await own();
      if (answer?.ok === true) return answer;
    }
    const version = this.#version;
    const asked = this.#toServer(request).then(async (response) => {
      if (!response.ok) return response;
      const body: unknown = await response.clone().json();
      await this.#keepAnswer(request.url, body, version).catch(() => undefined);
      return response;
    });
    asked.catch(() => undefined);
    const first = await Promise.race([
      asked.catch((error: unknown) => {
        if (isSilence(error)) return "silent" as const;
        throw error;
      }),
      ...((await own()) === null ? [] : [after(PATIENCE)]),
    ]);
    if (first === "silent") {
      const answer = await own();
      // Nobody knows: the screen shows that it has no connection.
      return answer?.ok === true ? answer : asked;
    }
    if (!first.ok || !this.#isTouchedBy(call)) return first;
    const answer = await own();
    return answer?.ok === true ? answer : first;
  }

  /** Whether the phone was told enough to answer. */
  #knows(route: Route, { path, query }: Call): boolean {
    if (route.path === "/readings/:reading")
      return this.#data.get("reading", path.reading) !== undefined;
    if (route.path === "/reading-sessions") {
      const readingId = query.get("readingId");
      return (
        readingId === null ||
        this.#data.get("reading", readingId) !== undefined ||
        this.#data.get("row", readingId) !== undefined
      );
    }
    return this.#data.get("sync", SYNC) !== undefined;
  }

  /** The server does not know yet what a waiting change makes of this. */
  #isTouchedBy({ path }: Call): boolean {
    const changes = this.#data.all("change");
    const { reading } = path;
    return reading === undefined
      ? changes.length > 0
      : changes.some(({ about }) => about.includes(aboutReading(reading)));
  }

  async #answer(route: Route, call: Call): Promise<Response> {
    try {
      return await route.answer(call);
    } catch (error) {
      if (error instanceof InvalidRequest)
        return problem(400, error.code ?? route.invalid ?? "invalid");
      throw error;
    }
  }

  async #keepAnswer(url: string, body: unknown, version: number) {
    const { pathname, searchParams } = new URL(url);
    const path = pathname.slice(ROOT.length);
    await this.#alone(async () => {
      // Somebody changed something while the answer was on its way.
      if (version !== this.#version) return;
      await this.#data.save(
        path === "/readings"
          ? this.#absorber.list((body as Schemas["ReadingListResponse"]).items)
          : path === "/reading-sessions"
            ? this.#absorber.sessions(
                body as Schemas["ReadingSessionListResponse"],
                {
                  readingId: searchParams.get("readingId"),
                  trashed: searchParams.get("trashed") === "true",
                  isWhole:
                    !searchParams.has("cursor") &&
                    (body as Schemas["ReadingSessionListResponse"])
                      .nextCursor === null,
                },
              )
            : this.#absorber.reading(body as Schemas["ReadingDetailResponse"]),
      );
    });
  }

  // --- Changes -------------------------------------------------------------

  async #change(
    request: Request,
    route: ChangeRoute,
    call: Call,
  ): Promise<Response> {
    request.signal.throwIfAborted();
    const text = await request.clone().text();
    const done = await this.#alone(() =>
      this.#carryOut(route, call.path, text),
    ).catch((error: unknown) => {
      // The phone has no room or its records are closed: the server still can.
      if (!this.#maySend) throw error;
      return null;
    });
    if (done === null) return this.#toServer(request);
    const { answer, id } = done;
    if (id === null) {
      // The phone had nothing to do or does not know the record. The server may.
      const isUpToDate = this.#maySend && this.#data.all("change").length === 0;
      if (answer.status !== 404 && !isUpToDate) return answer;
      const version = this.#version;
      const response = await this.#toServer(request);
      if (response.ok && route.operation === "startReading") {
        const copy = response.clone();
        // What cannot be kept must not cost the answer.
        await this.#alone(async () => {
          const reading =
            (await copy.json()) as Schemas["ReadingDetailResponse"];
          if (version === this.#version)
            await this.#data.save(this.#absorber.reading(reading));
        }).catch(() => undefined);
      } else if (response.ok) void this.#refresh();
      return response;
    }
    if (this.#maySend) this.#awaited.add(id);
    if (this.#data.all("change").some(({ state }) => state === "held"))
      await this.#alone(() => this.#sendHeld());
    if (!this.#maySend) return answer;
    // As long as the server answers in time, it is the one that answers.
    this.#failures = 0;
    await Promise.race([this.#send(true), after(PATIENCE)]);
    this.#awaited.delete(id);
    const said = this.#answers.get(id);
    this.#answers.delete(id);
    return said ?? answer;
  }

  /** Changes the phone's records and queues the change, in one commit. */
  async #carryOut(
    route: ChangeRoute,
    path: Readonly<Record<string, string>>,
    text: string,
    given: Partial<Pick<StoredChange, "id" | "state" | "createdAt">> = {},
  ): Promise<{ readonly answer: Response; readonly id: string | null }> {
    const call = {
      path,
      query: new URLSearchParams(),
      request: new Request(`${this.#origin}${ROOT}`, {
        method: "POST",
        body: text,
      }),
    };
    const made: { id: string | null } = { id: null };
    this.#data.alsoSave = (changes) => {
      const after = changes.map((change) => ({ ...change }));
      const before = changes.map(({ collection, id: recordId }) =>
        this.#snapshot(collection, recordId),
      );
      const body = JSON.parse(text) as Record<string, unknown>;
      const changeId = given.id ?? path.operation ?? createUuidV7();
      made.id = changeId;
      const outgoing = route.outgoing(
        { call: { path }, body, before, after },
        changeId,
      );
      return [
        ...changes,
        this.#data.put("change", {
          id: changeId,
          operation: route.operation,
          ...outgoing,
          title: this.#titleOf(outgoing),
          createdAt: given.createdAt ?? this.#data.time(),
          ...(this.#clock.isKnown(this.#now().getTime())
            ? { ahead: this.#clock.difference }
            : {}),
          state: given.state ?? "waiting",
          attempts: 0,
          nextAttemptAt: this.#now().toISOString(),
          refusal: null,
          before,
          after,
        }),
      ];
    };
    try {
      const answer = await this.#answer(route, call);
      if (made.id !== null) this.#changed();
      return { answer, id: made.id };
    } finally {
      this.#data.alsoSave = (changes) => changes;
    }
  }

  #snapshot(collection: LocalCollection, id: string): LocalChange {
    const record = this.#data.get(collection, id);
    return {
      collection,
      id,
      body: record === undefined ? null : JSON.stringify(record),
    };
  }

  #titleOf({ about }: Outgoing): string | null {
    for (const known of about) {
      const [kind, id = ""] = known.split(" ");
      if (kind === "reading") return this.#data.readingTitle(id);
    }
    return null;
  }

  // --- Sending -------------------------------------------------------------

  #inOrder(): StoredChange[] {
    return this.#data
      .all("change")
      .sort(
        (a, b) =>
          a.createdAt.localeCompare(b.createdAt) || a.id.localeCompare(b.id),
      );
  }

  /** The first change that nothing holds back. */
  #next(): StoredChange | undefined {
    const blocked = new Set<string>();
    for (const change of this.#inOrder()) {
      const isFree = !change.about.some((about) => blocked.has(about));
      if (isFree && change.state === "waiting") return change;
      // A timer that waits for its end keeps nothing but itself.
      for (const about of change.about)
        if (change.state !== "held" || about.startsWith("session"))
          blocked.add(about);
    }
    return undefined;
  }

  #send(atOnce = false): Promise<void> {
    // Told to hurry while an attempt is failing: once more right after it.
    if (atOnce && this.#sending !== null)
      return this.#sending.then(() => this.#send(this.#timer !== null));
    if (atOnce && this.#timer !== null) {
      clearTimeout(this.#timer);
      this.#timer = null;
    }
    if (this.#timer !== null) return Promise.resolve();
    this.#sending ??= this.#sendAll().finally(() => {
      this.#sending = null;
    });
    // What was queued while the last one was on its way is not left behind.
    return this.#sending.then(() =>
      this.#maySend && this.#timer === null && this.#next() !== undefined
        ? this.#send()
        : undefined,
    );
  }

  async #sendAll(): Promise<void> {
    for (;;) {
      await this.#renew();
      const change = this.#next();
      if (change === undefined || !this.#maySend) return;
      try {
        await this.#sendOne(change);
        this.#failures = 0;
      } catch {
        // Whatever it was, the change is still here and is tried again.
        this.#waitLonger();
        return;
      }
    }
  }

  #waitLonger() {
    this.#failures += 1;
    if (this.#isClosed) return;
    const delay = Math.min(
      LONGEST_DELAY,
      FIRST_DELAY * 2 ** Math.min(this.#failures - 1, 20),
    );
    this.#timer = setTimeout(
      () => {
        this.#timer = null;
        void this.#send();
      },
      Math.round(delay * (0.8 + this.#random() * 0.4)),
    );
  }

  /** The server's answer, or `Unanswered` when it is worth asking again. */
  async #tell(
    method: string,
    path: string,
    body?: Readonly<Record<string, unknown>> | null,
  ): Promise<Response> {
    let response: Response;
    try {
      response = await Promise.race([
        this.#toServer(
          new Request(`${this.#origin}${ROOT}${path}`, {
            method,
            ...(body === undefined || body === null
              ? {}
              : {
                  body: JSON.stringify(body),
                  headers: { "Content-Type": "application/json" },
                }),
          }),
        ),
        after(20_000).then(() => {
          throw new Unanswered();
        }),
      ]);
    } catch {
      throw new Unanswered();
    }
    const { status } = response;
    // 401 ends the session; what waits is for the next sign-in.
    if (status === 401 || status === 408 || status === 429 || status >= 500)
      throw new Unanswered();
    return response;
  }

  async #sendOne(queued: StoredChange): Promise<void> {
    const change = await this.#atServerTime(queued);
    const response = await this.#tell(change.method, change.path, change.body);
    const body = (await response
      .clone()
      .json()
      .catch(() => null)) as Record<string, unknown> | null;
    if (response.ok) {
      await this.#settle(change, response, body);
      return;
    }
    if (await this.#takeOver(change, response, body)) return;
    const code = typeof body?.code === "string" ? body.code : "";
    await this.#refuse(change, response, code);
  }

  /** The server has it: the change goes, with what its answer tells. */
  async #settle(
    change: StoredChange,
    response: Response,
    body: Record<string, unknown> | null,
  ) {
    await this.#alone(async () => {
      const gone: LocalChange = {
        collection: "change",
        id: change.id,
        body: null,
      };
      if (change.operation === "startReading") {
        const reading = body as unknown as Schemas["ReadingDetailResponse"];
        const attempt =
          reading.attempts.find(({ id }) => id === change.body?.attemptId) ??
          reading.attempts[0];
        await this.#data.save([gone]);
        await this.#rename(change.body?.readingId, reading.id);
        await this.#rename(change.body?.attemptId, attempt?.id);
        await this.#data.save(this.#absorber.reading(reading));
      } else if (change.operation === "startReadingSession") {
        const session = body as unknown as Schemas["ReadingSessionResponse"];
        if (response.status === 200 && session.id !== change.body?.sessionId) {
          await this.#hold(change);
          return;
        }
        await this.#data.save([gone]);
        await this.#rename(change.body?.sessionId, session.id);
        // Its end may not come before what the server wrote down.
        const begun = this.#data.get("session", session.id);
        if (begun !== undefined)
          await this.#data.save([
            this.#data.put("session", {
              ...begun,
              startedAt: this.#absorber.session(session).startedAt,
            }),
          ]);
      } else {
        await this.#data.save([gone]);
        if (typeof body?.startedAt === "string" && "timeZoneId" in body)
          await this.#data.save(
            this.#isSessionTouched(String(body.id))
              ? []
              : [
                  this.#data.put(
                    "session",
                    this.#absorber.session(
                      body as unknown as Schemas["ReadingSessionResponse"],
                      change.operation === "trashReadingSession",
                    ),
                  ),
                ],
          );
      }
      this.#answerWith(change.id, response);
      this.#changed();
    });
    for (const about of change.about) await this.#refetch(about);
  }

  #isSessionTouched(id: string): boolean {
    return this.#data
      .all("change")
      .some(({ about }) => about.includes(aboutSession(id)));
  }

  /** An older server gives ids of its own; every record learns the new one. */
  async #rename(from: unknown, to: string | undefined) {
    if (typeof from !== "string" || to === undefined || from === to) return;
    const collections = ["reading", "session", "row", "change"] as const;
    await this.#data.save(
      collections.flatMap((collection) =>
        this.#data.all(collection).flatMap((record) => {
          const text = JSON.stringify(record);
          if (!text.includes(from)) return [];
          const renamed = text.replaceAll(from, to);
          const { id } = JSON.parse(renamed) as { readonly id: string };
          return [
            ...(id === record.id
              ? []
              : [{ collection, id: record.id, body: null }]),
            { collection, id, body: renamed },
          ];
        }),
      ),
    );
  }

  /** Another timer runs at the server: this one is sent when it has ended. */
  async #hold(start: StoredChange) {
    await this.#data.save([
      this.#data.put("change", { ...start, state: "held" }),
    ]);
    await this.#sendHeld();
    this.#changed();
  }

  /** A held timer that ended becomes one finished session. */
  async #sendHeld() {
    for (const start of this.#inOrder()) {
      if (start.state !== "held") continue;
      const id = String(start.body?.sessionId);
      const session = this.#data.get("session", id);
      const stop = this.#inOrder().find(
        ({ operation, about }) =>
          operation === "stopReadingSession" &&
          about.includes(aboutSession(id)),
      );
      if (session?.endedAt == null || stop === undefined) continue;
      const ended = JSON.parse(
        stop.after.find(({ collection }) => collection === "session")?.body ??
          "null",
      ) as StoredSession | null;
      const finished = asFinishedSession(ended ?? session);
      // Begun and ended in two steps, it arrives in one: one revision less.
      await this.#data.save([
        { collection: "change", id: stop.id, body: null },
        this.#data.put("change", {
          ...start,
          operation: "recordReadingSession",
          path: "/reading-sessions/completed",
          body: {
            ...finished,
            ...earlier(
              { startedAt: finished.startedAt },
              start.ahead ?? this.#clock.difference,
            ),
            ...earlier(
              { endedAt: finished.endedAt },
              stop.ahead ?? this.#clock.difference,
            ),
          },
          state: "waiting",
          after: stop.after,
        }),
      ]);
      await this.#shift(aboutSession(id), -1, start.id);
    }
  }

  /** Follows a record whose revision at the server is another one. */
  async #shift(about: string, by: number, except: string) {
    if (by === 0) return;
    const [kind, id = ""] = about.split(" ");
    const changes: LocalChange[] = [];
    for (const change of this.#data.all("change")) {
      const expected = Number(change.body?.expectedRevision);
      const isOf =
        kind === "session"
          ? change.about.includes(about)
          : change.path.includes(id) || change.body?.readingAttemptId === id;
      if (change.id === except || !isOf || Number.isNaN(expected)) continue;
      changes.push(
        this.#data.put("change", {
          ...change,
          body: { ...change.body, expectedRevision: expected + by },
        }),
      );
    }
    if (kind === "session") {
      const session = this.#data.get("session", id);
      if (session !== undefined)
        changes.push(
          this.#data.put("session", {
            ...session,
            revision: session.revision + by,
          }),
        );
    } else {
      for (const reading of this.#data.all("reading"))
        if (reading.attempts.some((attempt) => attempt.id === id))
          changes.push(
            this.#data.put("reading", {
              ...reading,
              attempts: reading.attempts.map((attempt) =>
                attempt.id === id
                  ? { ...attempt, revision: attempt.revision + by }
                  : attempt,
              ),
            }),
          );
    }
    await this.#data.save(changes);
  }

  /**
   * The server refuses the future, and a phone whose clock is fast lives there.
   * Each moment is moved by what the clock was off when it was written down; so
   * the reading keeps its length also when the clock is set right in between.
   */
  async #atServerTime(change: StoredChange): Promise<StoredChange> {
    const { operation, body } = change;
    if (
      change.isMoved === true ||
      body === null ||
      (operation !== "startReadingSession" &&
        operation !== "stopReadingSession")
    )
      return change;
    if (
      change.ahead === undefined &&
      !this.#clock.isKnown(this.#now().getTime())
    )
      await this.#tell("GET", "/reading-sessions?limit=1");
    const ahead = change.ahead ?? this.#clock.difference;
    const session = this.#data.get(
      "session",
      operation === "startReadingSession"
        ? String(body.sessionId)
        : change.path.split("/")[2],
    );
    if (operation === "startReadingSession") {
      if (ahead > 0) return this.#retime(change, earlier(body, ahead));
      // In the past it is taken as it is; its end then has to be as early.
      if (ahead < 0 && session !== undefined)
        await this.#alone(() =>
          this.#data.save([
            this.#data.put("session", { ...session, lag: -ahead }),
          ]),
        );
      return change;
    }
    const by = ahead + (session?.lag ?? 0);
    const end = Date.parse(String(body.endedAt)) - by;
    const begin = Date.parse(session?.startedAt ?? "");
    return by === 0 && !(end < begin)
      ? change
      : this.#retime(change, {
          ...body,
          endedAt: new Date(end < begin ? begin : end).toISOString(),
        });
  }

  /** Kept before it is sent, so that after a lost answer the same goes again. */
  async #retime(
    change: StoredChange,
    body: Readonly<Record<string, unknown>>,
  ): Promise<StoredChange> {
    const { endedAt } = body;
    const retimed: StoredChange = {
      ...change,
      isMoved: true,
      body,
      after: change.after.map((record) =>
        record.collection === "session" &&
        record.body !== null &&
        typeof endedAt === "string"
          ? {
              ...record,
              body: JSON.stringify({
                ...(JSON.parse(record.body) as StoredSession),
                endedAt,
              }),
            }
          : record,
      ),
    };
    await this.#alone(() =>
      this.#data.save([this.#data.put("change", retimed)]),
    );
    return retimed;
  }

  /**
   * A refusal that is none: the change arrived and its answer was lost, the
   * phone's clock is fast, or the same book was begun on two devices.
   */
  async #takeOver(
    change: StoredChange,
    response: Response,
    body: Record<string, unknown> | null,
  ): Promise<boolean> {
    const said = Date.parse(response.headers.get("Date") ?? "");
    const by =
      response.status !== 400 || Number.isNaN(said)
        ? 0
        : beyond(change.body ?? {}, said);
    if (by > 0) {
      const { body: times, operation } = change;
      const moved = await this.#retime(
        change,
        operation === "recordReadingSession" ||
          operation === "correctReadingSession"
          ? earlier(times ?? {}, by)
          : // It was only now, and the clocks are hardly apart: the server's
            // present can never lie before what it took a moment ago.
            {
              ...times,
              ...(operation === "startReadingSession"
                ? { startedAt: null }
                : operation === "stopReadingSession"
                  ? { endedAt: null }
                  : { observedAt: null }),
            },
      );
      const again = await this.#tell(moved.method, moved.path, moved.body);
      if (again.ok) {
        await this.#settle(
          moved,
          again,
          (await again.clone().json()) as Record<string, unknown>,
        );
        return true;
      }
    }
    if (response.status !== 409) return false;
    if (change.operation === "startReading") {
      const started = recordIn(change.after, "reading");
      const open = await this.#openReadingOf(started?.workId);
      if (open === undefined) return false;
      await this.#alone(async () => {
        const attemptId = String(change.body?.attemptId);
        await this.#data.save([
          { collection: "change", id: change.id, body: null },
        ]);
        await this.#shift(
          `attempt ${attemptId}`,
          Number(open.attempt.revision) - 1,
          change.id,
        );
        await this.#rename(change.body?.readingId, open.reading.id);
        await this.#rename(attemptId, open.attempt.id);
        await this.#data.save(this.#absorber.reading(open.reading));
        this.#answerWith(change.id, json(open.reading));
        this.#changed();
      });
      return true;
    }
    if (body?.code === "legivum.sync.operation_id_reused") return false;
    if (!(await this.#hasArrived(change))) return false;
    await this.#settle(change, json(null), null);
    return true;
  }

  async #openReadingOf(workId: string | undefined) {
    if (workId === undefined) return undefined;
    const states = await this.#tell("GET", `/reading-states?workIds=${workId}`);
    const { items } = (await states.json()) as {
      items?: readonly { readonly readingId: string | null }[];
    };
    const readingId = items?.[0]?.readingId;
    if (readingId == null) return undefined;
    const reading = await this.#fetchReading(readingId);
    const attempt = reading?.attempts.find(
      ({ trashedAt, status }) =>
        trashedAt === null && (status === "Reading" || status === "Paused"),
    );
    return reading === null || attempt === undefined
      ? undefined
      : { reading, attempt };
  }

  async #fetchReading(
    id: string,
  ): Promise<Schemas["ReadingDetailResponse"] | null> {
    const response = await this.#tell("GET", `/readings/${id}`);
    return response.ok
      ? ((await response.json()) as Schemas["ReadingDetailResponse"])
      : null;
  }

  /** Whether the server's record already is what the change makes of it. */
  async #hasArrived(change: StoredChange): Promise<boolean> {
    const wanted = recordIn(change.after, "session");
    if (wanted !== undefined) {
      for (const trashed of [false, true]) {
        const response = await this.#tell(
          "GET",
          `/reading-sessions?limit=50&trashed=${String(trashed)}${wanted.readingId === null ? "" : `&readingId=${wanted.readingId}`}`,
        );
        if (!response.ok) return false;
        const { items } =
          (await response.json()) as Schemas["ReadingSessionListResponse"];
        const found = items.find(({ id }) => id === wanted.id);
        if (found !== undefined)
          return (
            Number(found.revision) === wanted.revision &&
            trashed === (wanted.trashedAt !== null) &&
            found.note === wanted.note &&
            (change.body?.endedAt === null ||
              Date.parse(found.endedAt ?? "") ===
                Date.parse(wanted.endedAt ?? ""))
          );
      }
      return false;
    }
    const reading = recordIn(change.after, "reading");
    const attemptId = change.path.split("/")[2];
    const mine = reading?.attempts.find(({ id }) => id === attemptId);
    if (reading === undefined || mine === undefined) return false;
    const theirs = (await this.#fetchReading(reading.id))?.attempts.find(
      ({ id }) => id === mine.id,
    );
    return (
      theirs !== undefined &&
      Number(theirs.revision) === mine.revision &&
      theirs.status === mine.status &&
      theirs.startedOn === mine.startedOn &&
      theirs.finishedOn === mine.finishedOn &&
      Number(theirs.finishedYear ?? 0) === (mine.finishedYear ?? 0) &&
      (theirs.trashedAt !== null) === (mine.trashedAt !== null)
    );
  }

  async #refuse(change: StoredChange, response: Response, code: string) {
    await this.#alone(async () => {
      // Somebody waits for the answer and nothing builds on the change: it is
      // taken back, and the screen says why.
      const isAlone =
        followersOf(change, this.#inOrder().filter(isAfter(change))).length ===
        0;
      if (change.attempts === 0 && isAlone && this.#awaited.has(change.id)) {
        await this.#data.save([
          ...change.before,
          { collection: "change", id: change.id, body: null },
        ]);
        this.#answerWith(change.id, response);
      } else
        await this.#data.save([
          this.#data.put("change", {
            ...change,
            attempts: change.attempts + 1,
            state: "conflict",
            refusal: `${response.status.toString()} ${code}`,
          }),
        ]);
      this.#changed();
    });
    if (this.#data.get("change", change.id) === undefined)
      for (const about of change.about) await this.#refetch(about);
    else if (change.operation === "applySyncReadingProgress")
      await this.#learnPlaceThere(change).catch(() => undefined);
  }

  /** The person has to see both pages to say which one counts. */
  async #learnPlaceThere(refused: StoredChange) {
    const { id, body } = refused;
    const readingId = idIn(refused, "reading");
    if (readingId === undefined) return;
    const reading = await this.#fetchReading(readingId);
    const progress = reading?.attempts.find(
      (attempt) => attempt.id === body?.readingAttemptId,
    )?.latestProgress;
    if (progress == null) return;
    await this.#alone(async () => {
      const change = this.#data.get("change", id);
      if (change === undefined) return;
      await this.#data.save([
        this.#data.put("change", {
          ...change,
          placeThere: { unit: progress.unit, value: Number(progress.value) },
        }),
      ]);
      this.#announce();
    });
  }

  #answerWith(id: string, response: Response) {
    if (this.#awaited.has(id)) this.#answers.set(id, response);
  }

  // --- Conflicts -----------------------------------------------------------

  /** Takes the change and what builds on it back. */
  async discard(id: string): Promise<void> {
    const change = this.#data.get("change", id);
    if (change === undefined) return;
    await this.#alone(async () => {
      const followers = followersOf(
        change,
        this.#inOrder().filter(isAfter(change)),
      );
      await this.#data.save(takenBack([change, ...followers]));
      this.#changed();
    });
    for (const about of change.about) await this.#refetch(about);
    this.askAgain();
    void this.#send(true);
  }

  /**
   * Makes the change again on the server's present record. `false` when that is
   * not possible, for example because the record is gone.
   */
  async keep(id: string): Promise<boolean> {
    const change = this.#data.get("change", id);
    if (change === undefined) return true;
    const followers = followersOf(
      change,
      this.#inOrder().filter(isAfter(change)),
    );
    const readingId = idIn(change, "reading");
    const sessionId = idIn(change, "session");
    try {
      const reading =
        readingId === undefined ? null : await this.#fetchReading(readingId);
      const sessions =
        sessionId === undefined
          ? null
          : await this.#tell(
              "GET",
              `/reading-sessions?limit=50${readingId === undefined ? "" : `&readingId=${readingId}`}`,
            );
      if (readingId !== undefined && reading === null) return false;
      const listed =
        sessions?.ok === true
          ? ((await sessions.json()) as Schemas["ReadingSessionListResponse"])
          : null;
      const theirs = [listed?.active, ...(listed?.items ?? [])].find(
        (session) => session?.id === sessionId,
      );
      if (sessionId !== undefined && theirs === undefined) return false;
      await this.#alone(async () => {
        const all = [change, ...followers];
        await this.#data.together(async () => {
          // Back to before the first of them. What they made would otherwise
          // look as if it had been done already, and never be sent.
          await this.#data.save(takenBack(all));
          if (reading !== null)
            await this.#data.save(this.#absorber.reading(reading));
          if (theirs != null)
            await this.#data.save([
              this.#data.put("session", this.#absorber.session(theirs)),
            ]);
          for (const again of all) await this.#repeat(again);
        });
        this.#changed();
      });
    } catch (error) {
      if (error instanceof Unanswered) return false;
      throw error;
    }
    await Promise.race([this.#send(true), after(PATIENCE)]);
    this.askAgain();
    return true;
  }

  /** One change once more, on the record as it is now. */
  async #repeat(change: StoredChange) {
    const found = this.#changes.find(
      ({ operation }) => operation === change.operation,
    );
    if (found === undefined) return;
    const path = match(found.path, change.path) ?? {};
    const attemptId = path.attempt ?? change.body?.readingAttemptId;
    const revision =
      path.session === undefined
        ? this.#data
            .all("reading")
            .flatMap(({ attempts }) => attempts)
            .find(({ id }) => id === attemptId)?.revision
        : this.#data.get("session", path.session)?.revision;
    const body =
      change.body === null || !("expectedRevision" in change.body)
        ? change.body
        : { ...change.body, expectedRevision: revision };
    const isProgress = change.operation === "applySyncReadingProgress";
    const id = createUuidV7();
    const { answer } = await this.#carryOut(
      found,
      // The old number belongs to the refused request.
      isProgress ? { operation: id } : path,
      JSON.stringify(body),
      { id, createdAt: change.createdAt },
    );
    if (!answer.ok)
      // It no longer makes sense there, so it stays for the person to decide.
      await this.#data.save([
        this.#data.put("change", { ...change, state: "conflict" }),
      ]);
  }

  // --- The list that waited before this layer ------------------------------

  /** `true` once the progress is in this queue and may leave the old list. */
  takeProgressOver(
    operationId: string,
    body: Readonly<Schemas["ApplyReadingProgressOperationRequest"]>,
    readingId: string,
    createdAt: number,
  ): Promise<boolean> {
    return this.#alone(async () => {
      if (this.#data.get("change", operationId) !== undefined) return true;
      const route = this.#changes.find(
        ({ operation }) => operation === "applySyncReadingProgress",
      );
      if (route === undefined) return false;
      const at = new Date(createdAt).toISOString();
      const { id } = await this.#carryOut(
        route,
        { operation: operationId },
        JSON.stringify({ ...body, observedAt: body.observedAt ?? at }),
        { id: operationId, createdAt: at },
      );
      // The phone does not know the reading yet; the server will.
      if (id === null)
        await this.#data.save([
          this.#data.put("change", {
            id: operationId,
            operation: "applySyncReadingProgress",
            about: [aboutReading(readingId)],
            title: this.#data.readingTitle(readingId),
            method: "PUT",
            path: `/sync/operations/${operationId}/reading-progress`,
            body: { ...body, observedAt: body.observedAt ?? at },
            createdAt: at,
            state: "waiting",
            attempts: 0,
            nextAttemptAt: at,
            refusal: null,
            before: [],
            after: [],
          }),
        ]);
      this.#changed();
      return true;
    }).then((taken) => {
      void this.#send(true);
      return taken;
    });
  }

  // --- Keeping fresh -------------------------------------------------------

  async #refreshWhenOld() {
    const syncedAt = this.#data.get("sync", SYNC)?.syncedAt;
    if (
      syncedAt === undefined ||
      this.#now().getTime() - Date.parse(syncedAt) > FRESH_FOR
    )
      await this.#refresh();
  }

  /** The list of readings, and everything about the open ones. */
  async #refresh(): Promise<void> {
    try {
      let cursor: string | null = null;
      const open: string[] = [];
      for (let page = 0; page < 40; page += 1) {
        const version = this.#version;
        const query: string =
          cursor === null ? "" : `&cursor=${encodeURIComponent(cursor)}`;
        const response = await this.#tell("GET", `/readings?limit=50${query}`);
        if (!response.ok) return;
        const list = (await response.json()) as Schemas["ReadingListResponse"];
        open.push(
          ...list.items
            .filter(({ currentAttempt }) => currentAttempt !== null)
            .map(({ id }) => id),
        );
        await this.#alone(async () => {
          if (version === this.#version)
            await this.#data.save(this.#absorber.list(list.items));
        });
        cursor = list.nextCursor;
        if (cursor === null) break;
      }
      for (const id of open)
        if (this.#data.get("reading", id) === undefined)
          await this.#refetch(aboutReading(id));
        else await this.#refetchSessions(id);
      await this.#alone(() =>
        this.#data.save([
          this.#data.put("sync", {
            id: SYNC,
            syncedAt: this.#now().toISOString(),
          }),
        ]),
      );
    } catch {
      // Being fresh is a help, not a need: the next start tries again.
    }
  }

  async #refetch(about: string): Promise<void> {
    const [kind, id = ""] = about.split(" ");
    if (
      kind !== "reading" ||
      !this.#maySend ||
      this.#data.all("change").some((change) => change.about.includes(about))
    )
      return;
    try {
      const version = this.#version;
      const reading = await this.#fetchReading(id);
      if (reading === null) return;
      await this.#alone(async () => {
        if (version === this.#version)
          await this.#data.save(this.#absorber.reading(reading));
      });
      await this.#refetchSessions(id);
    } catch {
      // The next question or start brings it.
    }
  }

  async #refetchSessions(readingId: string) {
    const version = this.#version;
    const response = await this.#tell(
      "GET",
      `/reading-sessions?limit=50&readingId=${readingId}`,
    );
    if (!response.ok) return;
    const list =
      (await response.json()) as Schemas["ReadingSessionListResponse"];
    await this.#alone(async () => {
      if (version === this.#version)
        await this.#data.save(
          this.#absorber.sessions(list, {
            readingId,
            trashed: false,
            isWhole: list.nextCursor === null,
          }),
        );
    });
  }

  // --- One at a time -------------------------------------------------------

  #changed() {
    this.#version += 1;
    this.#announce();
  }

  /** What the screens show may be another one now. */
  askAgain = (): void => {
    this.#decisions += 1;
    this.#announce();
  };

  #announce() {
    for (const listener of this.#listeners) listener();
  }

  async #renew() {
    if (!this.#isStale) return;
    await this.#alone(() => Promise.resolve());
  }

  #alone<T>(work: () => Promise<T>): Promise<T> {
    const result = this.#last.then(() =>
      this.#exclusively(async () => {
        if (this.#isStale) {
          this.#isStale = false;
          await this.#data.load();
          this.#version += 1;
        }
        return work();
      }),
    );
    this.#last = result.catch(() => undefined);
    return result;
  }
}

/** The server keeps the pictures, so the rules never ask for one here. */
const withoutPictures = (store: RecordStore): LocalStore => {
  const none = () => Promise.reject(new Error("There are no pictures here."));
  return {
    load: () => store.load(),
    commit: (changes) => store.commit(changes),
    replaceAll: none,
    writePicture: none,
    readPicture: none,
    deletePicture: none,
  };
};

function routeOf(
  routes: readonly Route[],
  method: string,
  path: string,
): Route {
  const found = routes.find(
    (route) => route.method === method && route.path === path,
  );
  if (found === undefined) throw new Error(`No rule for ${method} ${path}.`);
  return found;
}

const isAfter = (change: StoredChange) => (other: StoredChange) =>
  other.id !== change.id && other.createdAt >= change.createdAt;

/** The later changes that build on this one, directly or through another. */
function followersOf(
  change: StoredChange,
  later: readonly StoredChange[],
): StoredChange[] {
  const about = new Set(change.about.filter(isOwn(change)));
  const followers: StoredChange[] = [];
  for (const other of later)
    if (other.about.some((known) => about.has(known))) {
      followers.push(other);
      for (const known of other.about.filter(isOwn(other))) about.add(known);
    }
  return followers;
}

/** A session belongs to a reading, but changing it changes only the session. */
const isOwn = (change: StoredChange) => (about: string) =>
  !about.startsWith("reading") ||
  !change.about.some((known) => known.startsWith("session"));

/** The records as they were before these changes, which leave the queue. */
const takenBack = (changes: readonly StoredChange[]): LocalChange[] => [
  ...[...changes].reverse().flatMap(({ before }) => before),
  ...changes.map(({ id }) => ({
    collection: "change" as const,
    id,
    body: null,
  })),
];

const idIn = (change: StoredChange, kind: "reading" | "session") =>
  change.about.find((known) => known.startsWith(`${kind} `))?.split(" ")[1];

/** The errors that mean that nobody answered. */
const isSilence = (error: unknown) => error instanceof TypeError;

const after = (milliseconds: number) =>
  new Promise<"silent">((resolve) => {
    setTimeout(() => {
      resolve("silent");
    }, milliseconds);
  });
