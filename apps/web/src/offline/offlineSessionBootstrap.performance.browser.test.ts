import { cleanup, render, waitFor } from "@testing-library/react";
import { createElement, useEffect, useMemo, type ReactNode } from "react";
import { afterEach, expect, it } from "vitest";

import { AuthProvider, useAuth } from "../modules/identity-access";
import { apiWorker } from "../test/mocks/apiWorker";
import { authenticatedMe, unreachableMe } from "../test/mocks/identityHandlers";
import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import {
  deletePartitions,
  offlineLibraryId,
} from "./offlineSessionTestSupport";
import { useLocalDataStore } from "./offlineDataContext";
import { OfflineDataProvider } from "./OfflineDataProvider";
import { createSessionRecords } from "./sessionHint";

const OBSERVATIONS = 20;

function distribution(samples: readonly number[]) {
  const sorted = [...samples].sort((a, b) => a - b);
  return {
    samples: sorted.length,
    p50Ms: sorted[Math.ceil(sorted.length * 0.5) - 1],
    p95Ms: sorted[Math.ceil(sorted.length * 0.95) - 1],
  };
}

function StatusProbe({ onStatus }: { readonly onStatus: (s: string) => void }) {
  const { status } = useAuth();
  onStatus(status);
  return null;
}

function tree(children: ReactNode) {
  return createElement(AuthProvider, null, children);
}

afterEach(async () => {
  cleanup();
  window.localStorage.clear();
  await deletePartitions();
});

// (b) Online bootstrap: render → authenticated. The before value is measured on
// unchanged main@55a3e0f; the after value adds the session hint read and write.
it("measures the online bootstrap until the session is authenticated", async () => {
  apiWorker.use(authenticatedMe());
  const samples: number[] = [];
  for (let run = 0; run <= OBSERVATIONS; run += 1) {
    let status = "loading";
    const started = performance.now();
    render(tree(createElement(StatusProbe, { onStatus: (s) => (status = s) })));
    await waitFor(
      () => {
        expect(status).toBe("authenticated");
      },
      {
        timeout: 5000,
        interval: 1,
      },
    );
    const elapsed = performance.now() - started;
    cleanup();
    window.localStorage.clear();
    // The first observation warms up module and worker caches.
    if (run > 0) samples.push(elapsed);
  }
  const result = { onlineBootstrap: distribution(samples) };
  console.info(`M2-AUTH-001 performance ${JSON.stringify(result)}`);
  expect(samples).toHaveLength(OBSERVATIONS);
});

// (a) No network: render → offline session → first library page, from a
// partition of 10,000 libraries. There is no before value; main has no offline
// launch.
it("measures an offline launch until the first library page", async () => {
  const LIBRARIES = 10_000;
  const PAGE = 100;
  const scope = {
    accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
    instanceOrigin: window.location.origin,
  };
  const seed = await openDexieLocalDataStore(scope);
  const at = Date.now();
  let checkpoint = await seed.initializeLibrarySync(at);
  const apply = async (
    page: Parameters<typeof seed.applyLibraryPullPage>[1],
  ) => {
    expect(await seed.applyLibraryPullPage(checkpoint.revision, page, at)).toBe(
      true,
    );
    const next = await seed.readLibrarySyncCheckpoint();
    if (next === null) throw new Error("Missing seeded checkpoint.");
    checkpoint = next;
  };
  for (let start = 0; start < LIBRARIES; start += PAGE)
    await apply({
      phase: "Baseline",
      items: Array.from({ length: PAGE }, (_, index) => {
        const number = start + index;
        const id = `${offlineLibraryId.slice(0, 24)}${number.toString(16).padStart(12, "0")}`;
        return {
          libraryId: id,
          state: "Upserted" as const,
          version: String(number + 1),
          library: {
            id,
            name: `Shelf ${String(number)}`,
            description: null,
            isVisibleOnProfile: false,
            role: "Owner",
            createdAt: "2026-01-01T00:00:00Z",
            joinedAt: "2026-01-01T00:00:00Z",
          },
        };
      }),
      nextCursor: `seed_${String(start)}`,
      hasMore: true,
      offlineAccessExpiresAt: null,
    });
  await apply({
    phase: "Changes",
    items: [],
    nextCursor: "seed_changes",
    hasMore: false,
    offlineAccessExpiresAt: new Date(at + 3_600_000).toISOString(),
  });
  seed.close();

  createSessionRecords(window.localStorage, window.location.origin).writeHint({
    accountId: scope.accountId,
    username: "Reader",
    verifiedAt: at,
  });
  apiWorker.use(unreachableMe());

  function FirstPage({ onPage }: { readonly onPage: (count: number) => void }) {
    const { account, apiClient, sessionVerification, status } = useAuth();
    const accountId =
      status === "authenticated" ? account?.accountId : undefined;
    const openScope = useMemo(
      () => (accountId === undefined ? null : { ...scope, accountId }),
      [accountId],
    );
    return createElement(OfflineDataProvider, {
      scope: openScope,
      client: apiClient,
      pullEnabled: sessionVerification === "verified",
      children: createElement(ReadPage, { onPage }),
    });
  }
  const samples: number[] = [];
  for (let run = 0; run <= OBSERVATIONS; run += 1) {
    let count = 0;
    const started = performance.now();
    render(tree(createElement(FirstPage, { onPage: (n) => (count = n) })));
    await waitFor(
      () => {
        expect(count).toBe(PAGE);
      },
      { timeout: 5000, interval: 1 },
    );
    const elapsed = performance.now() - started;
    cleanup();
    if (run > 0) samples.push(elapsed);
  }
  const result = { offlineLaunch: distribution(samples) };
  console.info(`M2-AUTH-001 performance ${JSON.stringify(result)}`);
  expect(samples).toHaveLength(OBSERVATIONS);
}, 60_000);

function ReadPage({ onPage }: { readonly onPage: (count: number) => void }) {
  const { store } = useLocalDataStore();
  useEffect(() => {
    void store?.readLibraryPage(null).then((page) => {
      onPage(page?.items.length ?? 0);
    });
  }, [onPage, store]);
  return null;
}
