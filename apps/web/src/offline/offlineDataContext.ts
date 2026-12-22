import { createContext, useContext } from "react";

import type { LocalDataStore } from "./localDataStore";

export type OfflineDataStatus =
  "disabled" | "opening" | "ready" | "erased" | "error";

/** `pending`: the browser still lists it; `unknown`: it cannot be told. */
export type ErasureStatus = "complete" | "pending" | "unknown";

export type EraseLocalDataOutcome =
  | { readonly kind: "erased" }
  // Another tab still holds the partition; deletion finishes when it closes.
  | { readonly kind: "blocked" }
  | { readonly kind: "failed" }
  // More unsynced input exists than the reader agreed to lose.
  | { readonly kind: "changed"; readonly count: number };

export interface OfflineDataContextValue {
  readonly status: OfflineDataStatus;
  readonly store: LocalDataStore | null;
  readonly revision?: number;
  readonly leaseRevision?: number;
  readonly erasure?: ErasureStatus;
  /** `blocked` while the server has not confirmed the session. */
  readonly serverMutations?: "allowed" | "blocked";
  readonly eraseLocalData?: (
    confirmedCount: number,
  ) => Promise<EraseLocalDataOutcome>;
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
