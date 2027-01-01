import { afterEach, expect, it, vi } from "vitest";

import { LocalBackend } from "../localBackend";
import type { LocalChange } from "../localStore";
import { createMemoryDisk, createMemoryStore } from "../localStore";
import { askerOf, fillPhone } from "../test/phoneBooks";
import { Mover, type MoveServer } from "./mover";

const ORIGIN = "https://server.test";
const PICTURE = { blob: new Blob(["a picture"]), width: 300, height: 450 };

type Body = Readonly<Record<string, unknown>>;
type Named = { readonly id: string; readonly revision: number };

/**
 * The phone's own rules stand in for the server: they are proven equal to it.
 * What only a server has is made up here, as strict as the real one.
 */
class Server {
  /** How many more requests are answered before the line goes dead. */
  left = Infinity;
  /** The request arrives, but its answer does not. */
  losesNext = false;
  isSignedOut = false;
  asked = 0;
  readonly #marked = new Set<string>();
  readonly backend: LocalBackend;

  constructor(backend: LocalBackend) {
    this.backend = backend;
  }

  static async start() {
    const backend = await LocalBackend.open(
      createMemoryStore(createMemoryDisk()),
    );
    await backend.begin();
    return new Server(backend);
  }

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    if (this.left <= 0) throw new TypeError("Failed to fetch");
    this.left -= 1;
    this.asked += 1;
    if (this.isSignedOut) return new Response("{}", { status: 401 });
    const answer = await this.#answer(new Request(input, init));
    if (this.losesNext) {
      this.losesNext = false;
      throw new TypeError("Failed to fetch");
    }
    return answer;
  };

  async #answer(request: Request): Promise<Response> {
    const { data } = this.backend;
    const path = new URL(request.url).pathname.slice("/api/v1".length);
    const [, root, id = "", what, ...rest] = path.split("/");
    if (root === "readings" && what === "times") {
      const reading = data.get("reading", id);
      if (reading === undefined) return new Response("{}", { status: 404 });
      await data.save([
        data.put("reading", {
          ...reading,
          ...((await request.json()) as Body),
        }),
      ]);
      return this.backend.fetch(`${ORIGIN}/api/v1/readings/${id}`);
    }
    if (what === "take-back")
      return this.#takeBack(
        id,
        (await request.json()) as Body,
        rest[0] === "preview",
      );
    // Pictures cannot be drawn here, so an upload is written down as it comes.
    if (
      rest[1] === "cover" &&
      rest[2] !== "design" &&
      request.method === "PUT"
    ) {
      const entry = rest[0] ?? "";
      const cover = data.get("cover", entry) ?? {
        id: entry,
        revision: 0,
        design: null,
        front: null,
        spine: null,
      };
      const expected = new URL(request.url).searchParams.get(
        "expectedRevision",
      );
      if (cover.revision !== Number(expected))
        return Response.json({ code: "x" }, { status: 409 });
      await data.save([
        data.put("cover", {
          ...cover,
          revision: cover.revision + 1,
          [rest[2] === "spine" ? "spine" : "front"]: {
            ...PICTURE,
            name: entry,
          },
        }),
      ]);
      return Response.json({ revision: cover.revision + 1 });
    }
    const body =
      request.method === "POST" && path === "/libraries"
        ? ((await request.clone().json()) as Body)
        : null;
    const answer = await this.backend.fetch(request);
    if (typeof body?.phoneCopyId === "string" && answer.ok)
      this.#marked.add(((await answer.clone().json()) as { id: string }).id);
    return answer;
  }

  async #takeBack(id: string, body: Body, isPreview: boolean) {
    const { data } = this.backend;
    if (data.get("library", id) === undefined)
      return Response.json({ code: "x" }, { status: 404 });
    if (!this.#marked.has(id))
      return Response.json({ code: "x" }, { status: 409 });
    const copied = (isPreview ? body : body.copied) as {
      readonly books: readonly (Body & { readonly copyId: string })[];
    };
    const gone: LocalChange[] = [];
    const kept: Body[] = [];
    for (const book of data.booksOf(id)) {
      const named = copied.books.find(({ copyId }) => copyId === book.id);
      const { workId, catalogEntryId } = book.edition;
      const reading = data.all("reading").find((one) => one.workId === workId);
      const sessions = data
        .all("session")
        .filter(
          ({ readingId }) => readingId !== null && readingId === reading?.id,
        );
      const notes = data.all("note").filter((note) => note.workId === workId);
      const entry = data
        .all("wanted")
        .find((one) => one.workId === workId && one.takenOffAt === null);
      const knows = (names: unknown, held: readonly Named[]) =>
        held.every((one) =>
          ((names ?? []) as readonly Named[]).some(
            (name) => name.id === one.id && name.revision === one.revision,
          ),
        );
      const isSame =
        named?.copyRevision === book.revision &&
        named.detailsRevision === book.edition.revision &&
        named.coverRevision ===
          (data.get("cover", catalogEntryId)?.revision ?? 0) &&
        [undefined, named.ratingRevision].includes(
          data.get("rating", workId)?.revision,
        ) &&
        knows(named.attempts, reading?.attempts ?? []) &&
        knows(named.sessions, sessions) &&
        knows(named.notes, notes) &&
        knows([named.toReadEntry ?? {}], entry === undefined ? [] : [entry]);
      if (!isSame) {
        kept.push({ title: book.edition.title, reason: "Details" });
        continue;
      }
      const drop = (
        collection: LocalChange["collection"],
        ids: readonly (string | undefined)[],
      ) => {
        for (const one of ids)
          if (one !== undefined) gone.push({ collection, id: one, body: null });
      };
      drop("book", [book.id]);
      drop("cover", [data.get("cover", catalogEntryId)?.id]);
      drop("rating", [data.get("rating", workId)?.id]);
      drop("reading", [reading?.id]);
      drop(
        "session",
        sessions.map((one) => one.id),
      );
      drop(
        "note",
        notes.map((one) => one.id),
      );
      drop("wanted", [entry?.id]);
    }
    if (kept.length === 0) {
      gone.push({ collection: "library", id, body: null });
      for (const place of data.all("location"))
        if (place.libraryId === id)
          gone.push({ collection: "location", id: place.id, body: null });
    }
    const outcome = {
      removes: {},
      removesLibrary: kept.length === 0,
      libraryStaysBecause: kept.length === 0 ? null : "Books",
      keptCount: kept.length,
      kept,
    };
    if (isPreview)
      return Response.json({ outcome, confirmationToken: String(gone.length) });
    if (body.confirmationToken !== String(gone.length))
      return Response.json({ code: "x" }, { status: 409 });
    await data.save(gone);
    return Response.json(outcome);
  }
}

const access = (server: Server): MoveServer => ({
  origin: ORIGIN,
  accountId: "somebody",
  username: "Somebody",
  fetch: server.fetch,
});

async function phoneWith(books = 20) {
  const disk = createMemoryDisk();
  const phone = await LocalBackend.open(createMemoryStore(disk));
  await fillPhone(phone, { books, picture: () => PICTURE });
  return { disk, phone };
}

const reached = (mover: Mover, kind: string, timeout = 20_000) =>
  vi.waitFor(
    () => {
      expect(mover.state.phase.kind).toBe(kind);
    },
    { timeout, interval: 5 },
  );

const comparisonOf = (mover: Mover) => {
  const { phase } = mover.state;
  if (phase.kind !== "compared") throw new Error(phase.kind);
  return phase.comparison;
};

/** Everything at the server, without IDs, times and revisions of its own. */
function contentOf({ data }: LocalBackend) {
  const titleOf = (workId: string | null) => data.titleOfWork(workId ?? "");
  const sorted = (items: readonly unknown[]) =>
    items.map((item) => JSON.stringify(item)).sort();
  return {
    books: sorted(
      data.all("book").map(({ edition, ...book }) => ({
        ...edition,
        catalogEntryId: 0,
        editionId: 0,
        workId: 0,
        revision: 0,
        state: book.state,
        note: book.note,
        binding: book.binding,
        hidden: book.hideFromPublic,
        library: data.get("library", book.libraryId)?.name,
        place: data.get("location", book.locationId)?.name,
        design: data.get("cover", edition.catalogEntryId)?.design ?? null,
        front: data.get("cover", edition.catalogEntryId)?.front != null,
        spine: data.get("cover", edition.catalogEntryId)?.spine != null,
      })),
    ),
    readings: sorted(
      data.all("reading").map((reading) => ({
        title: titleOf(reading.workId),
        createdAt: reading.createdAt,
        updatedAt: reading.updatedAt,
        attempts: sorted(
          reading.attempts.map((attempt) => [
            attempt.id,
            attempt.status,
            attempt.startedOn,
            attempt.finishedOn,
            attempt.finishedYear,
            attempt.trashedAt !== null,
            attempt.progress.map(({ value, unit, occurredAt }) => [
              value,
              unit,
              occurredAt,
            ]),
          ]),
        ),
      })),
    ),
    sessions: sorted(
      data
        .all("session")
        .map(({ id, readingId, startedAt, endedAt, note, trashedAt }) => [
          id,
          readingId,
          startedAt,
          endedAt,
          note,
          trashedAt !== null,
        ]),
    ),
    ratings: sorted(
      data
        .all("rating")
        .map(({ id, quarterStars }) => [titleOf(id), quarterStars]),
    ),
    notes: sorted(
      data
        .all("note")
        .map(({ id, workId, quote, text, page }) => [
          id,
          titleOf(workId),
          quote,
          text,
          page,
        ]),
    ),
    list: data
      .all("wanted")
      .filter(({ takenOffAt }) => takenOffAt === null)
      .sort((a, b) => a.position - b.position)
      .map(({ title, author, note }) => [title, author, note]),
    goals: data.all("goal").map(({ year, target }) => [year, target]),
  };
}

afterEach(() => {
  vi.useRealTimers();
});

it("brings everything over and then says that the counts are equal", async () => {
  const { phone } = await phoneWith(40);
  const server = await Server.start();
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  await mover.start(access(server), {});
  await reached(mover, "compared");
  const comparison = comparisonOf(mover);
  expect(comparison.missing).toEqual([]);
  expect(comparison.theirs).toEqual([]);
  expect(
    comparison.rows.every((row) => row.isRight && row.phone === row.server),
  ).toBe(true);
  expect(comparison.rows.map(({ what }) => what)).toEqual([
    "libraries",
    "books",
    "photos",
    "places",
    "readings",
    "sessions",
    "ratings",
    "notes",
    "toRead",
    "goals",
    "trash",
  ]);
  expect(contentOf(server.backend)).toEqual(contentOf(phone));
  expect(mover.state.records.done).toBe(mover.state.records.all);
  expect(mover.hasMoreToSend).toBe(false);

  expect(await mover.switchOver()).toBe(true);
  expect(phone.profile?.moved?.instanceOrigin).toBe(ORIGIN);
  expect(phone.data.all("sent")).toEqual([]);
  expect(phone.counts.books).toBe(40);
});

it("goes on wherever it broke off, and adds nothing twice", async () => {
  const { disk, phone } = await phoneWith(12);
  const before = contentOf(phone);
  const server = await Server.start();
  // The app is killed again and again: after a request that did not go out, and
  // after one whose answer was lost.
  let rounds = 0;
  for (let isDone = false; !isDone; rounds += 1) {
    const reopened = await LocalBackend.open(createMemoryStore(disk));
    const mover = new Mover(reopened, () => Promise.resolve(access(server)));
    server.left = 7 + (rounds % 5);
    if (rounds === 0) await mover.start(access(server), {});
    else mover.resume();
    if (rounds % 2 === 1) server.losesNext = true;
    await mover.settled();
    expect(["waiting", "compared"]).toContain(mover.state.phase.kind);
    expect(reopened.isHeld).toBe(false);
    if (mover.move?.state === "copied") isDone = true;
    mover.close();
  }
  expect(rounds).toBeGreaterThan(10);
  server.left = Infinity;
  const last = new Mover(await LocalBackend.open(createMemoryStore(disk)), () =>
    Promise.resolve(access(server)),
  );
  last.goOn();
  await reached(last, "compared");
  expect(comparisonOf(last).missing).toEqual([]);
  expect(comparisonOf(last).theirs).toEqual([]);
  expect(contentOf(server.backend)).toEqual(before);
});

it("sends what was changed while it was stopped", async () => {
  const { phone } = await phoneWith(20);
  const server = await Server.start();
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  await mover.start(access(server), {});
  await reached(mover, "compared");

  const ask = askerOf(phone.fetch);
  const books = phone.data.all("book");
  const book = (number: number) => {
    const found = books.find(({ edition }) =>
      edition.title.endsWith(number.toString().padStart(3, "0")),
    );
    if (found === undefined) throw new Error("No such book.");
    return {
      ...found,
      one: `/libraries/${found.libraryId}/copies/${found.id}`,
      entry: `/libraries/${found.libraryId}/catalog-entries/${found.edition.catalogEntryId}`,
      reading: phone.data
        .all("reading")
        .find(({ workId }) => workId === found.edition.workId),
    };
  };
  await ask("PUT", book(1).entry, {
    expectedRevision: 1,
    title: "Mended title",
    authors: ["Somebody else"],
  });
  // An archived book comes back, moves, and goes again.
  const archived = book(6);
  await ask("POST", `${archived.one}/restore`, { expectedRevision: 2 });
  await ask("PUT", archived.one, { expectedRevision: 3, note: "Lent" });
  await ask("POST", `${archived.one}/archive`, { expectedRevision: 4 });
  const open = book(2).reading?.attempts[0];
  await ask("PUT", `/reading-attempts/${open?.id ?? ""}/status`, {
    expectedRevision: open?.revision,
    status: "Completed",
    finishedOn: "2025-07-01",
  });
  const finished = book(7).reading?.attempts[0];
  await ask("POST", `/reading-attempts/${finished?.id ?? ""}/reopen`, {
    expectedRevision: finished?.revision,
  });
  const trashed = book(1).reading?.attempts[0];
  await ask("POST", `/reading-attempts/${trashed?.id ?? ""}/restore`, {
    expectedRevision: trashed?.revision,
  });
  await ask(
    "DELETE",
    `/work-ratings/${book(5).edition.workId}?expectedRevision=1`,
  );
  const note = phone.data.all("note")[0];
  await ask("DELETE", `/reading-notes/${note?.id ?? ""}?expectedRevision=1`);
  const list = await ask("GET", "/to-read");
  const entries = list.items as readonly { id: string }[];
  await ask("PUT", `/to-read/entries/${entries.at(-1)?.id ?? ""}/position`, {
    expectedListRevision: list.revision,
    afterEntryId: null,
  });
  expect(mover.hasMoreToSend).toBe(true);
  expect(await mover.switchOver()).toBe(false);

  const copying = new Promise<void>((resolve) => {
    mover.subscribe(() => {
      if (mover.state.phase.kind === "copying") resolve();
    });
  });
  mover.goOn();
  await copying;
  // Books can be looked at meanwhile, and nothing else.
  expect((await phone.fetch("https://localhost/api/v1/libraries")).ok).toBe(
    true,
  );
  await expect(
    ask("POST", "/to-read/entries", { title: "No" }),
  ).rejects.toThrow("phone.held");
  await mover.settled();
  expect(comparisonOf(mover).missing).toEqual([]);
  expect(contentOf(server.backend)).toEqual(contentOf(phone));
  await ask("POST", "/to-read/entries", { title: "Yes" });
});

it("keeps what somebody changed at the server", async () => {
  const { phone } = await phoneWith(10);
  const server = await Server.start();
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  await mover.start(access(server), {});
  await reached(mover, "compared");
  const there = askerOf(server.backend.fetch);
  const [rated] = server.backend.data.all("rating");
  await there("PUT", `/work-ratings/${rated?.id ?? ""}`, {
    stars: 5,
    expectedRevision: 1,
  });
  // The same book on the phone, so that both have something new to say.
  const title = server.backend.data.titleOfWork(rated?.id ?? "");
  const own = phone.data
    .all("rating")
    .find(({ id }) => phone.data.titleOfWork(id) === title);
  await askerOf(phone.fetch)("PUT", `/work-ratings/${own?.id ?? ""}`, {
    stars: 0.5,
    expectedRevision: 1,
  });
  mover.goOn();
  await mover.settled();
  expect(comparisonOf(mover).theirs).toHaveLength(1);
  expect(comparisonOf(mover).missing).toEqual([]);
  expect(server.backend.data.get("rating", rated?.id)?.quarterStars).toBe(20);
  expect(mover.hasMoreToSend).toBe(false);
});

it("takes back only its own, also in the middle", async () => {
  const server = await Server.start();
  await fillPhone(server.backend, { books: 6, goal: 12 });
  const before = contentOf(server.backend);
  const { phone } = await phoneWith(20);
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  server.left = 60;
  const year = String(new Date().getFullYear());
  await mover.start(access(server), { [year]: "phone" });
  await reached(mover, "waiting");
  server.left = Infinity;
  const plan = await mover.planTakeBack();
  expect(plan.libraries).toHaveLength(2);
  const result = await mover.takeBack(plan);
  expect(result).toEqual({ kept: [], keptCount: 0, stays: [] });
  expect(contentOf(server.backend)).toEqual(before);
  // Nor does it go on by itself after the time it would have waited.
  await new Promise((resolve) => setTimeout(resolve, 2_100));
  expect(contentOf(server.backend)).toEqual(before);
  expect(mover.move).toBeNull();
  expect(phone.counts.books).toBe(20);

  // And once more from the start, this time to the end.
  await mover.start(access(server), { [year]: "phone" });
  await reached(mover, "compared");
  expect(comparisonOf(mover).missing).toEqual([]);
  expect(server.backend.data.goalOf(Number(year))?.target).toBe(24);
  const [touched] = server.backend.data
    .all("book")
    .filter(({ edition }) => edition.title === "Uydurma Kitap 020");
  await askerOf(server.backend.fetch)(
    "PUT",
    `/libraries/${touched?.libraryId ?? ""}/copies/${touched?.id ?? ""}`,
    { expectedRevision: touched?.revision, note: "Changed there" },
  );
  const last = await mover.takeBack(await mover.planTakeBack());
  // One of its own was there before.
  expect(
    server.backend.data
      .all("session")
      .filter((one) => one.readingId === null && one.trashedAt === null),
  ).toHaveLength(1);
  expect(last.keptCount).toBe(1);
  expect(last.stays).toHaveLength(1);
  expect(server.backend.data.goalOf(Number(year))?.target).toBe(12);
  const list = contentOf(server.backend).list;
  expect(list).toEqual(before.list);
});

it("asks about a goal the server has, and waits for a running timer", async () => {
  const server = await Server.start();
  const year = String(new Date().getFullYear());
  await askerOf(server.backend.fetch)("PUT", `/reading-goals/${year}`, {
    targetBooks: 50,
  });
  const { phone } = await phoneWith(2);
  const ask = askerOf(phone.fetch);
  const timer = await ask("POST", "/reading-sessions", {
    readingId: null,
    timeZoneId: "UTC",
    utcOffsetMinutes: 0,
  });
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  await mover.start(access(server), {});
  await reached(mover, "timer");
  await ask("POST", `/reading-sessions/${String(timer.id)}/stop`, {
    expectedRevision: 1,
  });
  mover.goOn();
  await reached(mover, "goals");
  expect(mover.state.phase).toEqual({
    kind: "goals",
    questions: [{ year: Number(year), phone: 24, server: 50 }],
  });
  await mover.decideGoals({ [year]: "server" });
  await reached(mover, "compared");
  expect(comparisonOf(mover).missing).toEqual([]);
  expect(server.backend.data.goalOf(Number(year))?.target).toBe(50);
});

it("stops when the session has ended, and refuses another account", async () => {
  const { phone } = await phoneWith(3);
  const server = await Server.start();
  let account = "somebody";
  const mover = new Mover(phone, () =>
    Promise.resolve({ ...access(server), accountId: account }),
  );
  server.isSignedOut = true;
  await mover.start(access(server), {});
  await reached(mover, "signed-out");
  expect(phone.isHeld).toBe(false);
  server.isSignedOut = false;
  account = "another";
  mover.reconnect();
  await reached(mover, "other-account");
  expect(server.backend.counts.books).toBe(0);
  account = "somebody";
  mover.reconnect();
  await reached(mover, "compared");
});

it("says what is missing and sends it again", async () => {
  const { phone } = await phoneWith(6);
  const server = await Server.start();
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  await mover.start(access(server), {});
  await reached(mover, "compared");
  // A rating vanishes there without a trace, which no rule allows.
  const [rating] = server.backend.data.all("rating");
  await server.backend.data.save([
    { collection: "rating", id: rating?.id ?? "", body: null },
  ]);
  mover.goOn();
  await mover.settled();
  const comparison = comparisonOf(mover);
  expect(comparison.missing).toHaveLength(1);
  expect(comparison.rows.find(({ what }) => what === "ratings")?.isRight).toBe(
    false,
  );
  expect(await mover.switchOver()).toBe(false);
  await mover.sendMissing(comparison);
  await mover.settled();
  expect(comparisonOf(mover).missing).toEqual([]);
});
