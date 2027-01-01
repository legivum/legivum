import { useCallback, useMemo, useState, type ReactNode } from "react";

import { createUuidV7 } from "../../../offline/uuidV7";
import { useAuthenticatedApiClient } from "../../identity-access";
import { createReadingProgressSyncTransport } from "../api/readingProgressSyncTransport";
import {
  ReadingProgressSyncContext,
  type QueueReadingProgressInput,
  type ReadingProgressSyncContextValue,
} from "./readingProgressSyncContext";

const nothingWaits = () => Promise.resolve(false);

/**
 * Without a server nothing has to wait: progress goes straight to the books.
 * The waiting list would keep it in the web view's own storage, which a backup
 * does not hold and the phone may clear.
 */
export function PhoneProgressProvider({
  children,
}: {
  readonly children: ReactNode;
}) {
  const client = useAuthenticatedApiClient();
  const [appliedVersions, setAppliedVersions] = useState<
    Readonly<Record<string, number>>
  >({});
  const enqueue = useCallback(
    async (input: QueueReadingProgressInput) => {
      const outcome = await createReadingProgressSyncTransport(client)({
        ...input,
        operationId: createUuidV7(),
      });
      if (outcome.kind !== "applied") return { kind: "not-saved" } as const;
      setAppliedVersions((current) => ({
        ...current,
        [input.readingAttemptId]: (current[input.readingAttemptId] ?? 0) + 1,
      }));
      return { kind: "saved" } as const;
    },
    [client],
  );
  const value = useMemo<ReadingProgressSyncContextValue>(
    () => ({
      available: true,
      draining: false,
      operations: [],
      appliedVersions,
      enqueue,
      retry: nothingWaits,
      recover: nothingWaits,
      remove: nothingWaits,
    }),
    [appliedVersions, enqueue],
  );
  return (
    <ReadingProgressSyncContext value={value}>
      {children}
    </ReadingProgressSyncContext>
  );
}
