import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  drainLibraryPull,
  type LibraryPullResult,
  type LibraryPullStore,
} from "./libraryPull";
import {
  libraryPullRetryDelay,
  startLibraryPullSession,
  type LibraryPullSession,
  type LibraryPullTimer,
} from "./libraryPullSession";
import type { LibrarySyncCheckpoint } from "./localDataStore";

vi.mock("./libraryPull", () => ({ drainLibraryPull: vi.fn() }));
const drain = vi.mocked(drainLibraryPull);
const sessions: LibraryPullSession[] = [];
const startAt = Date.parse("2026-11-15T12:00:00Z");
const ownFence = "11111111-1111-4111-8111-111111111111";
const channels: FakeChannel[] = [];
class FakeChannel {
  onmessage: ((event: MessageEvent<unknown>) => void) | null = null;
  postMessage = vi.fn<(value: unknown) => void>();
  close = vi.fn();
  constructor(readonly name: string) {
    channels.push(this);
  }
}
beforeEach(() => {
  drain.mockReset();
  drain.mockResolvedValue(outcome("caught-up"));
  vi.stubGlobal("window", new EventTarget());
  vi.stubGlobal("BroadcastChannel", FakeChannel);
});
afterEach(() => {
  for (const session of sessions.splice(0)) session.stop();
  channels.splice(0);
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});
function outcome(status: LibraryPullResult["status"]): LibraryPullResult {
  return { status, requests: 1, applied: 0, visibleChanged: false };
}
async function flush() {
  for (let turn = 0; turn < 20; turn += 1) await Promise.resolve();
}
function setup(authorized = false) {
  let at = startAt;
  let nextId = 0;
  const tasks = new Map<number, { at: number; callback: () => void }>();
  const timer: LibraryPullTimer = {
    set: (callback, delay) => {
      const id = ++nextId;
      tasks.set(id, { at: at + delay, callback });
      return id;
    },
    clear: (id) => {
      tasks.delete(id);
    },
  };
  let checkpoint: LibrarySyncCheckpoint = {
    key: "libraries",
    revision: crypto.randomUUID(),
    authorityGeneration: ownFence,
    cursor: "saved_cursor",
    phase: "Changes",
    hasMore: !authorized,
    offlineAccessExpiresAt: authorized
      ? new Date(startAt + 1_000).toISOString()
      : null,
    highWaterAt: startAt,
    maxChangeVersion: "0",
    fetchedAt: new Date(startAt).toISOString(),
  };
  const store: LibraryPullStore = {
    readLibrarySyncCheckpoint: vi.fn(() => Promise.resolve(checkpoint)),
    initializeLibrarySync: () => Promise.resolve(checkpoint),
    resetLibrarySync: () => Promise.resolve(true),
    withdrawLibrarySyncAuthority: () => Promise.resolve(true),
    applyLibraryPullPage: () => Promise.resolve(true),
  };
  const changed = vi.fn();
  const unauthorized = vi.fn();
  let online = true;
  const session = startLibraryPullSession({
    store,
    authorityGeneration: ownFence,
    channelName: "opaque_partition:library-sync",
    transport: () => Promise.resolve({ kind: "invalid" }),
    onChange: changed,
    onUnauthorized: unauthorized,
    now: () => at,
    random: () => 0.5,
    online: () => online,
    timer,
  });
  sessions.push(session);
  return {
    session,
    store,
    changed,
    unauthorized,
    tasks,
    setTime(value: number) {
      at = value;
    },
    setOnline(value: boolean) {
      online = value;
    },
    checkpoint(value: Partial<LibrarySyncCheckpoint>) {
      checkpoint = { ...checkpoint, ...value };
    },
    fire() {
      const entry = [...tasks.entries()].sort(
        (a, b) => a[1].at - b[1].at || a[0] - b[0],
      )[0];
      if (entry === undefined) throw new Error("Expected a scheduled task.");
      tasks.delete(entry[0]);
      at = entry[1].at;
      entry[1].callback();
    },
    delays() {
      return [...tasks.values()]
        .map((task) => task.at - at)
        .sort((a, b) => a - b);
    },
  };
}

describe("library pull lifecycle", () => {
  it("yields before continuing a capped backlog and then polls with jitter", async () => {
    drain
      .mockResolvedValueOnce(outcome("more"))
      .mockResolvedValueOnce(outcome("caught-up"));
    const test = setup();
    test.fire();
    await flush();
    expect(drain).toHaveBeenCalledTimes(1);
    expect(test.delays()).toEqual([0]);
    test.fire();
    await flush();
    expect(drain).toHaveBeenCalledTimes(2);
    expect(test.delays()).toEqual([65_000]);
  });
  it("coalesces repeated wake events while a request is active", async () => {
    let complete: (value: LibraryPullResult) => void = () => undefined;
    drain.mockReturnValueOnce(
      new Promise((resolve) => {
        complete = resolve;
      }),
    );
    const test = setup();
    test.fire();
    await flush();
    test.session.wake();
    test.session.wake();
    test.session.wake();
    await flush();
    expect(drain).toHaveBeenCalledTimes(1);
    expect(test.tasks.size).toBe(0);
    complete(outcome("caught-up"));
    await flush();
    expect(test.delays()).toEqual([0]);
    test.fire();
    await flush();
    expect(drain).toHaveBeenCalledTimes(2);
  });
  it("stops automatic retries after eight failures and permits an explicit wake", async () => {
    drain.mockResolvedValue(outcome("retryable"));
    const test = setup();
    for (let index = 0; index < 8; index += 1) {
      test.fire();
      await flush();
    }
    expect(drain).toHaveBeenCalledTimes(8);
    expect(test.tasks.size).toBe(0);
    test.session.wake();
    test.fire();
    await flush();
    expect(drain).toHaveBeenCalledTimes(9);
    expect(test.delays()).toEqual([5_000]);
  });
  it("keeps its own authenticated fence even if another login updates the checkpoint", async () => {
    const test = setup();
    test.checkpoint({
      authorityGeneration: "22222222-2222-4222-8222-222222222222",
    });
    test.fire();
    await flush();
    expect(drain.mock.calls[0]?.[0].authorityGeneration).toBe(ownFence);
  });
  it("withdraws the session and all timers after unauthorized", async () => {
    drain.mockResolvedValue(outcome("unauthorized"));
    const test = setup(true);
    test.fire();
    await flush();
    expect(test.unauthorized).toHaveBeenCalledTimes(1);
    expect(test.tasks.size).toBe(0);
    test.session.wake();
    window.dispatchEvent(new Event("focus"));
    expect(test.tasks.size).toBe(0);
    expect(drain).toHaveBeenCalledTimes(1);
    expect(channels[0]?.close).toHaveBeenCalledTimes(1);
  });
  it("invalidates a mounted view at lease expiry using only checkpoint observation", async () => {
    const test = setup(true);
    test.fire();
    await flush();
    expect(test.delays()).toEqual([1_000, 65_000]);
    test.fire();
    await flush();
    expect(test.changed).toHaveBeenCalledTimes(1);
    expect(test.store.readLibrarySyncCheckpoint).toHaveBeenCalledWith(
      startAt + 1_000,
    );
  });
  it("rechecks clock rollback when the window regains focus", async () => {
    const test = setup(true);
    test.fire();
    await flush();
    test.setTime(startAt - 1);
    window.dispatchEvent(new Event("focus"));
    test.fire();
    await flush();
    expect(test.changed).toHaveBeenCalled();
    expect(test.store.readLibrarySyncCheckpoint).toHaveBeenCalledWith(
      startAt - 1,
    );
  });
  it("aborts on disconnect and resumes after an online event", async () => {
    let complete: (value: LibraryPullResult) => void = () => undefined;
    drain.mockReturnValueOnce(
      new Promise((resolve) => {
        complete = resolve;
      }),
    );
    const test = setup();
    test.fire();
    await flush();
    test.setOnline(false);
    window.dispatchEvent(new Event("offline"));
    expect(drain.mock.calls[0]?.[0].signal?.aborted).toBe(true);
    complete(outcome("cancelled"));
    await flush();
    expect(test.tasks.size).toBe(0);
    test.setOnline(true);
    window.dispatchEvent(new Event("online"));
    test.fire();
    await flush();
    expect(drain).toHaveBeenCalledTimes(2);
  });
  it("publishes a contentless notification and ignores unrelated channel messages", async () => {
    drain.mockImplementationOnce((options) => {
      options.onVisibleChange?.("data");
      return Promise.resolve(outcome("caught-up"));
    });
    const test = setup();
    test.fire();
    await flush();
    expect(channels[0]?.name).toBe("opaque_partition:library-sync");
    expect(channels[0]?.postMessage).toHaveBeenCalledWith("changed");
    test.changed.mockClear();
    channels[0]?.onmessage?.(
      new MessageEvent("message", { data: { cursor: "foreign_canary" } }),
    );
    await flush();
    expect(test.changed).not.toHaveBeenCalled();
  });
  it("ignores late results and callbacks after stop", async () => {
    let complete: (value: LibraryPullResult) => void = () => undefined;
    drain.mockReturnValueOnce(
      new Promise((resolve) => {
        complete = resolve;
      }),
    );
    const test = setup();
    test.fire();
    await flush();
    test.session.stop();
    drain.mock.calls[0]?.[0].onVisibleChange?.("data");
    complete(outcome("caught-up"));
    await flush();
    expect(test.changed).not.toHaveBeenCalled();
    expect(test.tasks.size).toBe(0);
  });
  it.each([1, 2, 8, 30])("bounds exponential retry delay %i", (failure) => {
    const delay = libraryPullRetryDelay(failure, 0.5);
    expect(delay).toBeGreaterThanOrEqual(5_000);
    expect(delay).toBeLessThanOrEqual(300_000);
  });
  it.each([
    [0, 0.5],
    [1, -1],
    [1, Number.NaN],
  ])("rejects invalid retry input", (failure, random) => {
    expect(() => libraryPullRetryDelay(failure, random)).toThrow(RangeError);
  });
});
