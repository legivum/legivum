import { useEffect, useMemo, useState, type ReactNode } from "react";

import type { LegivumApiClient } from "../shared/api/apiClient";
import type { LocalDataScope, LocalDataStore } from "./localDataStore";
import type { LibraryPullSession } from "./libraryPullSession";
import {
  disabledOfflineDataValue,
  OfflineDataContext,
  type OfflineDataContextValue,
} from "./offlineDataContext";

interface OpenedPartition {
  readonly scope: LocalDataScope;
  readonly store: LocalDataStore;
  readonly name: string;
  readonly authorityGeneration: string;
  readonly revision: number;
  readonly leaseRevision: number;
}

export function OfflineDataProvider({
  children,
  scope,
  client,
}: {
  readonly children: ReactNode;
  readonly scope: LocalDataScope | null;
  readonly client: LegivumApiClient;
}) {
  if (scope === null)
    return (
      <OfflineDataContext value={disabledOfflineDataValue}>
        {children}
      </OfflineDataContext>
    );
  return (
    <OpenedOfflineDataProvider
      key={`${scope.instanceOrigin}\n${scope.accountId}`}
      scope={scope}
      client={client}
    >
      {children}
    </OpenedOfflineDataProvider>
  );
}

function OpenedOfflineDataProvider({
  children,
  scope,
  client,
}: {
  readonly children: ReactNode;
  readonly scope: LocalDataScope;
  readonly client: LegivumApiClient;
}) {
  const [partition, setPartition] = useState<OpenedPartition | null>(null);
  const [errorScope, setErrorScope] = useState<LocalDataScope | null>(null);
  const current = partition?.scope === scope ? partition : null;
  const store = current?.store ?? null;
  const name = current?.name ?? null;
  const authorityGeneration = current?.authorityGeneration ?? null;

  useEffect(() => {
    let active = true;
    const isActive = () => active;
    let opened: LocalDataStore | null = null;
    void (async () => {
      const { openDexieLocalDataStore, deriveLocalPartitionName } =
        await import("./libraryPullRuntime");
      const name = await deriveLocalPartitionName(scope);
      if (!isActive()) return;
      const candidate = await openDexieLocalDataStore(scope, {
        databaseName: name,
      });
      opened = candidate;
      if (!isActive()) {
        candidate.close();
        return;
      }
      // Publish no legacy store window: initialization and the auth fence commit first.
      const checkpoint = await candidate.beginLibrarySyncSession(Date.now());
      if (isActive())
        setPartition({
          scope,
          store: candidate,
          name,
          authorityGeneration: checkpoint.authorityGeneration,
          revision: 0,
          leaseRevision: 0,
        });
      else candidate.close();
    })().catch(() => {
      opened?.close();
      if (isActive()) setErrorScope(scope);
    });
    return () => {
      active = false;
      opened?.close();
    };
  }, [scope]);

  useEffect(() => {
    if (store === null || name === null || authorityGeneration === null) return;
    let active = true;
    const isActive = () => active;
    let session: LibraryPullSession | null = null;
    void import("./libraryPullRuntime")
      .then((runtime) => {
        if (!isActive()) return;
        session = runtime.startLibraryPullSession({
          store,
          authorityGeneration,
          channelName: `${name}:library-sync`,
          transport: runtime.createLibraryPullTransport(client),
          onChange: (change) => {
            if (!isActive()) return;
            setPartition((current) =>
              current?.scope === scope && current.store === store
                ? {
                    ...current,
                    revision: current.revision + (change === "data" ? 1 : 0),
                    leaseRevision:
                      current.leaseRevision + (change === "lease" ? 1 : 0),
                  }
                : current,
            );
          },
          onUnauthorized: () => {
            if (!isActive()) return;
            setErrorScope(scope);
            setPartition((current) =>
              current?.scope === scope && current.store === store
                ? null
                : current,
            );
            store.close();
          },
        });
      })
      .catch(() => {
        if (isActive()) setErrorScope(scope);
      });
    return () => {
      active = false;
      session?.stop();
    };
  }, [authorityGeneration, client, name, scope, store]);

  const value = useMemo<OfflineDataContextValue>(() => {
    if (errorScope === scope) return { status: "error", store: null };
    if (current === null) return { status: "opening", store: null };
    return {
      status: "ready",
      store: current.store,
      revision: current.revision,
      leaseRevision: current.leaseRevision,
    };
  }, [current, errorScope, scope]);
  return <OfflineDataContext value={value}>{children}</OfflineDataContext>;
}
