import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";

import type { LegivumApiClient } from "../shared/api/apiClient";
import type { LocalDataScope } from "./localDataStore";
import {
  disabledOfflineDataValue,
  OfflineDataContext,
  type EraseLocalDataOutcome,
  type OfflineDataContextValue,
} from "./offlineDataContext";
import type { PartitionSession, PartitionState } from "./partitionSession";

interface OfflineDataProviderProps {
  readonly children: ReactNode;
  readonly scope: LocalDataScope | null;
  readonly client: LegivumApiClient;
  /** `false` keeps the partition read-by-lease and starts no library pull. */
  readonly pullEnabled?: boolean;
  /** The books are on this phone only; nothing is fetched or confirmed. */
  readonly serverless?: boolean;
  readonly now?: () => number;
  readonly onLost?: () => Promise<"reopen" | "closed">;
  /** Bounds how long an open or blocked deletion keeps other tabs waiting. */
  readonly holdLimitMs?: number;
}

export function OfflineDataProvider({
  scope,
  ...props
}: OfflineDataProviderProps) {
  if (scope === null)
    return (
      <OfflineDataContext value={disabledOfflineDataValue}>
        {props.children}
      </OfflineDataContext>
    );
  return (
    <OpenedOfflineDataProvider
      key={`${scope.instanceOrigin}\n${scope.accountId}`}
      scope={scope}
      {...props}
    />
  );
}

const opening: PartitionState = { kind: "opening" };

function OpenedOfflineDataProvider({
  children,
  scope,
  client,
  pullEnabled = true,
  serverless = false,
  now = Date.now,
  onLost,
  holdLimitMs,
}: OfflineDataProviderProps & { readonly scope: LocalDataScope }) {
  const [current, setCurrent] = useState<{
    readonly scope: LocalDataScope;
    readonly state: PartitionState;
  } | null>(null);
  const state = current?.scope === scope ? current.state : opening;
  const session = useRef<PartitionSession | null>(null);
  const latest = useRef({ pullEnabled, onLost });

  useEffect(() => {
    latest.current = { pullEnabled, onLost };
    session.current?.setVerified(pullEnabled);
  }, [onLost, pullEnabled]);

  useEffect(() => {
    let active = true;
    const isActive = () => active;
    let started: PartitionSession | null = null;
    // One lazy boundary keeps Dexie and the sync implementation out of the entry.
    void import("./libraryPullRuntime")
      .then((runtime) => {
        if (!isActive()) return;
        started = runtime.startPartitionSession({
          scope,
          client,
          verified: latest.current.pullEnabled,
          pulls: !serverless,
          now,
          onState: (next) => {
            if (isActive()) setCurrent({ scope, state: next });
          },
          onLost: () =>
            latest.current.onLost?.() ?? Promise.resolve("closed" as const),
          holdLimitMs,
        });
        session.current = started;
      })
      .catch(() => {
        if (isActive()) setCurrent({ scope, state: { kind: "error" } });
      });
    return () => {
      active = false;
      started?.stop();
      if (session.current === started) session.current = null;
    };
  }, [client, holdLimitMs, now, scope, serverless]);

  const eraseLocalData = useCallback(
    (confirmedCount: number): Promise<EraseLocalDataOutcome> =>
      session.current?.erase(confirmedCount) ??
      Promise.resolve({ kind: "failed" as const }),
    [],
  );

  const value = useMemo<OfflineDataContextValue>(() => {
    const shared = {
      serverMutations: pullEnabled ? "allowed" : "blocked",
      eraseLocalData,
    } as const;
    if (state.kind === "ready")
      return {
        ...shared,
        status: "ready",
        store: state.store,
        revision: state.revision,
        leaseRevision: state.leaseRevision,
      };
    if (state.kind === "erased")
      return {
        ...shared,
        status: "erased",
        store: null,
        erasure: state.erasure,
      };
    return { ...shared, status: state.kind, store: null };
  }, [eraseLocalData, pullEnabled, state]);
  return <OfflineDataContext value={value}>{children}</OfflineDataContext>;
}
