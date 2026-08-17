import { useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { startReading, type ReadingState } from "../api/readingApi";

export function StartReadingActions({
  client,
  targetKind,
  targetId,
  copyId,
  readingState,
  stateLoaded,
  stateAvailable,
}: Readonly<{
  client: LegivumApiClient;
  targetKind: "LibraryCatalogEntry" | "SharedEdition";
  targetId: string;
  copyId?: string;
  readingState: ReadingState | null;
  stateLoaded: boolean;
  stateAvailable: boolean;
}>) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [pending, setPending] = useState<"Reading" | "Completed" | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const currentStatus = readingState?.currentStatus;
  const openStatus =
    currentStatus === "Reading" || currentStatus === "Paused"
      ? currentStatus
      : null;
  const openReadingId =
    openStatus !== null ? (readingState?.readingId ?? null) : null;
  const openStatusLabel =
    openStatus === null ? null : t(`reading.status.${openStatus}`);

  const start = async (status: "Reading" | "Completed") => {
    setMessage(null);
    setPending(status);
    const outcome = await startReading(client, {
      targetKind,
      targetId,
      copyId: copyId ?? null,
      startedOn: null,
      status,
      finishedOn: null,
    });
    setPending(null);
    if (outcome.kind === "created") {
      await navigate(`/reading/${outcome.reading.id}`);
      return;
    }
    if (outcome.kind !== "unauthorized") {
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.start.conflict")
          : outcome.kind === "not-found"
            ? t("reading.start.notFound")
            : outcome.kind === "invalid"
              ? t("reading.start.invalid")
              : t("reading.start.error"),
      );
    }
  };

  return (
    <div className="mt-2 min-w-0">
      {!stateLoaded ? (
        <p className="text-xs text-muted">{t("reading.start.checking")}</p>
      ) : !stateAvailable ? (
        <p className="text-xs text-muted">{t("reading.start.unavailable")}</p>
      ) : openReadingId !== null ? (
        <div className="flex flex-wrap items-center gap-2">
          <span className="rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-brand">
            {openStatusLabel}
          </span>
          <button
            type="button"
            onClick={() => void navigate(`/reading/${openReadingId}`)}
            className="inline-flex min-h-10 items-center text-xs font-bold text-brand underline-offset-4 hover:underline"
          >
            {t("reading.start.open")}
          </button>
        </div>
      ) : (
        <div className="flex flex-wrap gap-2">
          {readingState?.hasCompleted === true ? (
            <span className="w-full text-xs font-semibold text-brand">
              {t("reading.start.readBadge")}
            </span>
          ) : null}
          <button
            type="button"
            disabled={pending !== null}
            aria-busy={pending === "Reading"}
            onClick={() => void start("Reading")}
            className="inline-flex min-h-10 items-center rounded-full bg-brand px-4 text-xs font-bold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
          >
            {pending === "Reading"
              ? t("reading.start.starting")
              : readingState?.hasCompleted === true
                ? t("reading.start.reread")
                : t("reading.start.read")}
          </button>
          {readingState?.hasCompleted === true ? null : (
            <button
              type="button"
              disabled={pending !== null}
              aria-busy={pending === "Completed"}
              onClick={() => void start("Completed")}
              className="inline-flex min-h-10 items-center rounded-full border border-line bg-paper px-4 text-xs font-bold text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
            >
              {pending === "Completed"
                ? t("reading.start.saving")
                : t("reading.start.completed")}
            </button>
          )}
        </div>
      )}
      {message === null ? null : (
        <p role="status" className="mt-2 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </div>
  );
}
