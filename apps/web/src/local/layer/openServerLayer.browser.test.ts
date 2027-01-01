import Dexie from "dexie";
import { http, HttpResponse } from "msw";
import { afterEach, expect, it, vi } from "vitest";

import { openDexieLocalDataStore } from "../../offline/dexieLocalDataStore";
import {
  deletePartitions,
  readingOperation,
  seedPartition,
} from "../../offline/offlineSessionTestSupport";
import { apiWorker } from "../../test/mocks/apiWorker";
import { openServerLayer } from "./openServerLayer";

afterEach(async () => {
  await deletePartitions();
});

const scope = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
  instanceOrigin: window.location.origin,
};

async function saved() {
  const name = await seedPartition(scope);
  const database = new Dexie(name);
  await database.open();
  await database.table("layer").clear();
  return { name, database };
}

it("takes progress over that waited before there was a layer", async () => {
  const { database } = await saved();
  const sent: unknown[] = [];
  apiWorker.use(
    http.put("/api/v1/sync/operations/:id/reading-progress", ({ params }) => {
      sent.push(params.id);
      return HttpResponse.json({ outcome: "Applied", resultingRevision: 9 });
    }),
    http.get("/api/v1/readings", () =>
      HttpResponse.json({ items: [], nextCursor: null }),
    ),
    ...["reading-notes", "reading-goals/:year", "to-read", "to-read/works"].map(
      (path) =>
        http.get(`/api/v1/${path}`, () =>
          HttpResponse.json({ status: 503 }, { status: 503 }),
        ),
    ),
    http.get("/api/v1/readings/:id", () =>
      HttpResponse.json({ status: 404 }, { status: 404 }),
    ),
  );
  await database.table("readingProgressOutbox").add({
    ...readingOperation,
    state: "Conflict",
  });
  database.close();

  const store = await openDexieLocalDataStore(scope);
  const first = await openServerLayer(scope, store);
  // It waits here now, and there no more; a second start finds it here.
  expect(first.layer.waiting.map(({ id }) => id)).toEqual([
    readingOperation.operationId,
  ]);
  expect(await store.listReadingProgressOutbox()).toEqual([]);
  expect(await store.countUnsyncedInput()).toBe(1);
  first.close();

  const second = await openServerLayer(scope, store);
  expect(second.layer.waiting).toHaveLength(1);
  second.layer.connect((...request) => globalThis.fetch(...request));
  await vi.waitFor(() => {
    expect(second.layer.waiting).toEqual([]);
  });
  expect(sent).toEqual([readingOperation.operationId]);
  expect(await store.countUnsyncedInput()).toBe(0);
  second.close();
  store.close();
});

it("lets two tabs work on the same records", async () => {
  const { database } = await saved();
  database.close();
  const reading = {
    id: "0198ba45-4b40-7d87-b299-5099e34e0a01",
    workId: "0198ba45-4b40-7d87-b299-5099e34e0a06",
    title: "The Republic",
    createdAt: "2026-08-17T12:00:00Z",
    updatedAt: "2026-08-17T12:00:00Z",
    attempts: [],
    isHistoryTruncated: false,
  };
  const stores = [
    await openDexieLocalDataStore(scope),
    await openDexieLocalDataStore(scope),
  ] as const;
  const one = await openServerLayer(scope, stores[0]);
  const two = await openServerLayer(scope, stores[1]);
  const address = `${scope.instanceOrigin}/api/v1`;
  await one.layer.learn(
    `${address}/readings/${reading.id}`,
    HttpResponse.json(reading),
  );
  const start = (layer: typeof one.layer) =>
    layer.fetch(`${address}/reading-sessions`, {
      method: "POST",
      body: JSON.stringify({
        readingId: reading.id,
        timeZoneId: "UTC",
        utcOffsetMinutes: 0,
      }),
    });
  const started = (await (await start(one.layer)).json()) as { id: string };
  await vi.waitFor(() => {
    expect(two.layer.waiting).toHaveLength(1);
  });
  // The other tab knows the timer, so a second one does not start.
  const again = (await (await start(two.layer)).json()) as { id: string };
  expect(again.id).toBe(started.id);
  for (const { close } of [one, two]) close();
  for (const store of stores) store.close();
});
