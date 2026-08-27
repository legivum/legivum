import { useEffect, useState, type ReactNode } from "react";

import type { LocalDataScope, LocalDataStore } from "./localDataStore";
import {
  disabledOfflineDataValue,
  OfflineDataContext,
  type OfflineDataContextValue,
} from "./offlineDataContext";

export function OfflineDataProvider({
  children,
  scope,
}: {
  readonly children: ReactNode;
  readonly scope: LocalDataScope | null;
}) {
  if (scope === null) {
    return (
      <OfflineDataContext value={disabledOfflineDataValue}>
        {children}
      </OfflineDataContext>
    );
  }
  return (
    <OpenedOfflineDataProvider
      key={`${scope.instanceOrigin}\n${scope.accountId}`}
      scope={scope}
    >
      {children}
    </OpenedOfflineDataProvider>
  );
}

function OpenedOfflineDataProvider({
  children,
  scope,
}: {
  readonly children: ReactNode;
  readonly scope: LocalDataScope;
}) {
  const { accountId, instanceOrigin } = scope;
  const [value, setValue] = useState<OfflineDataContextValue>({
    status: "opening",
    store: null,
  });

  useEffect(() => {
    let current = true;
    let openedStore: LocalDataStore | null = null;
    void import("./dexieLocalDataStore")
      .then(({ openDexieLocalDataStore }) =>
        openDexieLocalDataStore({ accountId, instanceOrigin }),
      )
      .then((store) => {
        openedStore = store;
        if (current) {
          setValue({ status: "ready", store });
        } else {
          store.close();
        }
      })
      .catch(() => {
        if (current) {
          setValue({ status: "error", store: null });
        }
      });

    return () => {
      current = false;
      openedStore?.close();
    };
  }, [accountId, instanceOrigin]);

  return <OfflineDataContext value={value}>{children}</OfflineDataContext>;
}
