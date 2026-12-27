import {
  drainLibraryPull,
  type LibraryPullStore,
  type LibraryPullChange,
  type LibraryPullTransport,
} from "./libraryPull";

const AUTOMATIC_FAILURE_LIMIT = 8;
const CLOCK_CHECK_INTERVAL_MS = 60_000;

export interface LibraryPullTimer {
  set(callback: () => void, delayMs: number): number;
  clear(token: number): void;
}
export interface LibraryPullSession {
  wake(): void;
  stop(): void;
}

export function libraryPullRetryDelay(failure: number, random: number): number {
  if (
    !Number.isInteger(failure) ||
    failure < 1 ||
    !Number.isFinite(random) ||
    random < 0 ||
    random > 1
  )
    throw new RangeError("Invalid library pull retry parameters.");
  return Math.min(
    300_000,
    Math.round(5_000 * 2 ** Math.min(failure - 1, 30) * (0.8 + random * 0.4)),
  );
}

/** A session owns timers and requests, while the store owns all durable progress. */
export function startLibraryPullSession({
  store,
  transport,
  authorityGeneration,
  channelName,
  onChange,
  onUnauthorized,
  onCaughtUp,
  online = () => navigator.onLine,
  now = Date.now,
  random = Math.random,
  timer = {
    set: (callback, delay) => window.setTimeout(callback, delay),
    clear: (token) => {
      window.clearTimeout(token);
    },
  },
}: {
  readonly store: LibraryPullStore;
  readonly transport: LibraryPullTransport;
  readonly authorityGeneration: string;
  readonly channelName: string;
  readonly onChange: (change: LibraryPullChange) => void;
  readonly onUnauthorized: () => void;
  /** The libraries are in step with the server; the signal ends with them. */
  readonly onCaughtUp?: (signal: AbortSignal) => void;
  readonly online?: () => boolean;
  readonly now?: () => number;
  readonly random?: () => number;
  readonly timer?: LibraryPullTimer;
}): LibraryPullSession {
  let stopped = false;
  let authStopped = false;
  let running = false;
  let requested = false;
  let failures = 0;
  let runTimer: number | undefined;
  let expiryTimer: number | undefined;
  let request: AbortController | null = null;
  const session = new AbortController();
  let lastAuthorized: boolean | undefined;
  let lastChangeVersion: string | undefined;
  let observation = 0;
  const isStopped = () => stopped;
  const isAuthStopped = () => authStopped;
  const hasRequestedRun = () => requested;
  const channel =
    typeof BroadcastChannel === "undefined"
      ? null
      : new BroadcastChannel(channelName);

  const notify = (broadcast: boolean, change: LibraryPullChange = "data") => {
    if (stopped) return;
    onChange(change);
    if (broadcast)
      channel?.postMessage(change === "lease" ? "lease" : "changed");
  };
  const clearRun = () => {
    if (runTimer !== undefined) timer.clear(runTimer);
    runTimer = undefined;
  };
  const clearExpiry = () => {
    if (expiryTimer !== undefined) timer.clear(expiryTimer);
    expiryTimer = undefined;
  };

  const observeAuthority = async (): Promise<LibraryPullChange | null> => {
    const version = ++observation;
    const checkpoint = await store.readLibrarySyncCheckpoint(now());
    if (stopped || version !== observation) return null;
    clearExpiry();
    const at = now();
    const rawExpiry = checkpoint?.offlineAccessExpiresAt;
    const expiresAt =
      typeof rawExpiry === "string" ? Date.parse(rawExpiry) : null;
    const authorized =
      checkpoint !== null &&
      checkpoint.phase === "Changes" &&
      expiresAt !== null &&
      at >= checkpoint.highWaterAt &&
      at < expiresAt;
    const authorityChanged =
      lastAuthorized !== undefined && authorized !== lastAuthorized;
    const dataChanged =
      lastChangeVersion !== undefined &&
      lastChangeVersion !== checkpoint?.maxChangeVersion;
    lastAuthorized = authorized;
    lastChangeVersion = checkpoint?.maxChangeVersion;
    const changed: LibraryPullChange | null = dataChanged
      ? "data"
      : authorityChanged
        ? authorized
          ? "lease"
          : "data"
        : null;
    if (authorized) {
      expiryTimer = timer.set(
        () => {
          expiryTimer = undefined;
          void observeAuthority()
            .then((changed) => {
              if (changed !== null) notify(false, changed);
            })
            .catch(() => {
              notify(false);
            });
        },
        Math.min(CLOCK_CHECK_INTERVAL_MS, Math.max(1, expiresAt - at)),
      );
    }
    return changed;
  };

  const schedule = (delay: number) => {
    clearRun();
    if (stopped || authStopped) return;
    runTimer = timer.set(() => {
      runTimer = undefined;
      void run();
    }, delay);
  };

  const run = async () => {
    if (stopped || authStopped || running) return;
    running = true;
    requested = false;
    let delay: number | undefined;
    const controller = new AbortController();
    request = controller;
    try {
      const before = await observeAuthority();
      if (before !== null) notify(false, before);
      if (isStopped() || !online()) return;
      const outcome = await drainLibraryPull({
        store,
        transport,
        authorityGeneration,
        now,
        signal: controller.signal,
        onVisibleChange: (change) => {
          notify(true, change);
        },
      });
      if (isStopped()) return;
      const after = await observeAuthority();
      if (after !== null && !outcome.visibleChanged) notify(false, after);
      if (outcome.status === "unauthorized") {
        authStopped = true;
        stop();
        onUnauthorized();
      } else if (outcome.status === "more") {
        failures = 0;
        delay = 0; // Yield before the next bounded twenty-request run.
      } else if (outcome.status === "caught-up") {
        failures = 0;
        delay = Math.round(60_000 + random() * 10_000);
        onCaughtUp?.(session.signal);
      } else if (outcome.status === "retryable") {
        failures += 1;
        if (failures < AUTOMATIC_FAILURE_LIMIT)
          delay = libraryPullRetryDelay(failures, random());
      } else if (
        outcome.status === "invalid" ||
        outcome.status === "storage-error"
      ) {
        notify(false);
      }
    } catch {
      // A closed or unavailable partition must never be rebuilt by deleting it.
      notify(false);
    } finally {
      if (request === controller) request = null;
      running = false;
      if (!isStopped() && !isAuthStopped()) {
        if (hasRequestedRun()) delay = 0;
        if (delay !== undefined) schedule(delay);
      }
    }
  };

  const wake = () => {
    if (stopped || authStopped) return;
    failures = 0;
    if (running) {
      requested = true;
      return;
    }
    schedule(0);
  };
  const focus = () => {
    wake();
  };
  const offline = () => {
    request?.abort();
    clearRun();
    notify(false);
  };
  const changedElsewhere = (change: LibraryPullChange) => {
    notify(false, change);
    void observeAuthority().catch(() => {
      notify(false);
    });
  };
  if (channel !== null)
    channel.onmessage = (event: MessageEvent<unknown>) => {
      if (event.data === "changed") changedElsewhere("data");
      else if (event.data === "lease") changedElsewhere("lease");
    };
  window.addEventListener("online", wake);
  window.addEventListener("focus", focus);
  window.addEventListener("offline", offline);
  function stop() {
    if (stopped) return;
    stopped = true;
    observation += 1;
    session.abort();
    request?.abort();
    clearRun();
    clearExpiry();
    channel?.close();
    window.removeEventListener("online", wake);
    window.removeEventListener("focus", focus);
    window.removeEventListener("offline", offline);
  }
  wake();
  return { wake, stop };
}
