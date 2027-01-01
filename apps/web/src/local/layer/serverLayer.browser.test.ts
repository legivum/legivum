import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LocalBackend } from "../localBackend";
import {
  createMemoryDisk,
  createMemoryStore,
  type MemoryDisk,
} from "../localStore";
import { runScenario } from "../test/scenario";
import serverAnswers from "../test/serverAnswers.json";
import { createUuidV7 } from "../../offline/uuidV7";
import { ServerDoor } from "./serverDoor";
import { ServerLayer } from "./serverLayer";

// The phone's own rules stand in for the server: they are proven equal to it.

const ORIGIN = "https://server.test";
type Ask = Parameters<typeof runScenario>[0];

const asking =
  (fetch: typeof globalThis.fetch): Ask =>
  (method, path, { body, png, key } = {}) =>
    fetch(`${ORIGIN}/api/v1${path}`, {
      method,
      ...(png === undefined && body === undefined
        ? {}
        : { body: png ?? JSON.stringify(body) }),
      headers: {
        "Content-Type": png === undefined ? "application/json" : "image/png",
        ...(key === undefined ? {} : { "Idempotency-Key": key }),
      },
    });

/** A server that can go away, lose its answers, or be an older one. */
class Server {
  backend!: LocalBackend;
  isAway = false;
  losesAnswers = false;
  ignoresIds = false;
  /** The marks for a page look different at a real server. */
  hasOwnCursors = false;
  readonly asked: string[] = [];
  now = () => new Date();

  static async start(now?: () => Date) {
    const server = new Server();
    if (now !== undefined) server.now = now;
    server.backend = await LocalBackend.open(
      createMemoryStore(createMemoryDisk()),
      () => server.now(),
    );
    return server;
  }

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    if (this.isAway) throw new TypeError("Failed to fetch");
    let request = new Request(input, init);
    this.asked.push(
      `${request.method} ${new URL(request.url).pathname.slice(7)}`,
    );
    if (
      this.ignoresIds &&
      request.method === "POST" &&
      !request.url.endsWith("/completed")
    ) {
      const body = JSON.parse(await request.text()) as Record<string, unknown>;
      const isTimer = "timeZoneId" in body;
      const kept = Object.entries(body).filter(
        ([name]) =>
          !["attemptId", "startedAt", "endedAt", "sessionId"].includes(name) &&
          (name !== "readingId" || isTimer),
      );
      request = new Request(request.url, {
        method: "POST",
        body: JSON.stringify(Object.fromEntries(kept)),
      });
    }
    if (this.hasOwnCursors) return this.#withOwnCursors(request);
    const response = await this.backend.fetch(request);
    if (this.losesAnswers && request.method !== "GET")
      throw new TypeError("Failed to fetch");
    // Real servers say what time it is. Two changes within one moment give the
    // phone a clock that is a little fast.
    response.headers.set("Date", this.now().toUTCString());
    return response;
  };

  async #withOwnCursors(request: Request) {
    const url = new URL(request.url);
    const cursor = url.searchParams.get("cursor");
    if (cursor?.startsWith("server:") === false)
      return Response.json(null, { status: 400 });
    if (cursor !== null) url.searchParams.set("cursor", cursor.slice(7));
    const response = await this.backend.fetch(new Request(url, request));
    const text = await response.text();
    const body = JSON.parse(text) as { nextCursor?: string | null };
    return typeof body.nextCursor === "string"
      ? Response.json({ ...body, nextCursor: `server:${body.nextCursor}` })
      : new Response(text, response);
  }
}

const open = async (server: Server, disk: MemoryDisk, now?: () => Date) => {
  const layer = await ServerLayer.open({
    store: createMemoryStore(disk),
    origin: ORIGIN,
    random: () => 0.5,
    ...(now === undefined ? {} : { now }),
  });
  layer.connect(server.fetch);
  return layer;
};

const jsonOf = async (response: Response) =>
  (await response.json()) as Record<string, unknown> & {
    id: string;
    items: Record<string, unknown>[];
    attempts: { id: string; revision: number; progress: { value: number }[] }[];
    active: { id: string } | null;
  };

/** A server with a book that is being read, and a phone that has seen it. */
async function begun({ now }: { now?: () => Date } = {}) {
  const server = await Server.start(now);
  const atServer = asking(server.backend.fetch);
  const library = await jsonOf(
    await atServer("POST", "/libraries", {
      body: { name: "Ev", isVisibleOnProfile: false },
      key: crypto.randomUUID(),
    }),
  );
  const book = await jsonOf(
    await atServer("POST", `/libraries/${library.id}/books`, {
      body: {
        title: "Işık Bahçesi",
        format: "Print",
        copyMedium: "Physical",
        hideFromPublic: false,
      },
      key: crypto.randomUUID(),
    }),
  );
  const target = {
    targetKind: "LibraryCatalogEntry",
    targetId: book.catalogEntryId,
  };
  const reading = await jsonOf(
    await atServer("POST", "/readings", { body: target }),
  );
  const disk = createMemoryDisk();
  const layer = await open(server, disk, now);
  const phone = asking(layer.fetch);
  await phone("GET", "/readings?limit=20");
  await vi.waitFor(() => {
    expect([...disk.records.keys()].some((key) => key.startsWith("sync"))).toBe(
      true,
    );
  });
  const attempt = reading.attempts[0]?.id ?? "";
  return { server, atServer, disk, layer, phone, reading, attempt, target };
}

const zone = { timeZoneId: "Europe/Istanbul", utcOffsetMinutes: 180 };
const sent = (layer: ServerLayer) =>
  vi.waitFor(() => {
    expect(layer.waiting).toEqual([]);
  });
const valuesAt = async (ask: Ask, reading: string) =>
  (await jsonOf(await ask("GET", `/readings/${reading}`))).attempts[0]?.progress
    .map(({ value }) => value)
    .sort((a, b) => a - b);

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true, advanceTimeDelta: 20 });
});
afterEach(() => {
  vi.useRealTimers();
});

it("answers as the server does while the server is there", async () => {
  const server = await Server.start();
  const layer = await open(server, createMemoryDisk());
  expect(await runScenario(asking(layer.fetch))).toEqual(serverAnswers);
  expect(layer.waiting).toEqual([]);
});

it("keeps the timer, page and note of a ride, and sends each once", async () => {
  const { server, atServer, disk, phone, reading, attempt, layer } =
    await begun();
  server.isAway = true;
  // The page of readings and the one that is read open without a connection.
  expect(
    (await jsonOf(await phone("GET", "/readings?limit=20"))).items,
  ).toHaveLength(1);
  expect((await phone("GET", `/readings/${reading.id}`)).status).toBe(200);
  const started = await phone("POST", "/reading-sessions", {
    body: { readingId: reading.id, ...zone },
  });
  expect(started.status).toBe(201);
  const timer = await jsonOf(started);
  const begin = Date.now();
  layer.close();

  // The app was closed in between; the clock was not.
  vi.setSystemTime(begin + 25 * 60_000);
  const reopened = await open(server, disk);
  const later = asking(reopened.fetch);
  const running = await jsonOf(
    await later("GET", `/reading-sessions?readingId=${reading.id}`),
  );
  expect(running.active?.id).toBe(timer.id);
  const stopped = await jsonOf(
    await later("POST", `/reading-sessions/${timer.id}/stop`, {
      body: { expectedRevision: 1, note: null },
    }),
  );
  expect(Number(stopped.durationSeconds)).toBeGreaterThanOrEqual(1500);
  await later("PUT", `/reading-sessions/${timer.id}`, {
    body: {
      expectedRevision: 2,
      readingId: reading.id,
      startedAt: stopped.startedAt,
      endedAt: stopped.endedAt,
      ...zone,
      note: "Metroda",
      timesKnown: true,
    },
  });
  await later(
    "PUT",
    `/sync/operations/01989d56-e1db-7d8f-8f38-4f4b5ec04001/reading-progress`,
    {
      body: {
        readingAttemptId: attempt,
        expectedRevision: 1,
        unit: "Page",
        value: 42,
        observedAt: null,
      },
    },
  );
  expect(reopened.waiting.map(({ operation }) => operation)).toEqual([
    "startReadingSession",
    "stopReadingSession",
    "correctReadingSession",
    "applySyncReadingProgress",
  ]);

  server.isAway = false;
  reopened.hurry();
  await sent(reopened);
  const there = await jsonOf(await atServer("GET", "/reading-sessions"));
  expect(there.active).toBeNull();
  expect(there.items).toHaveLength(1);
  expect(there.items[0]).toMatchObject({
    id: timer.id,
    note: "Metroda",
    startedAt: stopped.startedAt,
    endedAt: stopped.endedAt,
    revision: 3,
  });
  expect(await valuesAt(atServer, reading.id)).toEqual([42]);
});

it("writes nothing twice when answers are lost", async () => {
  const { server, atServer, phone, reading, attempt, layer, target } =
    await begun();
  server.losesAnswers = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Completed" },
  });
  await phone("POST", "/readings", { body: target });
  await phone("POST", "/reading-sessions", {
    body: { readingId: reading.id, ...zone },
  });
  expect(layer.waiting.length).toBeGreaterThan(0);
  server.losesAnswers = false;
  layer.hurry();
  await sent(layer);
  const there = await jsonOf(await atServer("GET", `/readings/${reading.id}`));
  expect(there.attempts).toHaveLength(2);
  const sessions = await jsonOf(await atServer("GET", "/reading-sessions"));
  expect(sessions.active).not.toBeNull();
  expect(sessions.items).toHaveLength(0);
  expect(await jsonOf(await phone("GET", `/readings/${reading.id}`))).toEqual(
    there,
  );
});

it("turns the pages of the list while a change waits", async () => {
  const { server, atServer, phone, attempt, layer, target } = await begun();
  const library = await jsonOf(await atServer("GET", "/libraries"));
  for (const title of ["Bir", "İki", "Üç"]) {
    const book = await jsonOf(
      await atServer(
        "POST",
        `/libraries/${library.items[0]?.id as string}/books`,
        {
          body: {
            title,
            format: "Print",
            copyMedium: "Physical",
            hideFromPublic: false,
          },
          key: crypto.randomUUID(),
        },
      ),
    );
    await atServer("POST", "/readings", {
      body: { ...target, targetId: book.catalogEntryId },
    });
  }
  const page = async (cursor?: unknown) =>
    jsonOf(
      await phone(
        "GET",
        `/readings?limit=2${typeof cursor === "string" ? `&cursor=${encodeURIComponent(cursor)}` : ""}`,
      ),
    );
  server.hasOwnCursors = true;
  const before = await page();
  // The server answers questions, but takes no change.
  layer.connect((input, init) =>
    new Request(input, init).method === "GET"
      ? server.fetch(input, init)
      : Promise.reject(new TypeError("Failed to fetch")),
  );
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  expect((await page(before.nextCursor)).items).toHaveLength(2);
  const own = await page();
  expect((await page(own.nextCursor)).items).toHaveLength(2);
});

it("begins a book it does not know at the server while a change waits", async () => {
  const { server, atServer, phone, attempt, layer, target } = await begun();
  const library = await jsonOf(await atServer("GET", "/libraries"));
  const book = await jsonOf(
    await atServer(
      "POST",
      `/libraries/${library.items[0]?.id as string}/books`,
      {
        body: {
          title: "Yeni",
          format: "Print",
          copyMedium: "Physical",
          hideFromPublic: false,
        },
        key: crypto.randomUUID(),
      },
    ),
  );
  server.isAway = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Page", value: 7 },
  });
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting[0]?.state).toBe("conflict");
  });
  const started = await phone("POST", "/readings", {
    body: { ...target, targetId: book.catalogEntryId },
  });
  expect(started.status).toBe(201);
});

it("answers when only a tunnel says that the server is away", async () => {
  const { phone, layer, reading } = await begun();
  layer.connect(() => Promise.resolve(new Response("away", { status: 530 })));
  expect((await phone("GET", `/readings/${reading.id}`)).status).toBe(200);
  // What it never heard of it does not make up.
  expect((await phone("GET", `/readings/${createUuidV7()}`)).status).toBe(530);
});

it("waits longer after each failure and starts at once when told", async () => {
  const { server, phone, attempt, layer } = await begun();
  server.isAway = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  const tries: number[] = [];
  const from = Date.now();
  const away = server.fetch;
  layer.connect((...request) => {
    tries.push(Math.round((Date.now() - from) / 1000));
    return away(...request);
  });
  await vi.advanceTimersByTimeAsync(70_000);
  // At once, then after about 2, 4, 8, 16 and 32 seconds.
  expect(tries.length).toBeGreaterThanOrEqual(5);
  expect(tries.length).toBeLessThanOrEqual(8);
  server.isAway = false;
  layer.hurry();
  await sent(layer);
});

it("asks about a change that somebody else overtook", async () => {
  const { server, atServer, phone, reading, attempt, layer } = await begun();
  server.isAway = true;
  const pause = (expectedRevision: number) =>
    phone("PUT", `/reading-attempts/${attempt}/status`, {
      body: { expectedRevision, status: "Paused" },
    });
  await pause(1);
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 2, status: "Completed" },
  });
  // Meanwhile, in a browser.
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Page", value: 7 },
  });
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting[0]).toMatchObject({
      state: "conflict",
      isRefused: false,
      title: "Işık Bahçesi",
      followers: 1,
    });
  });
  // Nothing is lost and nothing is sent until the person decides.
  expect(layer.waiting).toHaveLength(2);
  expect(await layer.keep(layer.waiting[0]?.id ?? "")).toBe(true);
  expect(layer.decisions).toBe(1);
  await sent(layer);
  const kept = await jsonOf(await atServer("GET", `/readings/${reading.id}`));
  expect(kept.attempts[0]).toMatchObject({ status: "Completed", revision: 4 });
  expect(kept.attempts[0]?.progress).toHaveLength(1);
});

it("shows both pages when two were noted", async () => {
  const { server, atServer, phone, attempt, layer } = await begun();
  server.isAway = true;
  const id = createUuidV7();
  await phone("PUT", `/sync/operations/${id}/reading-progress`, {
    body: {
      readingAttemptId: attempt,
      expectedRevision: 1,
      unit: "Page",
      value: 90,
      observedAt: new Date().toISOString(),
    },
  });
  expect(layer.waiting[0]).toMatchObject({
    place: { unit: "Page", value: 90 },
    placeThere: null,
  });
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Percent", value: 40 },
  });
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting[0]).toMatchObject({
      state: "conflict",
      place: { unit: "Page", value: 90 },
      placeThere: { unit: "Percent", value: 40 },
    });
  });
});

it("keeps everything that follows a kept change", async () => {
  const { server, atServer, phone, reading, attempt, layer, target } =
    await begun();
  server.isAway = true;
  await phone("PUT", `/sync/operations/${createUuidV7()}/reading-progress`, {
    body: {
      readingAttemptId: attempt,
      expectedRevision: 1,
      unit: "Page",
      value: 90,
      observedAt: null,
    },
  });
  const first = await jsonOf(
    await phone("POST", "/reading-sessions", {
      body: { readingId: reading.id, ...zone },
    }),
  );
  await phone("POST", `/reading-sessions/${first.id}/stop`, {
    body: { expectedRevision: 1 },
  });
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 2, status: "Completed" },
  });
  await phone("POST", "/readings", { body: target });
  const second = await jsonOf(
    await phone("POST", "/reading-sessions", {
      body: { readingId: reading.id, ...zone },
    }),
  );
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Page", value: 7 },
  });
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting[0]?.state).toBe("conflict");
  });
  expect(layer.waiting).toHaveLength(6);
  expect(await layer.keep(layer.waiting[0]?.id ?? "")).toBe(true);
  await sent(layer);

  const there = await jsonOf(await atServer("GET", `/readings/${reading.id}`));
  expect(there.attempts).toHaveLength(2);
  expect(
    there.attempts.flatMap(({ progress }) =>
      progress.map(({ value }) => value),
    ),
  ).toEqual(expect.arrayContaining([90, 7]));
  const sessions = await jsonOf(await atServer("GET", "/reading-sessions"));
  expect(sessions.active?.id).toBe(second.id);
  expect(sessions.items.map(({ id }) => id)).toEqual([first.id]);
});

it("has a kept change on the disk at every moment", async () => {
  const { server, atServer, phone, reading, attempt, layer, disk } =
    await begun();
  server.isAway = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  await phone("POST", "/reading-sessions", {
    body: { readingId: reading.id, ...zone },
  });
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Page", value: 7 },
  });
  layer.close();

  // The app may end after any commit.
  const store = createMemoryStore(disk);
  const found: number[] = [];
  let isKeeping = false;
  const again = await ServerLayer.open({
    origin: ORIGIN,
    store: {
      load: () => store.load(),
      commit: async (changes) => {
        await store.commit(changes);
        if (!isKeeping) return;
        server.isAway = true;
        const left = await store.load();
        found.push(
          left.filter(({ collection }) => collection === "change").length,
        );
      },
    },
  });
  server.isAway = false;
  again.connect(server.fetch);
  await vi.waitFor(() => {
    expect(again.waiting[0]?.state).toBe("conflict");
  });
  isKeeping = true;
  await again.keep(again.waiting[0]?.id ?? "");
  expect(found.length).toBeGreaterThan(0);
  expect(new Set(found)).toEqual(new Set([2]));
  again.close();
});

it("takes a discarded change back together with what follows", async () => {
  const { server, atServer, phone, reading, attempt, layer } = await begun();
  server.isAway = true;
  for (const [expectedRevision, status] of [
    [1, "Paused"],
    [2, "Completed"],
  ] as const)
    await phone("PUT", `/reading-attempts/${attempt}/status`, {
      body: { expectedRevision, status },
    });
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Page", value: 7 },
  });
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting[0]?.state).toBe("conflict");
  });
  await layer.discard(layer.waiting[0]?.id ?? "");
  expect(layer.waiting).toEqual([]);
  const there = await jsonOf(await atServer("GET", `/readings/${reading.id}`));
  expect(there.attempts[0]).toMatchObject({ status: "Reading", revision: 2 });
  server.isAway = true;
  expect(await jsonOf(await phone("GET", `/readings/${reading.id}`))).toEqual(
    there,
  );
});

it("says at once when the server refuses what somebody waits for", async () => {
  const { atServer, phone, reading, attempt, layer } = await begun();
  await atServer("POST", `/reading-attempts/${attempt}/progress`, {
    body: { expectedRevision: 1, unit: "Page", value: 7 },
  });
  const refused = await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  expect(refused.status).toBe(409);
  expect(layer.waiting).toEqual([]);
  expect(await jsonOf(await phone("GET", `/readings/${reading.id}`))).toEqual(
    await jsonOf(await atServer("GET", `/readings/${reading.id}`)),
  );
});

it("lets a timer on the phone go on beside one at the server", async () => {
  const { server, atServer, phone, reading, layer } = await begun();
  server.isAway = true;
  const mine = await jsonOf(
    await phone("POST", "/reading-sessions", {
      body: { readingId: reading.id, ...zone },
    }),
  );
  const theirs = await jsonOf(
    await atServer("POST", "/reading-sessions", {
      body: { readingId: null, ...zone },
    }),
  );
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting[0]?.state).toBe("held");
  });
  // The reading itself is not held back by its timer.
  const shown = await jsonOf(await phone("GET", "/reading-sessions"));
  expect(shown.active?.id).toBe(mine.id);
  await phone("POST", `/reading-sessions/${mine.id}/stop`, {
    body: { expectedRevision: 1, note: "Otobüste" },
  });
  await sent(layer);
  const there = await jsonOf(await atServer("GET", "/reading-sessions"));
  expect(there.active?.id).toBe(theirs.id);
  expect(there.items).toEqual([
    expect.objectContaining({ id: mine.id, note: "Otobüste" }),
  ]);
});

it("joins a book that was begun on two devices", async () => {
  const { server, atServer, phone, reading, attempt, layer, target } =
    await begun();
  await atServer("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Completed" },
  });
  await phone("GET", `/readings/${reading.id}`);
  server.isAway = true;
  const again = await jsonOf(
    await phone("POST", "/readings", { body: target }),
  );
  await phone(
    "PUT",
    `/sync/operations/01989d56-e1db-7d8f-8f38-4f4b5ec04002/reading-progress`,
    {
      body: {
        readingAttemptId: again.attempts[0]?.id,
        expectedRevision: 1,
        unit: "Page",
        value: 9,
        observedAt: null,
      },
    },
  );
  await atServer("POST", "/readings", { body: target });
  server.isAway = false;
  layer.hurry();
  await sent(layer);
  const there = await jsonOf(await atServer("GET", `/readings/${reading.id}`));
  expect(there.attempts).toHaveLength(2);
  expect(await valuesAt(atServer, reading.id)).toEqual([9]);
});

it("learns the ids of a server that gives its own", async () => {
  const { server, atServer, phone, reading, attempt, layer, target } =
    await begun();
  server.ignoresIds = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Completed" },
  });
  server.isAway = true;
  const again = await jsonOf(
    await phone("POST", "/readings", { body: target }),
  );
  const own = again.attempts[0]?.id ?? "";
  await phone("PUT", `/reading-attempts/${own}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  server.isAway = false;
  layer.hurry();
  await sent(layer);
  const there = await jsonOf(await atServer("GET", `/readings/${reading.id}`));
  expect(there.attempts[0]).toMatchObject({ status: "Paused", revision: 2 });
  expect(there.attempts[0]?.id).not.toBe(own);
});

it("sends a moment the server has not reached as its present", async () => {
  let ahead = 0;
  const { server, atServer, phone, reading, layer } = await begun({
    now: () => new Date(Date.now() + ahead),
  });
  server.now = () => new Date();
  const fetch = server.backend.fetch;
  layer.connect(async (input, init) => {
    const response = await fetch(input, init);
    const headers = new Headers(response.headers);
    headers.set("Date", new Date().toUTCString());
    return new Response(response.body, { status: response.status, headers });
  });
  ahead = 10 * 60_000;
  await phone("POST", "/reading-sessions", {
    body: { readingId: reading.id, ...zone },
  });
  await sent(layer);
  expect(
    (await jsonOf(await atServer("GET", "/reading-sessions"))).active,
  ).not.toBeNull();
});

it("takes over what waited in the former list", async () => {
  const { server, atServer, disk, reading, attempt } = await begun();
  server.isAway = true;
  const fresh = await open(server, createMemoryDisk());
  const body = {
    readingAttemptId: attempt,
    expectedRevision: 1,
    unit: "Page" as const,
    value: 11,
    observedAt: null,
  };
  const id = "01989d56-e1db-7d8f-8f38-4f4b5ec04003";
  expect(await fresh.takeProgressOver(id, body, reading.id, Date.now())).toBe(
    true,
  );
  expect(await fresh.takeProgressOver(id, body, reading.id, Date.now())).toBe(
    true,
  );
  expect(fresh.waiting).toHaveLength(1);
  server.isAway = false;
  fresh.hurry();
  await sent(fresh);
  expect(await valuesAt(atServer, reading.id)).toEqual([11]);
  expect(disk.records.size).toBeGreaterThan(0);
});

it("never touches what only a server can do", async () => {
  const { server, disk, layer, phone } = await begun();
  server.isAway = true;
  const before = [...disk.records.keys()];
  for (const [method, path] of [
    ["GET", "/libraries/01989d56-e1db-7d8f-8f38-4f4b5ec04de7/members"],
    ["POST", "/invitations/accept"],
    ["GET", "/account/access-keys"],
  ] as const)
    await expect(
      phone(method, path, method === "POST" ? { body: {} } : {}),
    ).rejects.toThrow(TypeError);
  expect(layer.waiting).toEqual([]);
  expect([...disk.records.keys()]).toEqual(before);
});

it("knows whether the server answers", async () => {
  const { server, reading } = await begun();
  const door = new ServerDoor();
  let speaks: "itself" | "tunnel" | "error" | "never" = "itself";
  door.leadTo((input, init) =>
    speaks === "itself"
      ? server.fetch(input, init)
      : speaks === "never"
        ? new Promise(() => undefined)
        : Promise.resolve(
            speaks === "tunnel"
              ? new Response("<h1>Bad gateway</h1>", { status: 502 })
              : Response.json({ code: "catalog.unavailable" }, { status: 503 }),
          ),
  );
  const told = vi.fn();
  door.subscribe(told);
  const ask = () => door.fetch(`${ORIGIN}/api/v1/readings/${reading.id}`);
  await ask();
  expect(door.isAnswering).toBe(true);
  server.isAway = true;
  await expect(ask()).rejects.toThrow(TypeError);
  expect(door.isAnswering).toBe(false);
  // A network alone is not the server: it has to answer.
  await door.look(ORIGIN);
  expect(door.isAnswering).toBe(false);
  server.isAway = false;
  await door.look(ORIGIN);
  expect(door.isAnswering).toBe(true);
  expect(told).toHaveBeenCalledTimes(2);
  // The server's own trouble with something else is not a lost connection.
  speaks = "error";
  await ask();
  expect(door.isAnswering).toBe(true);
  speaks = "tunnel";
  await ask();
  expect(door.isAnswering).toBe(false);
  speaks = "itself";
  await ask();
  speaks = "never";
  void ask();
  await vi.advanceTimersByTimeAsync(7_000);
  expect(door.isAnswering).toBe(true);
  await vi.advanceTimersByTimeAsync(2_000);
  expect(door.isAnswering).toBe(false);
});

it("remembers when it was last in step with the server", async () => {
  const { server, disk, phone, attempt, layer } = await begun();
  await vi.waitFor(() => {
    expect(layer.inStepAt).not.toBeNull();
  });
  const before = layer.inStepAt ?? "";
  server.isAway = true;
  await vi.advanceTimersByTimeAsync(60_000);
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  const trying = layer.tryNow();
  await vi.advanceTimersByTimeAsync(30_000);
  await trying;
  expect(layer.waiting).toHaveLength(1);
  expect(layer.inStepAt).toBe(before);
  // Also after the app was closed.
  expect((await open(server, disk)).inStepAt).toBe(before);
  server.isAway = false;
  await layer.tryNow();
  expect(layer.waiting).toHaveLength(0);
  expect(Date.parse(layer.inStepAt ?? "")).toBeGreaterThan(Date.parse(before));
  // Nothing was sent this time: that the server answered is enough.
  const sent = layer.inStepAt ?? "";
  await vi.advanceTimersByTimeAsync(60_000);
  await layer.tryNow();
  expect(Date.parse(layer.inStepAt ?? "")).toBeGreaterThan(Date.parse(sent));
});

it("tells a refused change from one that was made twice", async () => {
  const { server, phone, attempt, layer } = await begun();
  server.isAway = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  layer.connect((input, init) => {
    const request = new Request(input, init);
    return request.method === "GET"
      ? server.backend.fetch(request)
      : Promise.resolve(
          Response.json({ code: "legivum.forbidden" }, { status: 403 }),
        );
  });
  await vi.waitFor(() => {
    expect(layer.waiting).toMatchObject([
      { state: "conflict", isRefused: true },
    ]);
  });
});

it("keeps what came before its records were open", async () => {
  const { server, reading } = await begun();
  const door = new ServerDoor();
  door.leadTo(server.fetch);
  const disk = createMemoryDisk();
  const fetched = asking(door.fetch);
  door.expectSoon();
  // Nobody waits for the phone while the server answers.
  expect((await fetched("GET", `/readings/${reading.id}`)).status).toBe(200);
  const layer = await ServerLayer.open({
    store: createMemoryStore(disk),
    origin: ORIGIN,
  });
  // Somebody who opens the app without a connection waits for it, too.
  server.isAway = true;
  const early = fetched("GET", `/readings/${reading.id}`);
  await vi.advanceTimersByTimeAsync(50);
  server.isAway = false;
  door.place(layer);
  await expect(early).rejects.toThrow(TypeError);
  await vi.waitFor(() => {
    expect(disk.records.has(`reading/${reading.id}`)).toBe(true);
  });
  server.isAway = true;
  expect((await fetched("GET", `/readings/${reading.id}`)).status).toBe(200);
  // Without a layer the silence of the server is what it always was.
  door.place(null);
  await expect(fetched("GET", `/readings/${reading.id}`)).rejects.toThrow(
    TypeError,
  );
});

it("shows what waits also to whoever asked before the records were open", async () => {
  const { server, disk, phone, attempt, reading, layer: first } = await begun();
  server.isAway = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Paused" },
  });
  first.close();
  server.isAway = false;

  // The app starts again; the server answers before the records are open.
  const door = new ServerDoor();
  let letGo: () => void = () => undefined;
  const slow = new Promise<void>((resolve) => {
    letGo = resolve;
  });
  let isSlow = false;
  door.leadTo(async (input, init) => {
    const response = await server.fetch(input, init);
    if (isSlow) await slow;
    return response;
  });
  door.expectSoon();
  const fetched = asking(door.fetch);
  const statusIn = async (response: Promise<Response>) =>
    ((await jsonOf(await response)).attempts[0] as { status?: string }).status;
  const ask = () => fetched("GET", `/readings/${reading.id}`);
  expect(await statusIn(ask())).toBe("Reading");
  isSlow = true;
  const late = ask();
  const layer = await ServerLayer.open({
    store: createMemoryStore(disk),
    origin: ORIGIN,
  });
  layer.connect(server.fetch, false);
  door.place(layer);
  letGo();
  expect(layer.decisions).toBe(1);
  expect(await statusIn(late)).toBe("Paused");
  expect(await statusIn(ask())).toBe("Paused");
});

/** Everything personal beside the readings, once the phone has seen it. */
async function personal() {
  const all = await begun();
  const { phone, atServer, disk, reading } = all;
  const workId = (reading as unknown as { workId: string }).workId;
  const add = async (title: string) =>
    (
      (await jsonOf(
        await atServer("POST", "/to-read/entries", {
          body: { title },
          key: crypto.randomUUID(),
        }),
      )) as unknown as { entry: { id: string } }
    ).entry.id;
  const first = await add("Bir");
  const second = await add("İki");
  const synced = () =>
    [...disk.records.keys()].filter((key) => key.startsWith("sync")).length;
  await vi.waitFor(() => {
    expect(synced()).toBe(4);
  });
  await phone("GET", "/to-read");
  const year = new Date().getFullYear();
  await phone("GET", `/reading-goals/${year.toString()}`);
  const titles = async (ask: Ask) =>
    (await jsonOf(await ask("GET", "/to-read"))).items.map(
      ({ title }) => title,
    );
  const notes = async (ask: Ask) =>
    (await jsonOf(await ask("GET", "/reading-notes"))).items.map(
      ({ note }) => (note as { text: string }).text,
    );
  const goal = async (ask: Ask) =>
    jsonOf(await ask("GET", `/reading-goals/${year.toString()}`));
  const stars = async (ask: Ask) =>
    (
      (await jsonOf(await ask("GET", `/readings/${reading.id}`))).rating as {
        stars: number;
      } | null
    )?.stars;
  return { ...all, workId, first, second, year, titles, notes, goal, stars };
}

const today = () => new Date().toISOString().slice(0, 10);

it("rates, writes, lists and sets a goal without a connection", async () => {
  const all = await personal();
  const { server, atServer, disk, phone, layer, attempt, workId, year } = all;
  server.isAway = true;
  const note = createUuidV7();
  const write = (text: string, expectedRevision: number | null) =>
    phone("PUT", `/reading-notes/${note}`, {
      body: { workId, text, quote: null, page: 7, expectedRevision },
    });
  expect((await write("Metroda", null)).status).toBe(200);
  expect((await write("Metroda yazıldı", 1)).status).toBe(200);
  expect(
    (
      await phone("PUT", `/work-ratings/${workId}`, {
        body: { stars: 4.25, expectedRevision: null },
      })
    ).status,
  ).toBe(200);
  await phone("PUT", `/reading-goals/${year.toString()}`, {
    body: { targetBooks: 12, expectedRevision: null },
  });
  const added = (await jsonOf(
    await phone("POST", "/to-read/entries", {
      body: { title: "Üç" },
      key: crypto.randomUUID(),
    }),
  )) as unknown as { entry: { id: string }; listRevision: number };
  // To the top, and the first one away.
  await phone("PUT", `/to-read/entries/${added.entry.id}/position`, {
    body: { expectedListRevision: added.listRevision, afterEntryId: null },
  });
  await phone("POST", `/to-read/entries/${all.first}/remove`, {
    body: { expectedRevision: 1 },
  });
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Completed", finishedOn: today() },
  });
  const expectAll = async (ask: Ask) => {
    expect(await all.titles(ask)).toEqual(["Üç", "İki"]);
    expect(await all.notes(ask)).toEqual(["Metroda yazıldı"]);
    expect(await all.stars(ask)).toBe(4.25);
    expect(await all.goal(ask)).toMatchObject({
      targetBooks: 12,
      finishedBooks: 1,
    });
  };
  await expectAll(phone);
  expect(layer.waiting.map(({ title }) => title)).toEqual([
    "Işık Bahçesi",
    "Işık Bahçesi",
    "Işık Bahçesi",
    year.toString(),
    "Üç",
    "Üç",
    "Bir",
    "Işık Bahçesi",
  ]);
  layer.close();

  // The app is opened again, and then the connection is back.
  const reopened = await open(server, disk);
  await expectAll(asking(reopened.fetch));
  server.isAway = false;
  reopened.hurry();
  await sent(reopened);
  await expectAll(atServer);
  await expectAll(asking(reopened.fetch));
  // A screen from before still knows the entry by the phone's own id.
  const moved = await asking(reopened.fetch)(
    "PUT",
    `/to-read/entries/${added.entry.id}/note`,
    { body: { expectedRevision: 1, note: "Ödünç al" } },
  );
  expect(moved.status).toBe(200);
  server.isAway = true;
  await expectAll(asking(reopened.fetch));
});

it("adds, rates and writes once when answers are lost", async () => {
  const all = await personal();
  const { server, atServer, phone, layer, workId, year } = all;
  server.losesAnswers = true;
  await phone("POST", "/to-read/entries", {
    body: { title: "Üç" },
    key: crypto.randomUUID(),
  });
  await phone("PUT", `/reading-notes/${createUuidV7()}`, {
    body: { workId, text: "Bir kez" },
  });
  await phone("PUT", `/work-ratings/${workId}`, { body: { stars: 3 } });
  await phone("PUT", `/reading-goals/${year.toString()}`, {
    body: { targetBooks: 5 },
  });
  await phone("DELETE", `/reading-goals/${year.toString()}?expectedRevision=1`);
  expect(layer.waiting.length).toBeGreaterThan(0);
  server.losesAnswers = false;
  layer.hurry();
  await sent(layer);
  expect(await all.titles(atServer)).toEqual(["Bir", "İki", "Üç"]);
  expect(await all.notes(atServer)).toEqual(["Bir kez"]);
  expect(await all.stars(atServer)).toBe(3);
  expect(await all.goal(atServer)).toMatchObject({ targetBooks: null });
  expect(await all.goal(phone)).toMatchObject({ targetBooks: null });
  expect(await all.titles(phone)).toEqual(["Bir", "İki", "Üç"]);
});

it("takes a finished book off the list and lets it be put back", async () => {
  const all = await personal();
  const { server, atServer, phone, layer, attempt, target } = all;
  await phone("POST", "/to-read/entries", {
    body: target,
    key: crypto.randomUUID(),
  });
  expect(await all.titles(phone)).toEqual(["Bir", "İki", "Işık Bahçesi"]);
  await phone("GET", "/to-read");
  server.isAway = true;
  await phone("PUT", `/reading-attempts/${attempt}/status`, {
    body: { expectedRevision: 1, status: "Completed" },
  });
  expect(await all.titles(phone)).toEqual(["Bir", "İki"]);
  const works = (await jsonOf(
    await phone("GET", "/to-read/works"),
  )) as unknown as { recentlyFinished: { entryId: string }[] };
  const entry = works.recentlyFinished[0]?.entryId ?? "";
  await phone("POST", `/to-read/entries/${entry}/restore`, { body: {} });
  expect(await all.titles(phone)).toEqual(["Bir", "İki", "Işık Bahçesi"]);
  server.isAway = false;
  layer.hurry();
  await sent(layer);
  expect(await all.titles(atServer)).toEqual(["Bir", "İki", "Işık Bahçesi"]);
  expect(await all.titles(phone)).toEqual(["Bir", "İki", "Işık Bahçesi"]);
});

it("asks which note, rating, goal and order counts", async () => {
  const all = await personal();
  const { server, atServer, phone, layer, workId, year, first } = all;
  const note = createUuidV7();
  const gone = createUuidV7();
  const write = (ask: Ask, id: string, text: string, revision?: number) =>
    ask("PUT", `/reading-notes/${id}`, {
      body: { workId, text, expectedRevision: revision ?? null },
    });
  const rate = (ask: Ask, stars: number) =>
    ask("PUT", `/work-ratings/${workId}`, { body: { stars } });
  const aim = (ask: Ask, targetBooks: number) =>
    ask("PUT", `/reading-goals/${year.toString()}`, { body: { targetBooks } });
  await write(phone, note, "Önce");
  await write(phone, gone, "Silinecek");
  const { revision } = (await jsonOf(
    await phone("GET", "/to-read"),
  )) as unknown as { revision: number };
  server.isAway = true;
  await write(phone, note, "Telefonda", 1);
  await write(phone, gone, "Yine de kalsın", 1);
  await rate(phone, 5);
  await aim(phone, 12);
  await phone("PUT", `/to-read/entries/${first}/position`, {
    body: { expectedListRevision: revision, afterEntryId: all.second },
  });
  // Meanwhile, in a browser.
  await write(atServer, note, "Tarayıcıda", 1);
  await atServer("DELETE", `/reading-notes/${gone}?expectedRevision=1`);
  await rate(atServer, 2);
  await aim(atServer, 30);
  await atServer("POST", "/to-read/entries", {
    body: { title: "Üç" },
    key: crypto.randomUUID(),
  });
  server.isAway = false;
  layer.hurry();
  await vi.waitFor(() => {
    expect(layer.waiting.map(({ state }) => state)).toEqual(
      Array(5).fill("conflict"),
    );
    expect(
      layer.waiting.map(({ place, placeThere }) => [
        place?.value ?? null,
        placeThere?.value ?? null,
      ]),
    ).toEqual([
      ["Telefonda", "Tarayıcıda"],
      ["Yine de kalsın", null],
      [5, 2],
      [12, 30],
      [null, null],
    ]);
  });
  // Until then the phone shows what was done on it.
  expect(await all.stars(phone)).toBe(5);
  const states = await jsonOf(
    await phone("GET", `/reading-states?workIds=${workId}`),
  );
  expect(states.items).toMatchObject([
    { rating: { stars: 5 }, currentStatus: "Reading" },
  ]);

  const [words, deleted, stars, goal, order] = layer.waiting;
  await layer.discard(words?.id ?? "");
  expect(await layer.keep(deleted?.id ?? "")).toBe(true);
  expect(await layer.keep(stars?.id ?? "")).toBe(true);
  await layer.discard(goal?.id ?? "");
  expect(await layer.keep(order?.id ?? "")).toBe(true);
  await sent(layer);
  for (const ask of [atServer, phone]) {
    expect((await all.notes(ask)).sort()).toEqual([
      "Tarayıcıda",
      "Yine de kalsın",
    ]);
    expect(await all.stars(ask)).toBe(5);
    expect(await all.goal(ask)).toMatchObject({ targetBooks: 30 });
    expect(await all.titles(ask)).toEqual(["İki", "Bir", "Üç"]);
  }
});

it("sends what a clock that is a little fast wrote down", async () => {
  const { server, atServer, phone, layer, reading } = await begun();
  server.now = () => new Date(Date.now() - 3_000);
  const started = await phone("POST", "/reading-sessions", {
    body: { readingId: reading.id, ...zone },
  });
  expect(started.status).toBe(201);
  const { id } = await jsonOf(started);
  const stopped = await phone("POST", `/reading-sessions/${id}/stop`, {
    body: { expectedRevision: 1 },
  });
  expect(stopped.status).toBe(200);
  await sent(layer);
  const there = await jsonOf(await atServer("GET", "/reading-sessions"));
  expect(there.active).toBeNull();
  expect(there.items).toHaveLength(1);
});

const MINUTE = 60_000;
for (const [words, ahead] of [
  ["five seconds", 5_000],
  ["ten minutes", 10 * MINUTE],
] as const) {
  /** Two clocks that go on together, one of them fast. */
  const fast = async () => {
    let passed = 0;
    const phoneNow = () => new Date(Date.now() + passed + ahead);
    const known = await begun({ now: phoneNow });
    known.server.now = () => new Date(Date.now() + passed);
    // It has just heard the server's time.
    await known.phone("GET", "/reading-sessions");
    const sessionAt = async () => {
      const list = await jsonOf(
        await known.atServer("GET", "/reading-sessions"),
      );
      expect(list.active).toBeNull();
      expect(list.items).toHaveLength(1);
      const { startedAt, endedAt } = list.items[0] ?? {};
      const end = Date.parse(String(endedAt));
      return {
        minutes: (end - Date.parse(String(startedAt))) / MINUTE,
        /** How long ago it ended, by the server's clock. */
        ago: (known.server.now().getTime() - end) / MINUTE,
      };
    };
    return {
      ...known,
      phoneNow,
      pass: (minutes: number) => {
        passed += minutes * MINUTE;
      },
      sessionAt,
    };
  };

  it(`keeps the length of a ride when the phone is ${words} ahead`, async () => {
    const { server, disk, phone, reading, pass, phoneNow, sessionAt } =
      await fast();
    server.isAway = true;
    const { id } = await jsonOf(
      await phone("POST", "/reading-sessions", {
        body: { readingId: reading.id, ...zone },
      }),
    );
    pass(30);
    await phone("POST", `/reading-sessions/${id}/stop`, {
      body: { expectedRevision: 1, note: "Metro" },
    });
    // The app was closed: it has to learn anew how far the clocks are apart.
    const again = await open(server, disk, phoneNow);
    server.isAway = false;
    again.hurry();
    await sent(again);
    const { minutes, ago } = await sessionAt();
    expect(minutes).toBeCloseTo(30, 1);
    expect(ago).toBeGreaterThanOrEqual(0);
    expect(ago).toBeLessThan(0.1);
  });

  it(`starts and stops at once when the phone is ${words} ahead`, async () => {
    const { server, phone, reading, layer, pass, sessionAt } = await fast();
    const started = await phone("POST", "/reading-sessions", {
      body: { readingId: reading.id, ...zone },
    });
    expect(started.status).toBe(201);
    const { id } = await jsonOf(started);
    await sent(layer);
    pass(7);
    // The answer to the end is lost, and the same end is sent again.
    server.losesAnswers = true;
    await phone("POST", `/reading-sessions/${id}/stop`, {
      body: { expectedRevision: 1 },
    });
    server.losesAnswers = false;
    layer.hurry();
    await sent(layer);
    const { minutes, ago } = await sessionAt();
    expect(minutes).toBeCloseTo(7, 1);
    expect(ago).toBeGreaterThanOrEqual(0);
  });

  it(`takes times entered by hand when the phone is ${words} ahead`, async () => {
    const { phone, reading, layer, phoneNow, sessionAt } = await fast();
    const end = phoneNow().getTime();
    const recorded = await phone("POST", "/reading-sessions/completed", {
      body: {
        sessionId: createUuidV7(Date.now()),
        readingId: reading.id,
        startedAt: new Date(end - 45 * MINUTE).toISOString(),
        endedAt: new Date(end).toISOString(),
        ...zone,
        timesKnown: true,
      },
    });
    expect(recorded.ok).toBe(true);
    await sent(layer);
    const { minutes, ago } = await sessionAt();
    expect(minutes).toBe(45);
    expect(ago).toBeGreaterThanOrEqual(0);
  });
}

it("starts and stops within a moment on either side of a full second", async () => {
  const { server, atServer, phone, reading, layer } = await begun();
  const second = Math.ceil(Date.now() / 1000) * 1000 + 1000;
  const moments = [980, 995, 998, 999, 1000, 1001, 1500, 1990, 1999];
  for (const [index, moment] of [...moments, ...moments].entries()) {
    vi.setSystemTime(second + index * 5_000 + moment);
    // A phone that is a little fast, as two changes within a moment make it.
    server.now = () => new Date(Date.now() - (index % 4) * 400);
    const started = await phone("POST", "/reading-sessions", {
      body: { readingId: reading.id, ...zone },
    });
    expect(started.status).toBe(201);
    const { id } = await jsonOf(started);
    const stopped = await phone("POST", `/reading-sessions/${id}/stop`, {
      body: { expectedRevision: 1 },
    });
    expect(stopped.status).toBe(200);
    await sent(layer);
  }
  const { active, items } = await jsonOf(
    await atServer("GET", "/reading-sessions?limit=50"),
  );
  expect(active).toBeNull();
  expect(items).toHaveLength(moments.length * 2);
  for (const { startedAt, endedAt } of items) {
    const length = Date.parse(String(endedAt)) - Date.parse(String(startedAt));
    expect(length).toBeGreaterThanOrEqual(0);
    expect(length).toBeLessThan(2_000);
  }
});

for (const [words, before, after] of [
  ["from ten minutes ahead", 10, 0],
  ["from ten minutes behind", -10, 0],
  ["to ten minutes ahead", 0, 10],
  ["to ten minutes behind", 0, -10],
] as const)
  for (const way of ["with", "without"] as const)
    it(`keeps the length when the clock is set ${words} while reading, ${way} a connection`, async () => {
      let passed = 0;
      let ahead = before;
      const time = (more: number) =>
        new Date(Date.now() + (passed + more) * MINUTE);
      const { server, atServer, phone, reading, layer } = await begun({
        now: () => time(ahead),
      });
      server.now = () => time(0);
      // The phone has just heard the server's time.
      await phone("GET", "/reading-sessions");
      server.isAway = way === "without";
      const { id } = await jsonOf(
        await phone("POST", "/reading-sessions", {
          body: { readingId: reading.id, ...zone },
        }),
      );
      passed = 30;
      ahead = after;
      const stopped = await phone("POST", `/reading-sessions/${id}/stop`, {
        body: { expectedRevision: 1 },
      });
      expect(stopped.status).toBe(200);
      server.isAway = false;
      layer.hurry();
      await sent(layer);
      const { active, items } = await jsonOf(
        await atServer("GET", "/reading-sessions"),
      );
      expect(active).toBeNull();
      const { startedAt, endedAt } = items[0] ?? {};
      expect(
        (Date.parse(String(endedAt)) - Date.parse(String(startedAt))) / MINUTE,
      ).toBeCloseTo(30, 1);
      expect(Date.parse(String(endedAt))).toBeLessThanOrEqual(
        time(0).getTime(),
      );
    });
