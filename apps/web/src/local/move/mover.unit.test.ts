import { afterEach, expect, it, vi } from "vitest";

import { LocalBackend } from "../localBackend";
import { createMemoryDisk, createMemoryStore } from "../localStore";
import {
  MOVE_ORIGIN as ORIGIN,
  MoveTestServer as Server,
  PICTURE,
} from "../test/moveServer";
import { askerOf, fillPhone } from "../test/phoneBooks";
import { Mover, type MoveServer } from "./mover";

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

  // Whoever gives the server up finds the old copy again.
  await phone.begin();
  expect(phone.profile?.moved).toBeUndefined();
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
  expect(mover.state.phase.kind).toBe("stopped");
  expect(phone.isHeld).toBe(false);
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

it("keeps the length of a session when the phone's clock is fast", async () => {
  const ahead = 10 * 60_000;
  const server = await Server.start(() => new Date(Date.now() - ahead));
  const { phone } = await phoneWith(2);
  const end = Date.now();
  await askerOf(phone.fetch)("POST", "/reading-sessions/completed", {
    sessionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04003",
    readingId: null,
    startedAt: new Date(end - 45 * 60_000).toISOString(),
    endedAt: new Date(end).toISOString(),
    timeZoneId: "UTC",
    utcOffsetMinutes: 0,
    timesKnown: true,
  });
  const mover = new Mover(phone, () => Promise.resolve(access(server)));
  await mover.start(access(server), {});
  await mover.settled();
  expect(comparisonOf(mover).missing).toEqual([]);
  const there = server.backend.data.get(
    "session",
    "01989d56-e1db-7d8f-8f38-4f4b5ec04003",
  );
  const endedAt = Date.parse(there?.endedAt ?? "");
  expect(endedAt - Date.parse(there?.startedAt ?? "")).toBe(45 * 60_000);
  expect(endedAt).toBeLessThanOrEqual(Date.now() - ahead);
  // It is not sent again and again while the server's clock goes on.
  expect(mover.hasMoreToSend).toBe(false);
});
