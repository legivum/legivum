import { useCallback } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { startReading, type ReadingState } from "../api/readingApi";
import { useToReadActions } from "./useToReadActions";

type ReadingTarget = Readonly<{
  targetKind: "LibraryCatalogEntry" | "SharedEdition";
  targetId: string;
  copyId?: string;
}>;

export type StartReadingOutcome =
  | Readonly<{ kind: "created"; readingId: string }>
  | Readonly<{ kind: "failed"; message: string }>
  | Readonly<{ kind: "unauthorized" }>;

// Starts a reading (or records a finished one) and translates every failure
// into a message the caller can show where the action happened.
export function useStartReading(client: LegivumApiClient) {
  const { t } = useTranslation();
  const { noticeFinished } = useToReadActions(client);
  return useCallback(
    async (
      target: ReadingTarget,
      status: "Reading" | "Completed",
    ): Promise<StartReadingOutcome> => {
      const outcome = await startReading(client, {
        targetKind: target.targetKind,
        targetId: target.targetId,
        copyId: target.copyId ?? null,
        startedOn: null,
        status,
        finishedOn: null,
      });
      if (outcome.kind === "created") {
        if (status === "Completed") {
          void noticeFinished(outcome.reading.attempts[0]?.id);
        }
        return { kind: "created", readingId: outcome.reading.id };
      }
      if (outcome.kind === "unauthorized") return { kind: "unauthorized" };
      return {
        kind: "failed",
        message:
          outcome.kind === "conflict"
            ? t("reading.start.conflict")
            : outcome.kind === "not-found"
              ? t("reading.start.notFound")
              : outcome.kind === "invalid"
                ? t("reading.start.invalid")
                : t("reading.start.error"),
      };
    },
    [client, noticeFinished, t],
  );
}

export function openReadingId(state: ReadingState | null): string | null {
  const status = state?.currentStatus;
  return status === "Reading" || status === "Paused"
    ? (state?.readingId ?? null)
    : null;
}
