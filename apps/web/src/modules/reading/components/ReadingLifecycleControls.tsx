import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  changeReadingStatus,
  type ReadingAttempt,
  type ReadingStatus,
} from "../api/readingApi";

export function ReadingLifecycleControls({
  client,
  attempt,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  attempt: ReadingAttempt;
  onChanged: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [confirmation, setConfirmation] = useState<
    "Completed" | "Abandoned" | null
  >(null);
  const [message, setMessage] = useState<string | null>(null);

  const setStatus = async (status: ReadingStatus) => {
    setPending(true);
    setMessage(null);
    const outcome = await changeReadingStatus(
      client,
      attempt.id,
      attempt.revision,
      status,
    );
    if (outcome.kind === "ok") {
      setConfirmation(null);
      await onChanged();
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "conflict") await onChanged();
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.mutation.conflict")
          : t("reading.mutation.error"),
      );
    }
    setPending(false);
  };

  return (
    <article className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm sm:p-6">
      <p className="text-xs font-bold uppercase tracking-eyebrow text-brand">
        {t("reading.manage.eyebrow")}
      </p>
      <div className="mt-2 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="font-display text-2xl font-semibold text-ink">
            {t("reading.manage.title")}
          </h2>
          <p className="mt-1 text-sm text-muted">
            {t("reading.manage.status", {
              status: t(`reading.status.${attempt.status}`),
            })}
          </p>
        </div>
        <button
          type="button"
          disabled={pending}
          onClick={() =>
            void setStatus(attempt.status === "Reading" ? "Paused" : "Reading")
          }
          className="inline-flex min-h-11 items-center rounded-full border border-line bg-canvas px-5 text-sm font-bold text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60"
        >
          {attempt.status === "Reading"
            ? t("reading.actions.pause")
            : t("reading.actions.resume")}
        </button>
      </div>
      <details className="mt-5 border-t border-line pt-4">
        <summary className="min-h-11 cursor-pointer content-center text-sm font-semibold text-brand">
          {t("reading.manage.more")}
        </summary>
        <div className="mt-3 flex flex-wrap gap-2">
          <button
            type="button"
            disabled={pending}
            onClick={() => {
              setConfirmation("Completed");
            }}
            className="min-h-11 rounded-full bg-brand px-5 text-sm font-bold text-brand-contrast disabled:opacity-60"
          >
            {t("reading.actions.complete")}
          </button>
          <button
            type="button"
            disabled={pending}
            onClick={() => {
              setConfirmation("Abandoned");
            }}
            className="min-h-11 rounded-full border border-line px-5 text-sm font-bold text-ink disabled:opacity-60"
          >
            {t("reading.actions.abandon")}
          </button>
        </div>
      </details>
      {confirmation === null ? null : (
        <div
          role="alertdialog"
          aria-labelledby="reading-status-confirmation-title"
          className="mt-5 rounded-xl border border-line bg-canvas p-4"
        >
          <h3
            id="reading-status-confirmation-title"
            className="font-semibold text-ink"
          >
            {confirmation === "Completed"
              ? t("reading.manage.confirmComplete")
              : t("reading.manage.confirmAbandon")}
          </h3>
          <p className="mt-1 text-sm text-muted">
            {t("reading.manage.confirmDescription")}
          </p>
          <div className="mt-4 flex flex-wrap gap-2">
            <button
              type="button"
              disabled={pending}
              onClick={() => void setStatus(confirmation)}
              className="min-h-10 rounded-full bg-brand px-4 text-sm font-bold text-brand-contrast disabled:opacity-60"
            >
              {pending ? t("reading.saving") : t("reading.manage.confirm")}
            </button>
            <button
              type="button"
              disabled={pending}
              onClick={() => {
                setConfirmation(null);
              }}
              className="min-h-10 rounded-full px-4 text-sm font-bold text-muted"
            >
              {t("reading.manage.cancel")}
            </button>
          </div>
        </div>
      )}
      {message === null ? null : (
        <p role="status" className="mt-3 text-sm text-muted">
          {message}
        </p>
      )}
    </article>
  );
}
