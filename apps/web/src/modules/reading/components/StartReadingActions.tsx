import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, useNavigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { ReadingState } from "../api/readingApi";
import { openReadingId, useStartReading } from "../state/startReading";
import { useToReadActions } from "../state/useToReadActions";

// Reading controls for a single book's page: start (and go to the reading),
// record it as already read, or open the reading in progress.
export function StartReadingActions({
  client,
  targetKind,
  targetId,
  copyId,
  readingState,
  stateLoaded,
  stateAvailable,
  onCompleted,
}: Readonly<{
  client: LegivumApiClient;
  targetKind: "LibraryCatalogEntry" | "SharedEdition";
  targetId: string;
  copyId?: string;
  readingState: ReadingState | null;
  stateLoaded: boolean;
  stateAvailable: boolean;
  /** Stays on the page after recording a finished book. */
  onCompleted?: () => void;
}>) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const startReadingFor = useStartReading(client);
  const { noticeFinished } = useToReadActions(client);
  const [pending, setPending] = useState<"Reading" | "Completed" | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const openId = openReadingId(readingState);
  // Recorded here, before the page has read the state again.
  const [recordedId, setRecordedId] = useState<string | null>(null);
  const hasCompleted =
    recordedId !== null || readingState?.hasCompleted === true;
  const historyId = recordedId ?? readingState?.readingId ?? null;

  const start = async (status: "Reading" | "Completed") => {
    setMessage(null);
    setPending(status);
    const outcome = await startReadingFor(
      { targetKind, targetId, ...(copyId === undefined ? {} : { copyId }) },
      status,
    );
    setPending(null);
    if (outcome.kind === "created") {
      if (status === "Completed") void noticeFinished(outcome.attemptId);
      if (status === "Completed" && onCompleted !== undefined) {
        setRecordedId(outcome.readingId);
        onCompleted();
        return;
      }
      await navigate(`/reading/${outcome.readingId}`);
    } else if (outcome.kind === "failed") {
      setMessage(outcome.message);
    }
  };

  if (!stateLoaded) {
    return <p className="status-text">{t("reading.start.checking")}</p>;
  }
  if (!stateAvailable) {
    return <p className="status-text">{t("reading.start.unavailable")}</p>;
  }
  return (
    <div className="grid gap-2">
      {openId !== null ? (
        <div className="row">
          <span className="marker marker--brand">
            {t(`reading.status.${readingState?.currentStatus ?? "Reading"}`)}
          </span>
          <Link to={`/reading/${openId}`} className="btn btn--primary">
            {t("reading.start.open")}
          </Link>
        </div>
      ) : (
        <div className="row">
          {hasCompleted ? (
            <span className="marker marker--brand">
              {t("reading.start.readBadge")}
            </span>
          ) : null}
          {hasCompleted && historyId !== null ? (
            <Link
              to={`/reading/${historyId}?tab=history`}
              className="btn btn--secondary"
            >
              {t("reading.start.dates")}
            </Link>
          ) : null}
          <button
            type="button"
            disabled={pending !== null}
            aria-busy={pending === "Reading"}
            onClick={() => void start("Reading")}
            className="btn btn--primary"
          >
            {pending === "Reading"
              ? t("reading.start.starting")
              : hasCompleted
                ? t("reading.start.reread")
                : t("reading.start.read")}
          </button>
          {hasCompleted ? null : (
            <button
              type="button"
              disabled={pending !== null}
              aria-busy={pending === "Completed"}
              onClick={() => void start("Completed")}
              className="btn btn--secondary"
            >
              {pending === "Completed"
                ? t("reading.start.saving")
                : t("reading.start.completed")}
            </button>
          )}
        </div>
      )}
      {message === null ? null : (
        <p role="status" className="status-text">
          {message}
        </p>
      )}
    </div>
  );
}
