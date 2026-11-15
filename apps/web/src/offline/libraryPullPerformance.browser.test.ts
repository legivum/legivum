import Dexie from "dexie";
import { expect, it } from "vitest";
import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import type { LibraryPullPage, LocalDataStore } from "./localDataStore";

function distribution(samples: readonly number[]) {
  const sorted = [...samples].sort((a, b) => a - b);
  return {
    samples: sorted.length,
    p50Ms: sorted[Math.ceil(sorted.length * 0.5) - 1],
    p95Ms: sorted[Math.ceil(sorted.length * 0.95) - 1],
  };
}

async function checkpointOf(store: LocalDataStore) {
  const checkpoint = await store.readLibrarySyncCheckpoint();
  if (checkpoint === null) throw new Error("Missing performance checkpoint.");
  return checkpoint;
}

it("measures bounded library sync operations with 10,000 projections", async () => {
  const name = `legivum-offline-sync-perf-${crypto.randomUUID()}`;
  const store = await openDexieLocalDataStore(
    {
      accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de6",
      instanceOrigin: "https://library.example",
    },
    { databaseName: name },
  );
  const at = Date.now();
  const applySamples: number[] = [];
  const readSamples: number[] = [];
  const mutationSamples: number[] = [];
  let failures = 0;
  const library = (index: number) => ({
    id: `01989d56-e1db-7d8f-8f38-${index.toString(16).padStart(12, "0")}`,
    name: `Fixture shelf ${index.toString()}`,
    description: null,
    isVisibleOnProfile: false,
    role: "Owner",
    createdAt: "2026-01-01T00:00:00Z",
    joinedAt: "2026-01-01T00:00:00Z",
  });
  try {
    let checkpoint = await store.initializeLibrarySync(at);
    for (let batch = 0; batch < 100; batch += 1) {
      const items: LibraryPullPage["items"] = Array.from(
        { length: 100 },
        (_, offset) => {
          const index = batch * 100 + offset + 1;
          const projection = library(index);
          return {
            libraryId: projection.id,
            version: index.toString(),
            state: "Upserted",
            library: projection,
          };
        },
      );
      const started = performance.now();
      const committed = await store.applyLibraryPullPage(
        checkpoint.revision,
        {
          phase: "Baseline",
          items,
          nextCursor: `perf_baseline_${batch.toString()}`,
          hasMore: true,
          offlineAccessExpiresAt: null,
        },
        at,
      );
      applySamples.push(performance.now() - started);
      expect(committed).toBe(true);
      checkpoint = await checkpointOf(store);
    }
    expect(
      await store.applyLibraryPullPage(
        checkpoint.revision,
        {
          phase: "Changes",
          items: [],
          nextCursor: "perf_caught_up",
          hasMore: false,
          offlineAccessExpiresAt: new Date(at + 86_400_000).toISOString(),
        },
        at,
      ),
    ).toBe(true);
    // Warm up before measuring the fixed-size offline projection.
    await store.readLibraryPage(null, at);
    for (let index = 0; index < 200; index += 1) {
      const started = performance.now();
      const page = await store.readLibraryPage(null, at);
      readSamples.push(performance.now() - started);
      expect(page?.items).toHaveLength(100);
      expect(page?.nextCursor).toBeNull();
    }
    for (let index = 0; index < 100; index += 1) {
      checkpoint = await checkpointOf(store);
      const started = performance.now();
      expect(
        await store.applyLibraryPullPage(
          checkpoint.revision,
          {
            phase: "Changes",
            items: [
              {
                libraryId: library(index + 1).id,
                version: (10_001 + index).toString(),
                state: "Removed",
              },
            ],
            nextCursor: `perf_change_${index.toString()}`,
            hasMore: false,
            offlineAccessExpiresAt: new Date(at + 86_400_000).toISOString(),
          },
          at,
        ),
      ).toBe(true);
      mutationSamples.push(performance.now() - started);
    }
    const db = new Dexie(name);
    await db.open();
    try {
      expect(await db.table("librarySyncItems").count()).toBe(9_900);
    } finally {
      db.close();
    }
    checkpoint = await checkpointOf(store);
    const resetStarted = performance.now();
    expect(await store.resetLibrarySync(checkpoint.revision, at)).toBe(true);
    const resetMs = performance.now() - resetStarted;
    console.info(
      `M2-PULL-003 performance: ${JSON.stringify({
        dataset: 10_000,
        maxPageItems: 100,
        errors: failures,
        baselineApply: distribution(applySamples),
        offlineRead: distribution(readSamples),
        indexedRemoval: distribution(mutationSamples),
        resetSingleObservationMs: resetMs,
        userAgent: navigator.userAgent,
        hardwareConcurrency: navigator.hardwareConcurrency,
      })}`,
    );
  } catch (error) {
    failures += 1;
    console.info(
      `M2-PULL-003 performance failure: ${JSON.stringify({ errors: failures, completedApply: applySamples.length, completedRead: readSamples.length, completedRemoval: mutationSamples.length })}`,
    );
    throw error;
  } finally {
    store.close();
    await Dexie.delete(name);
  }
}, 30_000);
