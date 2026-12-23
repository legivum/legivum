// Orders session changes and partition opens across tabs (M2-AUTH-001).
// Transitions and deletion hold the lock exclusively; opening a partition only
// shares it, so an open can never slip into a deletion or a sign-in.
const SESSION_LOCK = "legivum-session";
const SESSION_CHANNEL = "legivum-session";

/** How long an open or a blocked deletion may keep other tabs waiting. */
export const SESSION_HOLD_LIMIT_MS = 5_000;

// None of these carries an account identity.
export type SessionMessage =
  "signed-out" | "erasure-changed" | "partition-closing" | "partition-resumed";

const messages = new Set<unknown>([
  "signed-out",
  "erasure-changed",
  "partition-closing",
  "partition-resumed",
]);

function lockManager(): LockManager | undefined {
  // Missing outside secure contexts, whatever the DOM types say.
  return (navigator as { locks?: LockManager }).locks;
}

export function hasSessionLocks(): boolean {
  return lockManager() !== undefined;
}

/**
 * Runs `work` under the session lock. With `holdLimitMs` the lock is released
 * at the limit even if `work` is still waiting; the result still follows it.
 * Without Web Locks the work simply runs (a documented single-tab limit).
 */
export function withSessionLock<T>(
  mode: LockMode,
  work: () => Promise<T>,
  holdLimitMs?: number,
): Promise<T> {
  const locks = lockManager();
  if (locks === undefined) return work();
  return new Promise<T>((resolve, reject) => {
    locks
      .request(SESSION_LOCK, { mode }, async () => {
        const running = work();
        running.then(resolve, reject);
        const settled = running.then(
          () => undefined,
          () => undefined,
        );
        if (holdLimitMs === undefined) return settled;
        let timer: number | undefined;
        await Promise.race([
          settled,
          new Promise<void>((release) => {
            timer = window.setTimeout(release, holdLimitMs);
          }),
        ]);
        window.clearTimeout(timer);
      })
      .catch(reject);
  });
}

export interface SessionChannel {
  readonly post: (message: SessionMessage) => void;
  readonly close: () => void;
}

export function openSessionChannel(
  onMessage: (message: SessionMessage) => void,
): SessionChannel {
  if (typeof BroadcastChannel === "undefined")
    return { post: () => undefined, close: () => undefined };
  const channel = new BroadcastChannel(SESSION_CHANNEL);
  let open = true;
  channel.onmessage = (event: MessageEvent<unknown>) => {
    if (messages.has(event.data)) onMessage(event.data as SessionMessage);
  };
  return {
    post: (message) => {
      if (open) channel.postMessage(message);
    },
    close: () => {
      open = false;
      channel.close();
    },
  };
}
