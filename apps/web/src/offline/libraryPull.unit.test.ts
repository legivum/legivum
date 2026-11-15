import { afterEach, describe, expect, it, vi } from "vitest";
import { createLegivumApiClient } from "../shared/api/apiClient";
import {
  createLibraryPullTransport,
  drainLibraryPull,
  type LibraryPullStore,
  type LibraryPullTransport,
} from "./libraryPull";
import {
  LibraryPullProtocolError,
  parseLibraryPullPage,
} from "./libraryPullProtocol";
import type { LibraryPullPage, LibrarySyncCheckpoint } from "./localDataStore";

const now = Date.parse("2026-11-15T12:00:00Z");
afterEach(() => {
  vi.restoreAllMocks();
});
function baseline(cursor = "baseline_cursor"): LibraryPullPage {
  return {
    phase: "Baseline",
    items: [],
    nextCursor: cursor,
    hasMore: true,
    offlineAccessExpiresAt: null,
  };
}
function caughtUp(): LibraryPullPage {
  return {
    phase: "Changes",
    items: [],
    nextCursor: "caught_up",
    hasMore: false,
    offlineAccessExpiresAt: new Date(now + 60_000).toISOString(),
  };
}
function boundary(cursor: string | null = null) {
  let checkpoint: LibrarySyncCheckpoint = {
    key: "libraries",
    revision: crypto.randomUUID(),
    authorityGeneration: crypto.randomUUID(),
    cursor,
    phase: cursor === null ? "Baseline" : "Changes",
    hasMore: true,
    offlineAccessExpiresAt: null,
    highWaterAt: now,
    maxChangeVersion: "0",
    fetchedAt: cursor === null ? null : new Date(now).toISOString(),
  };
  const store: LibraryPullStore = {
    initializeLibrarySync: vi.fn<LibraryPullStore["initializeLibrarySync"]>(
      () => Promise.resolve(checkpoint),
    ),
    readLibrarySyncCheckpoint: vi.fn<
      LibraryPullStore["readLibrarySyncCheckpoint"]
    >(() => Promise.resolve(checkpoint)),
    resetLibrarySync: vi.fn<LibraryPullStore["resetLibrarySync"]>(
      (expected) => {
        if (expected !== checkpoint.revision) return Promise.resolve(false);
        checkpoint = {
          ...checkpoint,
          revision: crypto.randomUUID(),
          cursor: null,
          phase: "Baseline",
          offlineAccessExpiresAt: null,
        };
        return Promise.resolve(true);
      },
    ),
    withdrawLibrarySyncAuthority: vi.fn<
      LibraryPullStore["withdrawLibrarySyncAuthority"]
    >((expected) => {
      if (expected !== checkpoint.authorityGeneration)
        return Promise.resolve(false);
      checkpoint = {
        ...checkpoint,
        revision: crypto.randomUUID(),
        cursor: null,
        phase: "Baseline",
        offlineAccessExpiresAt: null,
      };
      return Promise.resolve(true);
    }),
    applyLibraryPullPage: vi.fn<LibraryPullStore["applyLibraryPullPage"]>(
      (expected, page) => {
        if (expected !== checkpoint.revision) return Promise.resolve(false);
        checkpoint = {
          ...checkpoint,
          revision: crypto.randomUUID(),
          cursor: page.nextCursor,
          phase: page.phase,
          hasMore: page.hasMore,
          offlineAccessExpiresAt: page.offlineAccessExpiresAt,
        };
        return Promise.resolve(true);
      },
    ),
  };
  return { store, state: () => checkpoint };
}
const signal = () => new AbortController().signal;

describe("library feed transport", () => {
  it("uses the generated GET client, bounded size and opaque cursor unchanged", async () => {
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(
        new Response(JSON.stringify(baseline()), { status: 200 }),
      );
    const transport = createLibraryPullTransport(
      createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
    );
    expect((await transport("opaque_value", signal())).kind).toBe("page");
    const input = fetch.mock.calls[0]?.[0];
    if (!(input instanceof Request))
      throw new Error("Expected generated client request.");
    const url = new URL(input.url);
    expect(url.pathname).toBe("/api/v1/sync/libraries");
    expect(url.searchParams.get("limit")).toBe("100");
    expect(url.searchParams.get("cursor")).toBe("opaque_value");
    expect(input.method).toBe("GET");
    expect(input.cache).toBe("no-store");
  });

  it.each([
    [410, "legivum.sync.cursor_stale", "stale"],
    [400, "legivum.sync.cursor_invalid", "cursor-invalid"],
    [401, "unauthorized", "unauthorized"],
    [429, "rate_limited", "retryable"],
    [503, "unavailable", "retryable"],
    [400, "legivum.sync.limit_invalid", "invalid"],
    [410, "unrelated", "invalid"],
  ])(
    "classifies HTTP %i without disclosing the problem payload",
    async (status, code, kind) => {
      const fetch = vi
        .fn<typeof globalThis.fetch>()
        .mockResolvedValue(
          new Response(
            JSON.stringify({ code, detail: "private_response_canary" }),
            { status },
          ),
        );
      const transport = createLibraryPullTransport(
        createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
      );
      expect(await transport(null, signal())).toEqual({ kind });
    },
  );

  it("rejects malformed successful JSON without treating it as a transport outage", async () => {
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(
        new Response("invalid_json_private_canary", { status: 200 }),
      );
    expect(
      await createLibraryPullTransport(
        createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
      )(null, signal()),
    ).toEqual({ kind: "invalid" });
  });

  it.each(["<html>sign in</html>", ""])(
    "classifies raw non-JSON 401 by status before inspecting its body",
    async (body) => {
      const fetch = vi.fn<typeof globalThis.fetch>().mockResolvedValue(
        new Response(body, {
          status: 401,
          headers: { "Content-Type": "text/html" },
        }),
      );
      const transport = createLibraryPullTransport(
        createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
      );
      expect(await transport(null, signal())).toEqual({ kind: "unauthorized" });
    },
  );

  it("does not send an aborted request", async () => {
    const fetch = vi.fn<typeof globalThis.fetch>();
    const controller = new AbortController();
    controller.abort();
    expect(
      await createLibraryPullTransport(
        createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
      )(null, controller.signal),
    ).toEqual({ kind: "cancelled" });
    expect(fetch).not.toHaveBeenCalled();
  });

  it.each([
    { ...baseline(), phase: "unknown" },
    { ...baseline(), nextCursor: "bad\nprivate_cursor" },
    { ...baseline(), nextCursor: "x".repeat(2_049) },
    { ...baseline(), hasMore: false },
    {
      ...baseline(),
      offlineAccessExpiresAt: new Date(now + 1_000).toISOString(),
    },
    { ...caughtUp(), offlineAccessExpiresAt: null },
    {
      ...baseline(),
      items: [
        {
          libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
          state: "Removed",
          version: "1",
          library: null,
        },
      ],
    },
    {
      ...caughtUp(),
      items: [
        {
          libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
          state: "Removed",
          version: "01",
        },
      ],
    },
    {
      ...caughtUp(),
      items: [
        {
          libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
          state: "Removed",
          version: "9223372036854775808",
        },
      ],
    },
    {
      ...caughtUp(),
      items: [
        {
          libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
          state: "Removed",
          version: 1,
        },
      ],
    },
  ])(
    "rejects malformed external page shapes with a contentless error",
    (value) => {
      expect(() => parseLibraryPullPage(value)).toThrow(
        "Invalid library sync response or checkpoint.",
      );
    },
  );
});

describe("bounded durable library feed drain", () => {
  it("caps a run at twenty requests and resumes a larger finite backlog", async () => {
    const { store, state } = boundary();
    let count = 0;
    const transport = vi.fn<LibraryPullTransport>(() => {
      count += 1;
      return Promise.resolve({
        kind: "page",
        page: count === 23 ? caughtUp() : baseline(`page_${count.toString()}`),
      });
    });
    expect(
      await drainLibraryPull({ store, transport, now: () => now }),
    ).toMatchObject({ status: "more", requests: 20, applied: 20 });
    expect(state().cursor).toBe("page_20");
    expect(
      await drainLibraryPull({ store, transport, now: () => now }),
    ).toMatchObject({ status: "caught-up", requests: 3, applied: 3 });
    expect(transport).toHaveBeenCalledTimes(23);
  });

  it.each(["stale", "cursor-invalid"] as const)(
    "recovers a stored %s cursor once without recreating personal writes",
    async (kind) => {
      const { store } = boundary("old_cursor");
      const transport = vi
        .fn<LibraryPullTransport>()
        .mockResolvedValueOnce({ kind })
        .mockResolvedValueOnce({ kind: "page", page: baseline() })
        .mockResolvedValueOnce({ kind: "page", page: caughtUp() });
      expect(
        await drainLibraryPull({ store, transport, now: () => now }),
      ).toMatchObject({
        status: "caught-up",
        requests: 3,
        applied: 2,
        visibleChanged: true,
      });
      expect(store.resetLibrarySync).toHaveBeenCalledTimes(1);
      expect(transport.mock.calls.map(([cursor]) => cursor)).toEqual([
        "old_cursor",
        null,
        "baseline_cursor",
      ]);
    },
  );

  it("does not create an endless stale baseline loop", async () => {
    const { store } = boundary("old_cursor");
    const transport = vi
      .fn<LibraryPullTransport>()
      .mockResolvedValue({ kind: "stale" });
    expect(
      await drainLibraryPull({ store, transport, now: () => now }),
    ).toMatchObject({ status: "invalid", requests: 2 });
    expect(store.resetLibrarySync).toHaveBeenCalledTimes(1);
  });

  it("withdraws offline authority on 401 and stops the run", async () => {
    const { store, state } = boundary("old_cursor");
    expect(
      await drainLibraryPull({
        store,
        transport: () => Promise.resolve({ kind: "unauthorized" }),
        now: () => now,
      }),
    ).toMatchObject({
      status: "unauthorized",
      visibleChanged: true,
      requests: 1,
    });
    expect(state().cursor).toBeNull();
    expect(state().offlineAccessExpiresAt).toBeNull();
  });

  it("preserves the durable cursor after a network outage", async () => {
    const { store, state } = boundary("saved_cursor");
    const previous = state();
    expect(
      await drainLibraryPull({
        store,
        transport: () => Promise.resolve({ kind: "retryable" }),
        now: () => now,
      }),
    ).toMatchObject({ status: "retryable", requests: 1, applied: 0 });
    expect(state()).toEqual(previous);
    expect(store.resetLibrarySync).not.toHaveBeenCalled();
  });

  it("returns after a CAS loser without applying a response twice", async () => {
    const { store } = boundary();
    vi.mocked(store.applyLibraryPullPage).mockResolvedValue(false);
    expect(
      await drainLibraryPull({
        store,
        transport: () => Promise.resolve({ kind: "page", page: baseline() }),
        now: () => now,
      }),
    ).toMatchObject({ status: "more", requests: 1, applied: 0 });
  });

  it.each([
    new DOMException("simulated quota", "QuotaExceededError"),
    new LibraryPullProtocolError(),
  ])(
    "does not hide local storage or protocol failures behind retries",
    async (error) => {
      const { store } = boundary();
      vi.mocked(store.applyLibraryPullPage).mockRejectedValue(error);
      expect(
        await drainLibraryPull({
          store,
          transport: () => Promise.resolve({ kind: "page", page: baseline() }),
          now: () => now,
        }),
      ).toMatchObject({
        status:
          error instanceof LibraryPullProtocolError
            ? "invalid"
            : "storage-error",
        applied: 0,
      });
      expect(store.resetLibrarySync).not.toHaveBeenCalled();
    },
  );

  it("cancels before page application when its scope changes during the request", async () => {
    const { store } = boundary();
    const controller = new AbortController();
    const transport: LibraryPullTransport = () => {
      controller.abort();
      return Promise.resolve({ kind: "page", page: baseline() });
    };
    expect(
      await drainLibraryPull({
        store,
        transport,
        signal: controller.signal,
        now: () => now,
      }),
    ).toMatchObject({ status: "cancelled", applied: 0 });
    expect(store.applyLibraryPullPage).not.toHaveBeenCalled();
  });

  it("rejects a late timed-out page before it can advance the cursor", async () => {
    const { store, state } = boundary();
    const before = state();
    const deadline = new AbortController();
    vi.spyOn(AbortSignal, "timeout").mockReturnValue(deadline.signal);
    const transport: LibraryPullTransport = () => {
      deadline.abort(new DOMException("Request deadline", "TimeoutError"));
      return Promise.resolve({ kind: "page", page: baseline() });
    };
    expect(
      await drainLibraryPull({ store, transport, now: () => now }),
    ).toMatchObject({ status: "retryable", requests: 1, applied: 0 });
    expect(state()).toEqual(before);
    expect(store.applyLibraryPullPage).not.toHaveBeenCalled();
  });

  it("classifies a generated-client request deadline as retryable rather than scope cancellation", async () => {
    const { store } = boundary();
    const deadline = new AbortController();
    vi.spyOn(AbortSignal, "timeout").mockReturnValue(deadline.signal);
    const fetch: typeof globalThis.fetch = () => {
      deadline.abort(new DOMException("Request deadline", "TimeoutError"));
      return Promise.reject(
        new DOMException("Request deadline", "TimeoutError"),
      );
    };
    const transport = createLibraryPullTransport(
      createLegivumApiClient({ baseUrl: "https://library.example", fetch }),
    );
    expect(
      await drainLibraryPull({ store, transport, now: () => now }),
    ).toMatchObject({ status: "retryable", requests: 1, applied: 0 });
    expect(store.applyLibraryPullPage).not.toHaveBeenCalled();
  });

  it("returns at the request deadline even when a transport never completes", async () => {
    const { store } = boundary();
    const deadline = new AbortController();
    vi.spyOn(AbortSignal, "timeout").mockReturnValue(deadline.signal);
    const transport: LibraryPullTransport = () => {
      deadline.abort(new DOMException("Request deadline", "TimeoutError"));
      return new Promise(() => undefined);
    };
    expect(
      await drainLibraryPull({ store, transport, now: () => now }),
    ).toMatchObject({ status: "retryable", applied: 0, requests: 1 });
    expect(store.applyLibraryPullPage).not.toHaveBeenCalled();
  });

  it.each([0, 21, 1.5, Number.NaN])(
    "rejects invalid request budgets before network or storage",
    async (limit) => {
      const { store } = boundary();
      const transport = vi.fn<LibraryPullTransport>();
      await expect(
        drainLibraryPull({ store, transport, limit }),
      ).rejects.toThrow(RangeError);
      expect(transport).not.toHaveBeenCalled();
      expect(store.initializeLibrarySync).not.toHaveBeenCalled();
    },
  );
});
