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
import { useToReadActions } from "../state/useToReadActions";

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
    <div className="grid gap-8">
      <section aria-labelledby="reading-history-title">
        <div className="section__head">
          <div>
            <h2 id="reading-history-title" className="t-h2">
              {t("reading.history.title")}
            </h2>
          </div>
          <span className="text-sm text-muted">{history.length}</span>
        </div>
        {history.length === 0 ? (
          <p className="empty mt-2">{t("reading.history.empty")}</p>
        ) : (
          <ol className="mt-5 grid gap-4">
            {history.map((attempt) => (
              <li key={attempt.id}>
                <article className="panel">
                  <div className="flex flex-wrap items-start justify-between gap-3">
                    <div>
                      <span className="marker">
                        {t(`reading.status.${attempt.status}`)}
                      </span>
                      <p className="mt-3 text-sm text-muted">
                        {formatRange(
                          attempt,
                          locale,
                          t("reading.history.unknownDate"),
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
                      className="panel mt-4"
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
          <h2 id="reading-trash-title" className="t-h2">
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
  const { noticeFinished } = useToReadActions(client);
  const [status, setStatus] = useState<"Completed" | "Abandoned">(
    attempt.status === "Abandoned" ? "Abandoned" : "Completed",
  );
  const [startedOn, setStartedOn] = useState(attempt.startedOn ?? "");
  const [finishedOn, setFinishedOn] = useState(attempt.finishedOn ?? "");
  const [finishedYear, setFinishedYear] = useState(
    String(attempt.finishedYear ?? ""),
  );
  const [known, setKnown] = useState<"day" | "year" | "nothing">(
    attempt.finishedOn !== null
      ? "day"
      : (attempt.finishedYear ?? null) !== null
        ? "year"
        : "nothing",
  );
  const [pending, setPending] = useState(false);
  const [error, setError] = useState(false);

  return (
    <form
      className="mt-5 grid gap-4 border-t border-line pt-4 sm:grid-cols-2"
      onSubmit={(event) => {
        event.preventDefault();
        setPending(true);
        void correctReadingHistory(
          client,
          attempt.id,
          attempt.revision,
          status,
          startedOn === "" ? null : startedOn,
          {
            finishedOn: known === "day" ? finishedOn : null,
            finishedYear: known === "year" ? Number(finishedYear) : null,
          },
        ).then(async (outcome) => {
          setPending(false);
          if (outcome.kind === "ok") {
            onCancel();
            if (status === "Completed" && attempt.status !== "Completed") {
              void noticeFinished(attempt.id);
            }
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
          className="input"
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
          className="input"
        />
      </label>
      <label className="grid gap-1 text-sm font-semibold">
        {t("reading.history.known.label")}
        <select
          value={known}
          onChange={(event) => {
            setKnown(event.target.value as "day" | "year" | "nothing");
          }}
          className="input"
        >
          <option value="day">{t("reading.history.known.day")}</option>
          <option value="year">{t("reading.history.known.year")}</option>
          <option value="nothing">{t("reading.history.known.nothing")}</option>
        </select>
      </label>
      {known === "day" ? (
        <label className="grid gap-1 text-sm font-semibold">
          {t("reading.history.finishedOn")}
          <input
            required
            type="date"
            value={finishedOn}
            onChange={(event) => {
              setFinishedOn(event.target.value);
            }}
            className="input"
          />
        </label>
      ) : known === "year" ? (
        <label className="grid gap-1 text-sm font-semibold">
          {t("reading.history.finishedYear")}
          <input
            required
            type="number"
            inputMode="numeric"
            min={1900}
            max={new Date().getFullYear()}
            step={1}
            value={finishedYear}
            onChange={(event) => {
              setFinishedYear(event.target.value);
            }}
            className="input"
          />
        </label>
      ) : null}
      <div className="flex flex-wrap gap-2 sm:col-span-2">
        <button type="submit" disabled={pending} className="btn btn--primary">
          {pending ? t("reading.saving") : t("reading.history.save")}
        </button>
        <HistoryButton onClick={onCancel}>
          {t("reading.manage.cancel")}
        </HistoryButton>
      </div>
      {error ? (
        <p role="alert" className="text-sm text-muted sm:col-span-2">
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
      className="btn btn--secondary"
    >
      {children}
    </button>
  );
}

function formatRange(
  { startedOn, finishedOn, finishedYear }: ReadingAttempt,
  locale: string,
  unknown: string,
) {
  const formatter = new Intl.DateTimeFormat(locale, {
    dateStyle: "medium",
    timeZone: "UTC",
  });
  const format = (value: string) =>
    formatter.format(new Date(`${value}T00:00:00Z`));
  const finish =
    finishedOn !== null ? format(finishedOn) : String(finishedYear ?? unknown);
  return startedOn === null ? finish : `${format(startedOn)} – ${finish}`;
}
