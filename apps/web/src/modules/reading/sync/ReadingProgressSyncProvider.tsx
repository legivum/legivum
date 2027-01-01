import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";

import { useLocalDataStore } from "../../../offline";
import {
  LOCAL_READING_PROGRESS_DRAIN_LIMIT,
  type ReadingProgressOutboxOperation,
} from "../../../offline/localDataStore";
import { drainReadingProgressOutbox } from "../../../offline/readingProgressOutboxDrain";
import { createUuidV7 } from "../../../offline/uuidV7";
import { useAuth, useHasServer } from "../../identity-access";
import { getReading } from "../api/readingApi";
import { createReadingProgressSyncTransport } from "../api/readingProgressSyncTransport";
import { PhoneProgressProvider } from "./PhoneProgressProvider";
import {
  ReadingProgressSyncContext,
  type QueueReadingProgressInput,
  type QueueReadingProgressOutcome,
} from "./readingProgressSyncContext";

const CHANNEL_NAME = "legivum-reading-progress-outbox-v1";
const MAX_SCHEDULE_DELAY_MS = 60_000;

export function ReadingProgressSyncProvider({
  children,
}: {
  readonly children: ReactNode;
}) {
  const Provider = useHasServer() ? OutboxProvider : PhoneProgressProvider;
  return <Provider>{children}</Provider>;
}

function OutboxProvider({ children }: { readonly children: ReactNode }) {
  const { apiClient, status: authStatus } = useAuth();
  const { status: localStatus, store, serverMutations } = useLocalDataStore();
  const [operations, setOperations] = useState<
    readonly ReadingProgressOutboxOperation[]
  >([]);
  const [draining, setDraining] = useState(false);
  const [appliedVersions, setAppliedVersions] = useState<
    Readonly<Record<string, number>>
  >({});
  const [workerId] = useState(() => `web-${createUuidV7()}`);
  const drainingRef = useRef(false);
  const activeRequest = useRef<AbortController | null>(null);
  const channel = useRef<BroadcastChannel | null>(null);
  const transport = useMemo(
    () => createReadingProgressSyncTransport(apiClient),
    [apiClient],
  );
  const available = authStatus === "authenticated" && localStatus === "ready";

  const refresh = useCallback(async () => {
    if (store === null) {
      setOperations([]);
      return;
    }
    setOperations(await store.listReadingProgressOutbox());
  }, [store]);

  const announceChange = useCallback(() => {
    channel.current?.postMessage("changed");
  }, []);

  const drain = useCallback(async () => {
    if (
      store === null ||
      !available ||
      serverMutations === "blocked" ||
      !navigator.onLine ||
      drainingRef.current
    ) {
      return;
    }
    drainingRef.current = true;
    setDraining(true);
    const controller = new AbortController();
    activeRequest.current = controller;
    let continueImmediately = false;
    try {
      const result = await drainReadingProgressOutbox({
        signal: controller.signal,
        store,
        transport,
        workerId,
      });
      await refresh();
      if (result.appliedReadingAttemptIds.length > 0) {
        setAppliedVersions((current) => {
          const next = { ...current };
          for (const attemptId of result.appliedReadingAttemptIds) {
            next[attemptId] = (next[attemptId] ?? 0) + 1;
          }
          return next;
        });
      }
      if (result.processed > 0) announceChange();
      continueImmediately =
        result.processed === LOCAL_READING_PROGRESS_DRAIN_LIMIT;
    } finally {
      if (activeRequest.current === controller) activeRequest.current = null;
      drainingRef.current = false;
      setDraining(false);
      if (continueImmediately && !controller.signal.aborted) {
        window.setTimeout(() => void drain(), 0);
      }
    }
  }, [
    announceChange,
    available,
    refresh,
    serverMutations,
    store,
    transport,
    workerId,
  ]);

  useEffect(() => {
    if (!available || store === null) {
      activeRequest.current?.abort();
      queueMicrotask(() => {
        setOperations([]);
      });
      return;
    }

    const broadcastChannel =
      typeof BroadcastChannel === "undefined"
        ? null
        : new BroadcastChannel(CHANNEL_NAME);
    let current = true;
    channel.current = broadcastChannel;
    const synchronize = () => {
      void refresh()
        .then(() => (current ? drain() : undefined))
        .catch(() => {
          // Closing an account partition can race an already queued refresh.
          // The durable operation remains in IndexedDB for the next login.
        });
    };
    if (broadcastChannel !== null) broadcastChannel.onmessage = synchronize;
    window.addEventListener("online", synchronize);
    window.addEventListener("focus", synchronize);
    queueMicrotask(synchronize);

    return () => {
      current = false;
      window.removeEventListener("online", synchronize);
      window.removeEventListener("focus", synchronize);
      broadcastChannel?.close();
      if (channel.current === broadcastChannel) channel.current = null;
      activeRequest.current?.abort();
    };
  }, [available, drain, refresh, store]);

  useEffect(() => {
    if (!available || !navigator.onLine) return;
    const nextAttemptAt = operations
      .filter(
        (operation) =>
          operation.state === "Pending" || operation.state === "Retryable",
      )
      .reduce<number | null>(
        (earliest, operation) =>
          earliest === null
            ? operation.nextAttemptAt
            : Math.min(earliest, operation.nextAttemptAt),
        null,
      );
    if (nextAttemptAt === null) return;
    const delay = Math.min(
      MAX_SCHEDULE_DELAY_MS,
      Math.max(0, nextAttemptAt - Date.now()),
    );
    const timer = window.setTimeout(() => void drain(), delay);
    return () => {
      window.clearTimeout(timer);
    };
  }, [available, drain, operations]);

  const enqueue = useCallback(
    async (
      input: QueueReadingProgressInput,
    ): Promise<QueueReadingProgressOutcome> => {
      if (store === null || !available) return { kind: "unavailable" };
      try {
        const createdAt = Date.now();
        const outcome = await store.enqueueReadingProgress({
          ...input,
          createdAt,
          operationId: createUuidV7(createdAt),
        });
        await refresh();
        announceChange();
        if (outcome.kind === "enqueued") void drain();
        return { kind: outcome.kind };
      } catch {
        return { kind: "unavailable" };
      }
    },
    [announceChange, available, drain, refresh, store],
  );

  const retry = useCallback(
    async (operationId: string): Promise<boolean> => {
      if (store === null || !available) return false;
      try {
        const changed = await store.retryReadingProgress(
          operationId,
          Date.now(),
        );
        if (changed) {
          await refresh();
          announceChange();
          void drain();
        }
        return changed;
      } catch {
        return false;
      }
    },
    [announceChange, available, drain, refresh, store],
  );

  const recover = useCallback(
    async (operationId: string): Promise<boolean> => {
      if (store === null || !available) return false;
      try {
        const existing = operations.find(
          (operation) => operation.operationId === operationId,
        );
        if (existing === undefined) return false;
        const readingOutcome = await getReading(apiClient, existing.readingId);
        if (readingOutcome.kind !== "ok") return false;
        const attempt = readingOutcome.reading.attempts.find(
          (candidate) => candidate.id === existing.readingAttemptId,
        );
        if (attempt?.trashedAt !== null) return false;
        const createdAt = Date.now();
        const outcome = await store.replaceTerminalReadingProgress(
          operationId,
          {
            createdAt,
            expectedRevision: attempt.revision,
            observedAt: existing.observedAt,
            operationId: createUuidV7(createdAt),
            readingId: existing.readingId,
            readingAttemptId: existing.readingAttemptId,
            unit: existing.unit,
            value: existing.value,
          },
        );
        if (outcome.kind !== "replaced") return false;
        await refresh();
        announceChange();
        void drain();
        return true;
      } catch {
        return false;
      }
    },
    [announceChange, apiClient, available, drain, operations, refresh, store],
  );

  const remove = useCallback(
    async (operationId: string): Promise<boolean> => {
      if (store === null || !available) return false;
      try {
        const changed = await store.removeTerminalReadingProgress(operationId);
        if (changed) {
          await refresh();
          announceChange();
        }
        return changed;
      } catch {
        return false;
      }
    },
    [announceChange, available, refresh, store],
  );

  const value = useMemo(
    () => ({
      available,
      appliedVersions,
      draining,
      enqueue,
      operations,
      recover,
      remove,
      retry,
    }),
    [
      appliedVersions,
      available,
      draining,
      enqueue,
      operations,
      recover,
      remove,
      retry,
    ],
  );

  return (
    <ReadingProgressSyncContext value={value}>
      {children}
    </ReadingProgressSyncContext>
  );
}
