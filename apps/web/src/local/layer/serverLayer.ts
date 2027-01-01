import { createUuidV7 } from "../../offline/uuidV7";
import { json, match, problem, type Call, type Route } from "../http";
import {
  LocalData,
  type Schemas,
  type Said,
  type StoredChange,
  type StoredNote,
  type StoredSession,
} from "../localData";
import type {
  LocalChange,
  LocalCollection,
  LocalStore,
  RecordStore,
} from "../localStore";
import { readingRoutes } from "../reading";
import { finishedIn, goalRoutes } from "../goals";
import { noteRoutes } from "../notes";
import { InvalidRequest, isId } from "../rules";
import { beyond, earlier, ServerClock, taken } from "../serverClock";
import { sessionRoutes } from "../sessions";
import { createToRead } from "../toRead";
import { Absorber } from "./absorb";
import {
  ABOUT_LIST,
  aboutReading,
  aboutSession,
  asFinishedSession,
  coveredChanges,
  coveredQuestions,
  LIST_RECORDS,
  recordIn,
  type Outgoing,
} from "./outgoing";

const ROOT = "/api/v1";
/** How long a question may take when the phone knows the answer too. */
const PATIENCE = 4_000;
const FIRST_DELAY = 2_000;
const LONGEST_DELAY = 5 * 60_000;
const FRESH_FOR = 15 * 60_000;
/** When the readings, the notes and the list were last fetched whole. */
const SYNC = "00000000-0000-7000-8000-000000000001";
const SYNC_NOTES = "00000000-0000-7000-8000-000000000002";
const SYNC_LIST = "00000000-0000-7000-8000-000000000003";
/** When nothing waited and the server had just answered. */
const IN_STEP = "00000000-0000-7000-8000-000000000004";

type Remote = typeof globalThis.fetch;

type Question = Route & {
  readonly touchedBy: readonly string[];
};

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
  /** In a conflict: nobody changed the same, the server just did not take it. */
  readonly isRefused: boolean;
  /** Later changes to the same record; they go with it. */
  readonly followers: number;
  /** What somebody noted, and what everybody else sees. */
  readonly place: Said | null;
  readonly placeThere: Said | null;
}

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
  readonly #questions: readonly Question[];
  readonly #changes: readonly ChangeRoute[];
  readonly #listeners = new Set<() => void>();
  /** The server's word on changes somebody still waits for. */
  readonly #answers = new Map<string, Response>();
  /** The changes whose screen still waits for the server's answer. */
  readonly #awaited = new Set<string>();
  #decisions = 0;
  /**
   * Ids the server replaced by its own. A screen that was opened before that
   * still says the old one.
   */
  readonly #renamed = new Map<string, string>();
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
    const toRead = createToRead(this.#data);
    const routes = [
      ...readingRoutes(this.#data, toRead.onFinished),
      ...sessionRoutes(this.#data),
      ...noteRoutes(this.#data),
      ...goalRoutes(this.#data, (year) => this.#finishedIn(year)),
      ...toRead.routes,
    ];
    this.#questions = coveredQuestions.map(({ path, touchedBy }) => ({
      ...routeOf(routes, "GET", path),
      touchedBy,
    }));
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
      isRefused:
        change.state === "conflict" &&
        change.refusal?.startsWith("409") === false,
      followers: followersOf(change, changes.slice(index + 1)).length,
      ...this.#placesOf(change),
    }));
  }

  /** When the phone and the server last had the same; `null` if never. */
  get inStepAt(): string | null {
    return this.#data.get("sync", IN_STEP)?.syncedAt ?? null;
  }

  /** Sends what waits and fetches everything once more, whatever is due. */
  async tryNow(): Promise<void> {
    this.#failures = 0;
    await Promise.race([this.#send(true), after(PATIENCE)]);
    await this.#refreshWhenOld(0);
  }

  /** How often somebody decided what counts; screens ask again then. */
  get decisions(): number {
    return this.#decisions;
  }

  #placesOf(change: StoredChange) {
    return { place: saidIn(change), placeThere: change.placeThere ?? null };
  }

  /** What the server counted, and what the changes add that it has not got. */
  #finishedIn(year: number): number {
    return this.#data
      .all("change")
      .reduce(
        (count, change) => count + finishedBy(change, year),
        this.#data.goalOf(year)?.counted ?? 0,
      );
  }

  /** Something changed for the better: try again at once. */
  hurry = (): void => {
    this.#failures = 0;
    void this.#send(true);
  };

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    const request = await this.#withNewIds(new Request(input, init));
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

  async #withNewIds(request: Request): Promise<Request> {
    if (this.#renamed.size === 0) return request;
    const renamed = (text: string) => {
      let now = text;
      for (const [from, to] of this.#renamed) now = now.replaceAll(from, to);
      return now;
    };
    const { method, headers, signal } = request;
    const text = await request.clone().text();
    return new Request(renamed(request.url), {
      method,
      headers,
      signal,
      ...(text === "" ? {} : { body: renamed(text) }),
    });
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

  async #ask(request: Request, route: Question, call: Call): Promise<Response> {
    request.signal.throwIfAborted();
    if (route.path === "/reading-states") return this.#states(request, route);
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
    // Something in front of the server, such as a tunnel, says it is away.
    const isAway = first.status >= 502;
    if (!isAway && (!first.ok || !this.#isTouched(route, call))) return first;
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
    if (route.path === "/reading-goals/:year")
      return this.#data.goalOf(Number(path.year))?.counted !== undefined;
    const sync = route.path.startsWith("/to-read")
      ? SYNC_LIST
      : route.path.endsWith("/reading-notes")
        ? SYNC_NOTES
        : SYNC;
    return this.#data.get("sync", sync) !== undefined;
  }

  /** The server does not know yet what a waiting change makes of this. */
  #isTouched({ touchedBy }: Question, { path }: Call): boolean {
    const reading = this.#data.get("reading", path.reading);
    return this.#data.all("change").some(({ about }) =>
      about.some((known) => {
        const [kind = "", id] = known.split(" ");
        return (
          touchedBy.includes(kind) &&
          (path.reading === undefined ||
            id === path.reading ||
            id === reading?.workId)
        );
      }),
    );
  }

  /** The works that were changed here as the phone has them, no others. */
  async #states(request: Request, route: Question): Promise<Response> {
    const response = await this.#toServer(request);
    const changed = new Map<string, "rating" | "reading">();
    for (const { about } of this.#data.all("change"))
      for (const known of about) {
        const [kind, id = ""] = known.split(" ");
        const workId = this.#data.get("reading", id)?.workId;
        if (kind === "reading" && workId !== undefined)
          changed.set(workId, kind);
        if (kind === "rating" && !changed.has(id)) changed.set(id, kind);
      }
    const asked = new URL(request.url).searchParams.get("workIds") ?? "";
    const mine = asked.split(",").filter((workId) => changed.has(workId));
    if (!response.ok || mine.length === 0) return response;
    type States = Schemas["ReadingStateListResponse"];
    const own = (await (
      await this.#answer(route, {
        path: {},
        query: new URLSearchParams({ workIds: mine.join(",") }),
        request,
      })
    ).json()) as States;
    const theirs = (await response.json()) as States;
    const unread = {
      readingId: null,
      currentStatus: null,
      hasCompleted: false,
    };
    return json({
      items: [
        ...theirs.items.filter(({ workId }) => !changed.has(workId)),
        ...mine.flatMap((workId) => {
          const here = own.items.find((item) => item.workId === workId);
          if (changed.get(workId) === "reading") return here ?? [];
          // The phone may know of this reading only that it is there.
          const there = theirs.items.find((item) => item.workId === workId);
          const rating = here?.rating ?? null;
          return there === undefined && rating === null
            ? []
            : { ...unread, ...there, workId, rating };
        }),
      ],
    } satisfies States);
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
      await this.#data.save(this.#told(path, searchParams, body));
    });
  }

  /** The records that the answer to a question tells of. */
  #told(path: string, query: URLSearchParams, body: unknown): LocalChange[] {
    const work = /^\/works\/([^/]+)\/reading-notes$/u.exec(path)?.[1];
    if (work !== undefined)
      return this.#absorber.notesOf(work, body as Schemas["BookNotesResponse"]);
    if (path.startsWith("/reading-goals/"))
      return this.#absorber.goal(body as Schemas["YearlyGoalResponse"]);
    switch (path) {
      case "/readings":
        return this.#absorber.list(
          (body as Schemas["ReadingListResponse"]).items,
        );
      case "/reading-sessions": {
        const list = body as Schemas["ReadingSessionListResponse"];
        return this.#absorber.sessions(list, {
          readingId: query.get("readingId"),
          trashed: query.get("trashed") === "true",
          isWhole: !query.has("cursor") && list.nextCursor === null,
        });
      }
      case "/reading-notes":
        return this.#absorber.notes(
          (body as Schemas["ReadingNoteListResponse"]).items,
        );
      case "/reading-states":
        return [];
      case "/to-read":
        return this.#absorber.wanted(body as Schemas["ToReadListResponse"]);
      case "/to-read/works":
        return this.#absorber.takenOff(body as Schemas["ToReadWorksResponse"]);
      default:
        return this.#absorber.reading(body as Schemas["ReadingDetailResponse"]);
    }
  }

  // --- Changes -------------------------------------------------------------

  async #change(
    request: Request,
    route: ChangeRoute,
    call: Call,
  ): Promise<Response> {
    request.signal.throwIfAborted();
    const text =
      request.method === "DELETE"
        ? JSON.stringify(Object.fromEntries(call.query))
        : await request.clone().text();
    const key = request.headers.get("Idempotency-Key")?.toLowerCase();
    const done = await this.#alone(() =>
      this.#carryOut(route, call.path, text, isId(key) ? { id: key } : {}),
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
      } else if (response.ok) void this.#refreshAfter(route.operation);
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
    const body = JSON.parse(text) as Record<string, unknown>;
    const changeId = given.id ?? path.operation ?? createUuidV7();
    const call = {
      path,
      // What a request without a body says stands in its address.
      query: new URLSearchParams(
        route.method === "DELETE" ? asQuery(body) : undefined,
      ),
      request: new Request(`${this.#origin}${ROOT}`, {
        method: "POST",
        headers: { "Idempotency-Key": changeId },
        body: text,
      }),
    };
    // Finishing a book also takes it off the list. That is the server's doing:
    // it is not taken back with the change but asked for afterwards.
    const isOwn = ({ collection }: LocalChange) =>
      route.path.startsWith("/to-read") || !LIST_RECORDS.includes(collection);
    const made: { id: string | null } = { id: null };
    this.#data.alsoSave = (changes) => {
      const after = changes.filter(isOwn).map((change) => ({ ...change }));
      const before = after.map(({ collection, id: recordId }) =>
        this.#snapshot(collection, recordId),
      );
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
          title: this.#titleOf(outgoing, [...after, ...before]),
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

  /** What the change is about, in the words of its reader. */
  #titleOf(
    { about, path, body }: Outgoing,
    records: readonly LocalChange[],
  ): string | null {
    for (const known of about) {
      const [kind, id = ""] = known.split(" ");
      if (kind === "reading") return this.#data.readingTitle(id);
      if (kind === "rating") return this.#data.titleOfWork(id) ?? null;
      if (kind === "note") return recordIn(records, "note")?.title ?? null;
      if (kind === "goal") return id;
      if (known === ABOUT_LIST) {
        const entry = this.#data.get("wanted", path.split("/")[3]);
        const added = typeof body?.title === "string" ? body.title : null;
        return (
          entry?.title ?? added ?? recordIn(records, "wanted")?.title ?? null
        );
      }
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
    let hasSent = false;
    for (;;) {
      await this.#renew();
      const change = this.#next();
      if (change === undefined || !this.#maySend) {
        if (hasSent) await this.#noteInStep().catch(() => undefined);
        return;
      }
      try {
        await this.#sendOne(change);
        hasSent = true;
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
    key?: string,
  ): Promise<Response> {
    let response: Response;
    const inAddress = method === "DELETE" && body != null;
    try {
      response = await Promise.race([
        this.#toServer(
          new Request(
            `${this.#origin}${ROOT}${path}${inAddress ? `?${new URLSearchParams(asQuery(body)).toString()}` : ""}`,
            {
              method,
              ...(body === undefined || body === null || inAddress
                ? {}
                : {
                    body: JSON.stringify(body),
                    headers: {
                      "Content-Type": "application/json",
                      ...(key === undefined ? {} : { "Idempotency-Key": key }),
                    },
                  }),
            },
          ),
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
    const response = await this.#tell(
      change.method,
      change.path,
      change.body,
      change.operation === "addToReadEntry" ? change.id : undefined,
    );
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
        await this.#data.save([gone, ...this.#counted(change)]);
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
      } else if (change.operation === "addToReadEntry") {
        const { entry } = body as unknown as Schemas["ToReadChangeResponse"];
        const added = change.before.find(
          (record) => record.collection === "wanted" && record.body === null,
        );
        await this.#data.save([
          gone,
          { collection: "request", id: change.id, body: null },
        ]);
        await this.#rename(added?.id, entry.id);
      } else {
        await this.#data.save([gone, ...this.#counted(change)]);
        await this.#data.save(this.#said(change, body));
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
    if (isFinish(change)) await this.#refetchList();
  }

  /** The server counts what this change finished, so the phone stops to. */
  #counted(change: StoredChange): LocalChange[] {
    return this.#data.all("goal").flatMap((goal) => {
      const more = finishedBy(change, goal.year);
      return goal.counted === undefined || more === 0
        ? []
        : [this.#data.put("goal", { ...goal, counted: goal.counted + more })];
    });
  }

  /** What the server answers to a change of a single record. */
  #said(change: StoredChange, body: unknown): LocalChange[] {
    switch (change.operation) {
      case "setWorkRating":
        return this.#absorber.rating(
          change.path.split("/")[2] ?? "",
          body as Schemas["WorkRatingResponse"],
        );
      case "setReadingNote":
        return this.#absorber.note(body as Schemas["ReadingNoteResponse"]);
      case "setYearlyReadingGoal":
        return this.#absorber.goal(body as Schemas["YearlyGoalResponse"]);
      default:
        return [];
    }
  }

  #isSessionTouched(id: string): boolean {
    return this.#data
      .all("change")
      .some(({ about }) => about.includes(aboutSession(id)));
  }

  /** An older server gives ids of its own; every record learns the new one. */
  async #rename(from: unknown, to: string | undefined) {
    if (typeof from !== "string" || to === undefined || from === to) return;
    this.#renamed.set(from, to);
    const collections = [
      "reading",
      "session",
      "row",
      "wanted",
      "change",
    ] as const;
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
      const moved = (
        name: "startedAt" | "endedAt",
        { ahead = this.#clock.difference }: StoredChange,
      ) => earlier({ [name]: finished[name] }, ahead);
      // Begun and ended in two steps, it arrives in one: one revision less.
      await this.#data.save([
        { collection: "change", id: stop.id, body: null },
        this.#data.put("change", {
          ...start,
          operation: "recordReadingSession",
          path: "/reading-sessions/completed",
          body: {
            ...finished,
            ...moved("startedAt", start),
            ...moved("endedAt", stop),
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
    const isStart = operation === "startReadingSession";
    const session = this.#data.get(
      "session",
      isStart ? String(body.sessionId) : change.path.split("/")[2],
    );
    if (isStart) {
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
    const written = Date.parse(String(body.endedAt));
    const end = Math.max(
      written - ahead - (session?.lag ?? 0),
      Date.parse(session?.startedAt ?? "") || 0,
    );
    return end === written
      ? change
      : this.#retime(change, earlier(body, written - end));
  }

  /** Kept before it is sent, so that after a lost answer the same goes again. */
  async #retime(
    change: StoredChange,
    body: Readonly<Record<string, unknown>>,
  ): Promise<StoredChange> {
    const retimed: StoredChange = { ...change, isMoved: true, body };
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
      const moved = await this.#retime(change, taken(change.body ?? {}, by));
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
      // As it was sent: null stands for the present of the server.
      const { endedAt: end = wanted.endedAt } = (change.body ??
        {}) as Partial<StoredSession>;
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
            (end === null ||
              Date.parse(found.endedAt ?? "") === Date.parse(end))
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
    else if (saidIn(change) !== null)
      await this.#learnPlaceThere(change).catch(() => undefined);
  }

  /** The person has to see what is there to say which one counts. */
  async #learnPlaceThere(refused: StoredChange) {
    const { id, about, body } = refused;
    // As if nothing waited: what the server has, whatever waits here.
    const untouched = new Absorber(this.#data, () => false);
    const present = await this.#present(about[0] ?? "", refused, untouched);
    const records = present?.() ?? [];
    const attempt = recordIn(records, "reading")?.attempts.find(
      (known) => known.id === body?.readingAttemptId,
    );
    const rating = recordIn(records, "rating");
    const goal = recordIn(records, "goal");
    const note = recordIn(records, "note");
    const progress = attempt?.progress.at(-1);
    const placeThere: Said | undefined =
      progress !== undefined
        ? { unit: progress.unit, value: progress.value }
        : rating !== undefined
          ? { unit: "Stars", value: rating.quarterStars / 4 }
          : goal?.target != null
            ? { unit: "Books", value: goal.target }
            : note !== undefined
              ? wordsOf(note)
              : undefined;
    if (placeThere === undefined) return;
    await this.#alone(async () => {
      const change = this.#data.get("change", id);
      if (change === undefined) return;
      await this.#data.save([
        this.#data.put("change", { ...change, placeThere }),
      ]);
      this.#announce();
    });
  }

  /**
   * The server's present record, to be learned once the changes about it are
   * taken back; `null` when it is gone.
   */
  async #present(
    about: string,
    change: StoredChange,
    absorber: Absorber,
  ): Promise<(() => LocalChange[]) | null> {
    const [kind, id = ""] = about.split(" ");
    const ask = async <T>(question: string) => {
      const response = await this.#tell("GET", question);
      if (!response.ok) throw new Unanswered();
      return (await response.json()) as T;
    };
    switch (kind) {
      case "reading": {
        const reading = await this.#fetchReading(id);
        return reading === null ? null : () => absorber.reading(reading);
      }
      case "session": {
        const readingId = idIn(change, "reading");
        const { active, items } = await ask<
          Schemas["ReadingSessionListResponse"]
        >(
          `/reading-sessions?limit=50${readingId === undefined ? "" : `&readingId=${readingId}`}`,
        );
        const theirs = [active, ...items].find((session) => session?.id === id);
        return theirs == null
          ? null
          : () => [this.#data.put("session", absorber.session(theirs))];
      }
      case "rating": {
        const { items } = await ask<Schemas["ReadingStateListResponse"]>(
          `/reading-states?workIds=${id}`,
        );
        return () => absorber.rating(id, items[0]?.rating);
      }
      case "note": {
        const mine = recordIn([...change.after, ...change.before], "note");
        const { items } = await ask<Schemas["BookNotesResponse"]>(
          `/works/${mine?.workId ?? ""}/reading-notes`,
        );
        const theirs = items.find((note) => note.id === id);
        return () =>
          theirs === undefined
            ? [{ collection: "note", id, body: null }]
            : absorber.note(theirs);
      }
      case "goal": {
        const goal = await ask<Schemas["YearlyGoalResponse"]>(
          `/reading-goals/${id}`,
        );
        return () => absorber.goal(goal);
      }
      default: {
        const list = await ask<Schemas["ToReadListResponse"]>("/to-read");
        return () => absorber.wanted(list);
      }
    }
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
    if (isFinish(change)) await this.#refetchList();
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
    try {
      const present: (() => LocalChange[])[] = [];
      for (const about of change.about) {
        const record = await this.#present(about, change, this.#absorber);
        if (record === null) return false;
        present.push(record);
      }
      await this.#alone(async () => {
        const all = [change, ...followers];
        await this.#data.together(async () => {
          // Back to before the first of them. What they made would otherwise
          // look as if it had been done already, and never be sent.
          await this.#data.save(takenBack(all));
          for (const record of present) await this.#data.save(record());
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

  /** The revision of the record a change is made on; none for a new one. */
  #revisionOf(
    path: Readonly<Record<string, string>>,
    { body }: StoredChange,
  ): number | undefined {
    if (path.session !== undefined)
      return this.#data.get("session", path.session)?.revision;
    if (path.work !== undefined)
      return this.#data.get("rating", path.work)?.revision;
    if (path.note !== undefined)
      return this.#data.get("note", path.note)?.revision;
    if (path.year !== undefined)
      return this.#data.goalOf(Number(path.year))?.revision ?? undefined;
    if (path.entry !== undefined)
      return this.#data.get("wanted", path.entry)?.revision;
    const attemptId = path.attempt ?? body?.readingAttemptId;
    return this.#data
      .all("reading")
      .flatMap(({ attempts }) => attempts)
      .find(({ id }) => id === attemptId)?.revision;
  }

  /** One change once more, on the record as it is now. */
  async #repeat(change: StoredChange) {
    const found = this.#changes.find(
      ({ operation }) => operation === change.operation,
    );
    if (found === undefined) return;
    const path = match(found.path, change.path) ?? {};
    const revision = this.#revisionOf(path, change);
    // Somebody took it away already, which is all this one wanted.
    if (revision === undefined && found.method === "DELETE") return;
    // A first rating, note or goal may have named no revision at all.
    const namesRevision =
      (change.body !== null && "expectedRevision" in change.body) ||
      (path.work ?? path.note ?? path.year) !== undefined;
    const body = {
      ...change.body,
      ...(namesRevision ? { expectedRevision: revision ?? null } : {}),
      ...(change.operation === "moveToReadEntry"
        ? { expectedListRevision: this.#data.all("list")[0]?.revision ?? 0 }
        : {}),
    };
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

  async #refreshWhenOld(freshFor = FRESH_FOR) {
    const startedAt = this.#now().getTime();
    const isOld = (sync: string) => {
      const syncedAt = this.#data.get("sync", sync)?.syncedAt;
      return (
        syncedAt === undefined || startedAt - Date.parse(syncedAt) >= freshFor
      );
    };
    if (isOld(SYNC)) await this.#refresh();
    if (isOld(SYNC_LIST)) await this.#refetchList();
    if (isOld(SYNC_NOTES)) {
      await this.#refreshNotes();
      await this.#refreshGoals();
    }
    const syncedAt = this.#data.get("sync", SYNC)?.syncedAt;
    if (syncedAt !== undefined && Date.parse(syncedAt) >= startedAt)
      await this.#noteInStep().catch(() => undefined);
  }

  /** The server has just answered: if nothing waits, both have the same. */
  async #noteInStep() {
    await this.#alone(async () => {
      if (this.#data.all("change").length > 0) return;
      await this.#data.save([this.#synced(IN_STEP)]);
      this.#announce();
    });
  }

  /** After a change that only the server could make. */
  async #refreshAfter(operation: StoredChange["operation"]) {
    if (operation === "setReadingNote") await this.#refreshNotes();
    else if (operation.includes("ToRead")) await this.#refetchList();
    else if (!operation.includes("Rating") && !operation.includes("Goal"))
      await this.#refresh();
  }

  #synced = (id: string) =>
    this.#data.put("sync", { id, syncedAt: this.#now().toISOString() });

  /** The list of books to read, and what finishing took off it. */
  async #refetchList() {
    if (!this.#maySend) return;
    try {
      const version = this.#version;
      // First what was taken off: the list alone would only miss it.
      const works = await this.#tell("GET", "/to-read/works");
      const list = await this.#tell("GET", "/to-read");
      if (!works.ok || !list.ok) return;
      const off = (await works.json()) as Schemas["ToReadWorksResponse"];
      const wanted = (await list.json()) as Schemas["ToReadListResponse"];
      await this.#alone(async () => {
        if (version !== this.#version) return;
        await this.#data.save(this.#absorber.takenOff(off));
        await this.#data.save([
          ...this.#absorber.wanted(wanted),
          this.#synced(SYNC_LIST),
        ]);
      });
    } catch {
      // The next question or start brings it.
    }
  }

  /** Every note: any of them may be searched for without a connection. */
  async #refreshNotes() {
    try {
      const version = this.#version;
      const shown = new Set<string>();
      let cursor: string | null = null;
      do {
        const query: string =
          cursor === null ? "" : `&cursor=${encodeURIComponent(cursor)}`;
        const response = await this.#tell(
          "GET",
          `/reading-notes?limit=50${query}`,
        );
        if (!response.ok) return;
        const page =
          (await response.json()) as Schemas["ReadingNoteListResponse"];
        for (const { note } of page.items) shown.add(note.id);
        cursor = page.nextCursor;
        // A note written meanwhile may stand on a page that was here before.
        const isWhole = cursor === null && version === this.#version;
        await this.#alone(() =>
          this.#data.save([
            ...this.#absorber.notes(page.items),
            ...(isWhole
              ? [
                  ...this.#absorber.notesWithout(shown),
                  this.#synced(SYNC_NOTES),
                ]
              : []),
          ]),
        );
      } while (cursor !== null);
    } catch {
      // The next start tries again.
    }
  }

  /** This year's goal, and in December the one of the year to come. */
  async #refreshGoals() {
    const now = this.#now();
    const year = now.getFullYear();
    for (const wanted of now.getMonth() === 11 ? [year, year + 1] : [year])
      try {
        const version = this.#version;
        const response = await this.#tell(
          "GET",
          `/reading-goals/${wanted.toString()}`,
        );
        if (!response.ok) return;
        const goal = (await response.json()) as Schemas["YearlyGoalResponse"];
        await this.#alone(async () => {
          if (version === this.#version)
            await this.#data.save(this.#absorber.goal(goal));
        });
      } catch {
        return;
      }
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
    if (about === ABOUT_LIST) return this.#refetchList();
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

/** What a change says, for changes that say one thing. */
function saidIn({ operation, body }: StoredChange): Said | null {
  switch (body === null ? null : operation) {
    case "applySyncReadingProgress": {
      const { unit, value } = body as unknown as Said;
      return { unit, value };
    }
    case "setWorkRating":
      return { unit: "Stars", value: Number(body?.stars) };
    case "setYearlyReadingGoal":
      return { unit: "Books", value: Number(body?.targetBooks) };
    case "setReadingNote":
      return wordsOf(body as Pick<StoredNote, "quote" | "text">);
    default:
      return null;
  }
}

/** Enough of a note to tell it from another one. */
function wordsOf({ quote, text }: Pick<StoredNote, "quote" | "text">): Said {
  const words = Array.from([quote, text].filter(Boolean).join(" — "));
  return {
    unit: "Words",
    value:
      words.length > 160 ? `${words.slice(0, 160).join("")}…` : words.join(""),
  };
}

/** How many more books were finished in a year through this change. */
const finishedBy = ({ before, after }: StoredChange, year: number) =>
  finishedIn(year, recordIn(after, "reading")) -
  finishedIn(year, recordIn(before, "reading"));

/** Finishing takes a book off the list of books to read. */
const isFinish = ({ operation, body }: StoredChange) =>
  (operation === "changeReadingStatus" || operation === "startReading") &&
  body?.status === "Completed";

const asQuery = (body: Readonly<Record<string, unknown>>) =>
  Object.fromEntries(
    Object.entries(body).map(([name, value]) => [name, String(value)]),
  );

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
