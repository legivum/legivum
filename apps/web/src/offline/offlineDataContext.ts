import { createContext, useContext } from "react";

import type { LocalDataStore } from "./localDataStore";

export type OfflineDataStatus = "disabled" | "opening" | "ready" | "error";

export interface OfflineDataContextValue {
  readonly status: OfflineDataStatus;
  readonly store: LocalDataStore | null;
  readonly revision?: number;
  readonly leaseRevision?: number;
}

export const disabledOfflineDataValue: OfflineDataContextValue = {
  status: "disabled",
  store: null,
};

export const OfflineDataContext = createContext<OfflineDataContextValue>(
  disabledOfflineDataValue,
);

export function useLocalDataStore(): OfflineDataContextValue {
  return useContext(OfflineDataContext);
}
