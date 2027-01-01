import { createContext, useContext } from "react";

import type {
  ReadingProgressOutboxOperation,
  ReadingProgressUnit,
} from "../../../offline/localDataStore";

export interface QueueReadingProgressInput {
  readonly readingId: string;
  readonly readingAttemptId: string;
  readonly expectedRevision: number | string;
  readonly unit: ReadingProgressUnit;
  readonly value: number;
  readonly observedAt: string | null;
}

export type QueueReadingProgressOutcome =
  | { readonly kind: "enqueued" }
  | { readonly kind: "already-unresolved" }
  | { readonly kind: "full" }
  | { readonly kind: "unavailable" }
  /** On a phone without a server: with the books already, or not at all. */
  | { readonly kind: "saved" }
  | { readonly kind: "not-saved" };

export interface ReadingProgressSyncContextValue {
  readonly available: boolean;
  readonly draining: boolean;
  readonly operations: readonly ReadingProgressOutboxOperation[];
  readonly appliedVersions: Readonly<Record<string, number>>;
  readonly enqueue: (
    input: QueueReadingProgressInput,
  ) => Promise<QueueReadingProgressOutcome>;
  readonly retry: (operationId: string) => Promise<boolean>;
  readonly recover: (operationId: string) => Promise<boolean>;
  readonly remove: (operationId: string) => Promise<boolean>;
}

export const ReadingProgressSyncContext =
  createContext<ReadingProgressSyncContextValue | null>(null);

export function useReadingProgressSync(): ReadingProgressSyncContextValue {
  const value = useContext(ReadingProgressSyncContext);
  if (value === null) {
    throw new Error(
      "useReadingProgressSync must be used within ReadingProgressSyncProvider.",
    );
  }
  return value;
}
