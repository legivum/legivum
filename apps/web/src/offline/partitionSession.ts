import type { LegivumApiClient } from "../shared/api/apiClient";
import {
  deleteLocalPartition,
  deriveLocalPartitionName,
  LocalPartitionMissingError,
  openDexieLocalDataStore,
} from "./dexieLocalDataStore";
import { downloadBookLists } from "./bookListDownload";
import { createLibraryPullTransport } from "./libraryPull";
import {
  startLibraryPullSession,
  type LibraryPullSession,
} from "./libraryPullSession";
import type { LocalDataScope, LocalDataStore } from "./localDataStore";
import { localPartitionExists } from "./offlineAccessProbe";
import { downloadPictures } from "./pictureDownload";
import type {
  EraseLocalDataOutcome,
  ErasureStatus,
} from "./offlineDataContext";
import {
  browserLocalStorage,
  createSessionRecords,
  erasedMarkerBlocks,
  LOCAL_DATA_ERASED_KEY,
} from "./sessionHint";
import {
  hasSessionLocks,
  openSessionChannel,
  SESSION_HOLD_LIMIT_MS,
  withSessionLock,
  type SessionMessage,
} from "./sessionLock";
import { createRandomId } from "../shared/platform/randomId";

export type PartitionState =
  | { readonly kind: "opening" }
  | {
      readonly kind: "ready";
      readonly store: LocalDataStore;
      readonly revision: number;
      readonly leaseRevision: number;
    }
  | { readonly kind: "erased"; readonly erasure: ErasureStatus }
  | { readonly kind: "error" };

export interface PartitionSessionOptions {
  readonly scope: LocalDataScope;
  readonly client: LegivumApiClient;
  /** `false` while the server has not confirmed the session. */
  readonly verified: boolean;
  /** `false` without a server: there is no second copy to fetch. */
  readonly pulls?: boolean;
  readonly now: () => number;
  readonly onState: (state: PartitionState) => void;
  /**
   * The partition vanished or this device's session records did. Resolves to
   * `reopen` once the server has confirmed the session again.
   */
  readonly onLost?: (() => Promise<"reopen" | "closed">) | undefined;
  readonly holdLimitMs?: number | undefined;
}

export interface PartitionSession {
  readonly setVerified: (verified: boolean) => void;
  readonly erase: (confirmedCount: number) => Promise<EraseLocalDataOutcome>;
  readonly stop: () => void;
}

interface Opened {
  readonly store: LocalDataStore;
  readonly authorityGeneration: string;
}

/**
 * Owns one account partition for one tab: opening it under the session lock,
 * library pull, deletion, and what happens when the browser or another tab
 * closes it. React only mirrors the state.
 */
export function startPartitionSession({
  scope,
  client,
  verified: initiallyVerified,
  pulls = true,
  now,
  onState,
  onLost,
  holdLimitMs = SESSION_HOLD_LIMIT_MS,
}: PartitionSessionOptions): PartitionSession {
  const records = createSessionRecords(
    browserLocalStorage,
    scope.instanceOrigin,
  );
  let verified = initiallyVerified;
  let stopped = false;
  let name: string | null = null;
  let opened: Opened | null = null;
  let pull: LibraryPullSession | null = null;
  let state: PartitionState = { kind: "opening" };
  let paused = false;
  let leaving = false;
  let departures = 0;
  let lostWhileLeaving = false;
  let openAttempt = 0;
  let retriedDeletion = false;
  let downloading = false;
  let picturesChecked = false;
  const isStopped = () => stopped;
  // Read through a call: awaits and callbacks change it behind the compiler.
  const kind = () => state.kind;

  const publish = (next: PartitionState) => {
    if (stopped) return;
    state = next;
    onState(next);
  };

  const closeStore = () => {
    openAttempt += 1;
    pull?.stop();
    pull = null;
    opened?.store.close();
    opened = null;
  };

  const startPull = () => {
    if (!pulls || !verified || paused || pull !== null || opened === null)
      return;
    const { store, authorityGeneration } = opened;
    const downloadBooks = (signal: AbortSignal) => {
      if (downloading) return;
      downloading = true;
      // A saved list is a convenience: failing to renew it changes nothing.
      void downloadBookLists({ store, client, signal, now })
        .then(async (renewed) => {
          if (picturesChecked && !renewed) return;
          await downloadPictures({ store, client, signal });
          picturesChecked = true;
        })
        .catch(() => undefined)
        .finally(() => {
          downloading = false;
        });
    };
    pull = startLibraryPullSession({
      store,
      authorityGeneration,
      channelName: `${name ?? ""}:library-sync`,
      transport: createLibraryPullTransport(client),
      now,
      onCaughtUp: downloadBooks,
      onChange: (change) => {
        if (state.kind !== "ready") return;
        publish({
          ...state,
          revision: state.revision + (change === "data" ? 1 : 0),
          leaseRevision: state.leaseRevision + (change === "lease" ? 1 : 0),
        });
      },
      onUnauthorized: () => {
        closeStore();
        publish({ kind: "error" });
      },
    });
  };

  const confirmLoss = async () => {
    if (stopped) return;
    closeStore();
    if (kind() !== "erased") publish({ kind: "error" });
    const outcome = (await onLost?.()) ?? "closed";
    if (isStopped() || outcome === "closed" || kind() === "erased") return;
    void open({ create: true, needsHint: false });
  };

  const enterErased = async () => {
    closeStore();
    const attempt = openAttempt;
    const marker = records.readErased();
    if (name === null || marker === null) return;
    let exists: boolean | undefined;
    if (marker.kind === "known")
      exists = await localPartitionExists(name).catch(() => undefined);
    if (stopped || attempt !== openAttempt) return;
    if (!erasedMarkerBlocks(records.readErased(), name)) {
      // A sign-in lifted the marker meanwhile.
      void open({ create: verified, needsHint: false });
      return;
    }
    if (marker.kind === "unknown" || exists === undefined) {
      publish({ kind: "erased", erasure: "unknown" });
      return;
    }
    publish({ kind: "erased", erasure: exists ? "pending" : "complete" });
    if (marker.state !== "deleting") return;
    if (!exists) {
      await withSessionLock("shared", () =>
        Promise.resolve(records.markErased(marker.nonce, now())),
      );
    } else if (!retriedDeletion) {
      // This exact partition was confirmed for deletion and never reopened.
      retriedDeletion = true;
      await removePartition(marker.nonce);
    }
  };

  const open = async ({
    create,
    needsHint,
  }: {
    readonly create: boolean;
    readonly needsHint: boolean;
  }): Promise<void> => {
    const attempt = ++openAttempt;
    const isCurrent = () => !stopped && attempt === openAttempt;
    let store: LocalDataStore | null = null;
    const departure = departures;
    const connection = { lost: false };
    try {
      const partition = (name ??= await deriveLocalPartitionName(scope));
      if (!isCurrent()) return;
      const result = await withSessionLock(
        "shared",
        async () => {
          if (erasedMarkerBlocks(records.readErased(), partition))
            return "erased" as const;
          if (needsHint && records.readHint()?.accountId !== scope.accountId)
            return "missing" as const;
          if (!isCurrent()) return "stale" as const;
          const candidate = await openDexieLocalDataStore(scope, {
            databaseName: partition,
            createIfMissing: create,
            writeGate: verified ? "open" : "lease",
            now,
            onClosed: (reason) => {
              if (opened?.store === candidate) onClosed(reason);
              else if (reason === "lost") connection.lost = true;
            },
          });
          if (!erasedMarkerBlocks(records.readErased(), partition))
            return candidate;
          candidate.close();
          return "erased" as const;
        },
        holdLimitMs,
      );
      if (typeof result !== "string") store = result;
      if (!isCurrent()) {
        store?.close();
        return;
      }
      if (result === "stale") return;
      if (result === "erased") {
        await enterErased();
        // An offline session has nothing left to show without its partition.
        if (!verified) await confirmLoss();
        return;
      }
      if (result === "missing") {
        await confirmLoss();
        return;
      }
      // Publish no store before initialization and the authority fence commit.
      const checkpoint = await result.beginLibrarySyncSession(now());
      if (!isCurrent()) {
        result.close();
        return;
      }
      if (connection.lost) throw new Error("The partition was closed.");
      opened = {
        store: result,
        authorityGeneration: checkpoint.authorityGeneration,
      };
      // The session may have been confirmed while the partition was opening.
      result.setWriteGate(verified ? "open" : "lease");
      if (paused) {
        result.setWriteGate("closing");
        return;
      }
      publish({ kind: "ready", store: result, revision: 0, leaseRevision: 0 });
      startPull();
    } catch (error) {
      store?.close();
      if (!isCurrent()) return;
      if (name !== null && erasedMarkerBlocks(records.readErased(), name)) {
        await enterErased();
        return;
      }
      // Closed while opening: retry after the page returns, or once.
      if (
        !(error instanceof LocalPartitionMissingError) &&
        (departure !== departures || (connection.lost && !needsHint))
      ) {
        recover();
        return;
      }
      if (error instanceof LocalPartitionMissingError || !verified) {
        await confirmLoss();
        return;
      }
      publish({ kind: "error" });
    }
  };

  const reopen = () => {
    closeStore();
    publish({ kind: "opening" });
    // Cleared site data must stay cleared: never create, and require the hint.
    void open({ create: false, needsHint: true });
  };

  /** Reopens a partition the browser closed, but not while leaving the page. */
  const recover = () => {
    closeStore();
    const attempt = openAttempt;
    if (kind() === "ready") publish({ kind: "opening" });
    // Dexie's own pagehide listener may run before ours: a window runs its
    // listeners in registration order. Decide after all of them.
    window.setTimeout(() => {
      if (stopped || kind() !== "opening" || attempt !== openAttempt) return;
      if (leaving) lostWhileLeaving = true;
      else reopen();
    });
  };

  const onClosed = (reason: "lost" | "deleted" | "upgraded") => {
    if (reason === "lost") {
      recover();
      return;
    }
    closeStore();
    if (reason === "upgraded") {
      publish({ kind: "error" });
      return;
    }
    reevaluate();
    if (kind() === "ready" || kind() === "opening") void confirmLoss();
  };

  /** Follows the erased marker after any hint that it may have changed. */
  const reevaluate = () => {
    if (stopped || name === null) return;
    if (erasedMarkerBlocks(records.readErased(), name)) {
      const wasErased = state.kind === "erased";
      if (!wasErased) publish({ kind: "erased", erasure: "pending" });
      void enterErased().then(() =>
        wasErased || verified ? undefined : confirmLoss(),
      );
    } else if (state.kind === "erased") {
      publish({ kind: "opening" });
      void open({ create: verified, needsHint: false });
    }
  };

  const pause = () => {
    if (paused) return;
    paused = true;
    pull?.stop();
    pull = null;
    opened?.store.setWriteGate("closing");
    if (state.kind === "ready") publish({ kind: "opening" });
  };

  const resume = () => {
    if (!paused) return;
    paused = false;
    reevaluate();
    if (stopped || opened === null) return;
    opened.store.setWriteGate("resume");
    publish({
      kind: "ready",
      store: opened.store,
      revision: 0,
      leaseRevision: 0,
    });
    startPull();
  };

  const onMessage = (message: SessionMessage) => {
    if (message === "partition-closing") {
      pause();
      // Granted once the deleting tab finished, cancelled, or went away.
      if (hasSessionLocks())
        void withSessionLock("shared", () => {
          resume();
          return Promise.resolve();
        });
      // Without locks nothing tells when that tab is gone, so stop waiting.
      else window.setTimeout(resume, holdLimitMs);
    } else if (message === "partition-resumed") resume();
    else if (message === "erasure-changed") {
      if (paused && !hasSessionLocks()) resume();
      else reevaluate();
    }
  };
  const channel = openSessionChannel(onMessage);

  const markDeleted = (nonce: string) => {
    records.markErased(nonce, now());
    channel.post("erasure-changed");
  };

  /** Caller holds the exclusive lock and has written the deleting marker. */
  const deleteUnderLock = async (
    partition: string,
    nonce: string,
  ): Promise<"erased" | "blocked" | "failed"> => {
    let timer: number | undefined;
    let late = false;
    const deletion = deleteLocalPartition(partition).then(
      async () => {
        if (!late) markDeleted(nonce);
        else {
          // The lock was given up long ago; a new sign-in may own the marker.
          await withSessionLock("shared", () => {
            markDeleted(nonce);
            return Promise.resolve();
          });
          reevaluate();
        }
        return "erased" as const;
      },
      () => "failed" as const,
    );
    const outcome = await Promise.race([
      deletion,
      new Promise<"blocked">((resolve) => {
        timer = window.setTimeout(() => {
          late = true;
          resolve("blocked");
        }, holdLimitMs);
      }),
    ]);
    window.clearTimeout(timer);
    return outcome;
  };

  const removePartition = async (
    nonce: string,
  ): Promise<EraseLocalDataOutcome> => {
    const partition = name;
    if (partition === null) return { kind: "failed" };
    const outcome = await withSessionLock("exclusive", async () => {
      const marker = records.readErased();
      // Only the confirmed partition: a new sign-in or another deletion wins.
      if (
        marker?.kind !== "known" ||
        marker.nonce !== nonce ||
        marker.partitionName !== partition
      )
        return "failed" as const;
      return deleteUnderLock(partition, nonce);
    });
    reevaluate();
    return { kind: outcome };
  };

  const erase = async (
    confirmedCount: number,
  ): Promise<EraseLocalDataOutcome> => {
    if (state.kind === "erased") {
      const marker = records.readErased();
      if (marker?.kind !== "known") return { kind: "failed" };
      return removePartition(marker.nonce);
    }
    const partition = name;
    if (partition === null || opened === null) return { kind: "failed" };
    const nonce = createRandomId();
    const attempt = { started: false };
    const outcome = await withSessionLock(
      "exclusive",
      async (): Promise<EraseLocalDataOutcome> => {
        const store = opened?.store;
        if (isStopped() || store === undefined) return { kind: "failed" };
        channel.post("partition-closing");
        pause();
        const cancel = (result: EraseLocalDataOutcome) => {
          channel.post("partition-resumed");
          resume();
          return result;
        };
        let count: number;
        try {
          count = await store.countUnsyncedInput();
        } catch {
          return cancel({ kind: "failed" });
        }
        if (count > confirmedCount) return cancel({ kind: "changed", count });
        if (
          !records.writeErased({
            partitionName: partition,
            state: "deleting",
            nonce,
            updatedAt: now(),
          })
        )
          return cancel({ kind: "failed" });
        attempt.started = true;
        records.clearHint();
        closeStore();
        paused = false;
        publish({ kind: "erased", erasure: "pending" });
        channel.post("erasure-changed");
        return { kind: await deleteUnderLock(partition, nonce) };
      },
    );
    if (!attempt.started) return outcome;
    // This attempt just ran; an automatic second one would add nothing.
    retriedDeletion = true;
    await enterErased();
    if (!verified) await confirmLoss();
    return outcome;
  };

  const onStorage = (event: StorageEvent) => {
    if (event.key === LOCAL_DATA_ERASED_KEY || event.key === null) reevaluate();
  };
  const onPageHide = () => {
    departures += 1;
    leaving = true;
  };
  const onPageShow = () => {
    leaving = false;
    reevaluate();
    if (lostWhileLeaving) {
      lostWhileLeaving = false;
      if (kind() !== "erased") reopen();
    }
  };
  window.addEventListener("storage", onStorage);
  window.addEventListener("pagehide", onPageHide);
  window.addEventListener("pageshow", onPageShow);

  void open({ create: verified, needsHint: false });

  return {
    setVerified: (next) => {
      if (verified === next) return;
      verified = next;
      opened?.store.setWriteGate(next ? "open" : "lease");
      if (next) startPull();
      else {
        pull?.stop();
        pull = null;
      }
    },
    erase,
    stop: () => {
      if (stopped) return;
      stopped = true;
      closeStore();
      channel.close();
      window.removeEventListener("storage", onStorage);
      window.removeEventListener("pagehide", onPageHide);
      window.removeEventListener("pageshow", onPageShow);
    },
  };
}
