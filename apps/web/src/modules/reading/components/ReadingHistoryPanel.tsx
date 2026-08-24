import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  correctReadingHistory,
  reopenReadingAttempt,
  restoreReadingAttempt,
  trashReadingAttempt,
  type ReadingAttempt,
} from "../api/readingApi";

export function ReadingHistoryPanel({
  client,
  attempts,
  locale,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  attempts: readonly ReadingAttempt[];
  locale: string;
  onChanged: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [trashConfirmationId, setTrashConfirmationId] = useState<string | null>(
    null,
  );
  const [pendingId, setPendingId] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const history = attempts.filter(
    (attempt) =>
      attempt.trashedAt === null &&
      (attempt.status === "Completed" || attempt.status === "Abandoned"),
  );
  const trash = attempts.filter((attempt) => attempt.trashedAt !== null);

  const mutate = async (
    attempt: ReadingAttempt,
    action: "reopen" | "trash" | "restore",
  ) => {
    setPendingId(attempt.id);
    setMessage(null);
    const outcome = await (action === "reopen"
      ? reopenReadingAttempt(client, attempt.id, attempt.revision)
      : action === "trash"
        ? trashReadingAttempt(client, attempt.id, attempt.revision)
        : restoreReadingAttempt(client, attempt.id, attempt.revision));
    if (outcome.kind === "ok") {
      setTrashConfirmationId(null);
      await onChanged();
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "conflict") await onChanged();
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.mutation.conflict")
          : t("reading.mutation.error"),
      );
    }
    setPendingId(null);
  };

  return (
    <div className="mt-7 grid gap-8">
      <section aria-labelledby="reading-history-title">
        <div className="flex items-end justify-between gap-4">
          <div>
            <p className="text-xs font-bold uppercase tracking-eyebrow text-brand">
              {t("reading.history.eyebrow")}
            </p>
            <h2
              id="reading-history-title"
              className="mt-2 font-display text-3xl font-semibold"
            >
              {t("reading.history.title")}
            </h2>
          </div>
          <span className="text-sm text-muted">{history.length}</span>
        </div>
        {history.length === 0 ? (
          <p className="mt-5 rounded-2xl border border-dashed border-line p-6 text-muted">
            {t("reading.history.empty")}
          </p>
        ) : (
          <ol className="mt-5 grid gap-4">
            {history.map((attempt) => (
              <li key={attempt.id}>
                <article className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm">
                  <div className="flex flex-wrap items-start justify-between gap-3">
                    <div>
                      <span className="rounded-full bg-canvas px-3 py-1 text-xs font-bold text-brand">
                        {t(`reading.status.${attempt.status}`)}
                      </span>
                      <p className="mt-3 text-sm text-muted">
                        {formatRange(
                          attempt.startedOn,
                          attempt.finishedOn,
                          locale,
                        )}
                      </p>
                    </div>
                    <p className="font-semibold text-ink">
                      {attempt.latestProgress === null
                        ? t("reading.detail.noProgress")
                        : t(
                            `reading.units.value.${attempt.latestProgress.unit}`,
                            {
                              value: attempt.latestProgress.value,
                            },
                          )}
                    </p>
                  </div>
                  {editingId === attempt.id ? (
                    <HistoryEditForm
                      client={client}
                      attempt={attempt}
                      onCancel={() => {
                        setEditingId(null);
                      }}
                      onChanged={onChanged}
                    />
                  ) : (
                    <div className="mt-5 flex flex-wrap gap-2 border-t border-line pt-4">
                      <HistoryButton
                        onClick={() => {
                          setEditingId(attempt.id);
                        }}
                      >
                        {t("reading.history.edit")}
                      </HistoryButton>
                      <HistoryButton
                        disabled={pendingId === attempt.id}
                        onClick={() => void mutate(attempt, "reopen")}
                      >
                        {t("reading.history.reopen")}
                      </HistoryButton>
                      <HistoryButton
                        onClick={() => {
                          setTrashConfirmationId(attempt.id);
                        }}
                      >
                        {t("reading.history.moveToTrash")}
                      </HistoryButton>
                    </div>
                  )}
                  {trashConfirmationId === attempt.id ? (
                    <div
                      role="alertdialog"
                      aria-label={t("reading.history.confirmTrash")}
                      className="mt-4 rounded-xl border border-line bg-canvas p-4"
                    >
                      <p className="font-semibold">
                        {t("reading.history.confirmTrash")}
                      </p>
                      <p className="mt-1 text-sm text-muted">
                        {t("reading.history.trashDescription")}
                      </p>
                      <div className="mt-3 flex gap-2">
                        <HistoryButton
                          disabled={pendingId === attempt.id}
                          onClick={() => void mutate(attempt, "trash")}
                        >
                          {t("reading.history.confirmMoveToTrash")}
                        </HistoryButton>
                        <HistoryButton
                          onClick={() => {
                            setTrashConfirmationId(null);
                          }}
                        >
                          {t("reading.manage.cancel")}
                        </HistoryButton>
                      </div>
                    </div>
                  ) : null}
                </article>
              </li>
            ))}
          </ol>
        )}
      </section>
      {trash.length === 0 ? null : (
        <section aria-labelledby="reading-trash-title">
          <h2
            id="reading-trash-title"
            className="font-display text-2xl font-semibold"
          >
            {t("reading.history.trash")}
          </h2>
          <p className="mt-1 text-sm text-muted">
            {t("reading.history.trashHelp")}
          </p>
          <ul className="mt-4 grid gap-3">
            {trash.map((attempt) => (
              <li
                key={attempt.id}
                className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-line bg-paper/60 p-4"
              >
                <span className="text-sm font-semibold">
                  {t(`reading.status.${attempt.status}`)}
                </span>
                <HistoryButton
                  disabled={pendingId === attempt.id}
                  onClick={() => void mutate(attempt, "restore")}
                >
                  {t("reading.history.restore")}
                </HistoryButton>
              </li>
            ))}
          </ul>
        </section>
      )}
      {message === null ? null : (
        <p role="status" className="text-sm text-muted">
          {message}
        </p>
      )}
    </div>
  );
}

function HistoryEditForm({
  client,
  attempt,
  onCancel,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  attempt: ReadingAttempt;
  onCancel: () => void;
  onChanged: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const [status, setStatus] = useState<"Completed" | "Abandoned">(
    attempt.status === "Abandoned" ? "Abandoned" : "Completed",
  );
  const [startedOn, setStartedOn] = useState(attempt.startedOn ?? "");
  const [finishedOn, setFinishedOn] = useState(attempt.finishedOn ?? "");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState(false);

  return (
    <form
      className="mt-5 grid gap-4 border-t border-line pt-4 sm:grid-cols-3"
      onSubmit={(event) => {
        event.preventDefault();
        if (finishedOn === "") {
          setError(true);
          return;
        }
        setPending(true);
        void correctReadingHistory(
          client,
          attempt.id,
          attempt.revision,
          status,
          startedOn === "" ? null : startedOn,
          finishedOn,
        ).then(async (outcome) => {
          setPending(false);
          if (outcome.kind === "ok") {
            onCancel();
            await onChanged();
          } else {
            if (outcome.kind === "conflict") await onChanged();
            setError(true);
          }
        });
      }}
    >
      <label className="grid gap-1 text-sm font-semibold">
        {t("reading.history.outcome")}
        <select
          value={status}
          onChange={(event) => {
            setStatus(event.target.value as "Completed" | "Abandoned");
          }}
          className="min-h-11 rounded-xl border border-line bg-canvas px-3"
        >
          <option value="Completed">{t("reading.status.Completed")}</option>
          <option value="Abandoned">{t("reading.status.Abandoned")}</option>
        </select>
      </label>
      <label className="grid gap-1 text-sm font-semibold">
        {t("reading.history.startedOn")}
        <input
          type="date"
          value={startedOn}
          onChange={(event) => {
            setStartedOn(event.target.value);
          }}
          className="min-h-11 rounded-xl border border-line bg-canvas px-3"
        />
      </label>
      <label className="grid gap-1 text-sm font-semibold">
        {t("reading.history.finishedOn")}
        <input
          required
          type="date"
          value={finishedOn}
          onChange={(event) => {
            setFinishedOn(event.target.value);
          }}
          className="min-h-11 rounded-xl border border-line bg-canvas px-3"
        />
      </label>
      <div className="flex flex-wrap gap-2 sm:col-span-3">
        <button
          type="submit"
          disabled={pending}
          className="min-h-10 rounded-full bg-brand px-4 text-sm font-bold text-brand-contrast disabled:opacity-60"
        >
          {pending ? t("reading.saving") : t("reading.history.save")}
        </button>
        <HistoryButton onClick={onCancel}>
          {t("reading.manage.cancel")}
        </HistoryButton>
      </div>
      {error ? (
        <p role="alert" className="text-sm text-muted sm:col-span-3">
          {t("reading.mutation.error")}
        </p>
      ) : null}
    </form>
  );
}

function HistoryButton({
  children,
  disabled = false,
  onClick,
}: Readonly<{
  children: React.ReactNode;
  disabled?: boolean;
  onClick: () => void;
}>) {
  return (
    <button
      type="button"
      disabled={disabled}
      onClick={onClick}
      className="min-h-10 rounded-full border border-line bg-paper px-4 text-sm font-bold text-ink disabled:opacity-60"
    >
      {children}
    </button>
  );
}

function formatRange(
  startedOn: string | null,
  finishedOn: string | null,
  locale: string,
) {
  const formatter = new Intl.DateTimeFormat(locale, {
    dateStyle: "medium",
    timeZone: "UTC",
  });
  const format = (value: string) =>
    formatter.format(new Date(`${value}T00:00:00Z`));
  if (startedOn !== null && finishedOn !== null)
    return `${format(startedOn)} – ${format(finishedOn)}`;
  if (finishedOn !== null) return format(finishedOn);
  return "—";
}
