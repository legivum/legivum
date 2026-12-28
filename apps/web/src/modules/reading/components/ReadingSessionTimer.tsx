import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  listReadingSessions,
  moveReadingSession,
  startReadingSession,
  stopReadingSession,
  type ReadingAttempt,
  type ReadingSession,
} from "../api/readingApi";
import { deviceTimeZone } from "../state/sessionTime";
import { durationText } from "../state/durationText";
import { ReadingProgressForm } from "./ReadingProgressForm";
import { StoppedSessionNote } from "./StoppedSessionNote";

export function ReadingSessionTimer({
  client,
  readingId,
  currentAttempt,
  onProgressChanged,
  onSessionsChanged,
  onShowDays,
}: Readonly<{
  client: LegivumApiClient;
  readingId: string;
  currentAttempt: ReadingAttempt | null;
  onProgressChanged: () => Promise<void>;
  onSessionsChanged: () => void;
  onShowDays: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const [active, setActive] = useState<ReadingSession | null>(null);
  const [state, setState] = useState<"loading" | "ready" | "error">("loading");
  const [pending, setPending] = useState(false);
  const [note, setNote] = useState("");
  const [message, setMessage] = useState<string | null>(null);
  const [clock, setClock] = useState(() => Date.now());
  const [stoppedSession, setStoppedSession] = useState<ReadingSession | null>(
    null,
  );
  const [asksProgress, setAsksProgress] = useState(false);
  const [confirmsCancel, setConfirmsCancel] = useState(false);

  const load = useCallback(async () => {
    const outcome = await listReadingSessions(client, readingId, { limit: 1 });
    if (outcome.kind !== "ok") {
      setState("error");
      return;
    }
    setActive(outcome.active);
    setNote(outcome.active?.note ?? "");
    setClock(Date.now());
    setState("ready");
  }, [client, readingId]);

  useEffect(() => {
    queueMicrotask(() => void load());
  }, [load]);

  useEffect(() => {
    if (active === null) return undefined;
    const interval = window.setInterval(() => {
      setClock(Date.now());
    }, 1_000);
    return () => {
      window.clearInterval(interval);
    };
  }, [active]);

  const start = async () => {
    setPending(true);
    setMessage(null);
    const outcome = await startReadingSession(
      client,
      readingId,
      deviceTimeZone(),
      -new Date().getTimezoneOffset(),
      null,
    );
    setPending(false);
    if (outcome.kind === "ok") {
      setStoppedSession(null);
      setActive(outcome.session);
      setNote(outcome.session.note ?? "");
      setClock(Date.now());
      return;
    }
    setMessage(t("reading.session.error"));
  };

  const stop = async () => {
    if (active === null) return;
    setPending(true);
    setMessage(null);
    const outcome = await stopReadingSession(
      client,
      active.id,
      active.revision,
      note.trim() === "" ? null : note,
    );
    setPending(false);
    if (outcome.kind === "ok") {
      setStoppedSession(
        outcome.session.readingId === readingId ? outcome.session : null,
      );
      setAsksProgress(true);
      setConfirmsCancel(false);
      onSessionsChanged();
      await load();
      return;
    }
    setMessage(
      outcome.kind === "conflict"
        ? t("reading.session.conflict")
        : t("reading.session.error"),
    );
  };

  // Only an ended session can be deleted, so this ends it first. If the second
  // step fails, the session is in the history and says so.
  const cancel = async () => {
    if (active === null) return;
    setPending(true);
    setMessage(null);
    const ended = await stopReadingSession(
      client,
      active.id,
      active.revision,
      note.trim() === "" ? null : note,
    );
    const outcome =
      ended.kind === "ok"
        ? await moveReadingSession(
            client,
            ended.session.id,
            ended.session.revision,
            "trash",
          )
        : ended;
    setPending(false);
    setConfirmsCancel(false);
    if (ended.kind === "ok") {
      onSessionsChanged();
      await load();
    }
    setMessage(
      outcome.kind === "ok"
        ? t("reading.session.cancelled")
        : ended.kind === "ok"
          ? t("reading.session.cancelFailed")
          : t(
              ended.kind === "conflict"
                ? "reading.session.conflict"
                : "reading.session.error",
            ),
    );
  };

  const ended =
    active === null &&
    stoppedSession !== null &&
    stoppedSession.endedAt !== null
      ? { ...stoppedSession, endedAt: stoppedSession.endedAt }
      : null;

  return (
    <section aria-labelledby="reading-session-heading" className="panel">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 id="reading-session-heading" className="t-h3">
            {t("reading.session.title")}
          </h2>
        </div>
        {active === null ? null : (
          <span className="marker marker--brand">
            {t("reading.session.live")}
          </span>
        )}
      </div>

      {state === "loading" ? (
        <p role="status" className="mt-4 text-sm text-muted">
          {t("reading.session.loading")}
        </p>
      ) : state === "error" ? (
        <button type="button" onClick={() => void load()} className="link mt-3">
          {t("reading.retry")}
        </button>
      ) : (
        <>
          {active === null ? (
            ended !== null ? null : (
              <p className="mt-4 text-sm leading-6 text-muted">
                {t("reading.session.ready")}
              </p>
            )
          ) : (
            <div className="mt-5">
              <p
                role="timer"
                aria-label={t("reading.session.elapsed")}
                className="text-4xl font-semibold tabular-nums sm:text-5xl"
              >
                {formatDuration(elapsedSeconds(active.startedAt, clock))}
              </p>
              <p className="mt-2 text-sm text-muted">
                {t("reading.session.startedAt", {
                  value: formatMoment(
                    active.startedAt,
                    i18n.language,
                    active.timeZoneId,
                  ),
                })}
              </p>
              {active.readingId === readingId ? null : (
                <p className="panel mt-3">
                  {t("reading.session.otherReading", {
                    title: active.readingTitle ?? t("reading.session.general"),
                  })}{" "}
                  {active.readingId === null ? null : (
                    <Link to={`/reading/${active.readingId}`} className="link">
                      {t("reading.session.open")}
                    </Link>
                  )}
                </p>
              )}
            </div>
          )}

          {ended === null ? null : (
            <>
              <div className="row mt-4">
                <p role="status" className="status-text">
                  {t("reading.session.saved", {
                    duration: durationText(
                      t,
                      Number(ended.durationSeconds ?? 0),
                    ),
                  })}
                </p>
                <button
                  type="button"
                  onClick={onShowDays}
                  className="btn btn--ghost btn--sm"
                >
                  {t("reading.session.showDays")}
                </button>
              </div>
              <StoppedSessionNote
                key={ended.id}
                client={client}
                session={ended}
                onSaved={(session) => {
                  setStoppedSession(session);
                  onSessionsChanged();
                }}
              />
            </>
          )}

          {ended === null || !asksProgress || currentAttempt === null ? null : (
            <div className="notice notice--success mt-5">
              <h3 className="t-h3">{t("reading.session.progressTitle")}</h3>
              <p className="mt-1 text-sm leading-6 text-muted">
                {t("reading.session.progressDescription")}
              </p>
              <div className="mt-4">
                <ReadingProgressForm
                  key={ended.id}
                  attempt={currentAttempt}
                  readingId={readingId}
                  initialValue={currentAttempt.latestProgress?.value}
                  occurredAt={ended.endedAt}
                  valueLabel={t("reading.session.endingPosition")}
                  submitLabel={t("reading.session.saveProgress")}
                  onChanged={onProgressChanged}
                  onSaved={() => {
                    setAsksProgress(false);
                  }}
                />
                <button
                  type="button"
                  onClick={() => {
                    setAsksProgress(false);
                  }}
                  className="btn btn--ghost btn--sm mt-2"
                >
                  {t("reading.session.skipProgress")}
                </button>
              </div>
            </div>
          )}

          {active === null ? null : (
            <div className="mt-4">
              <label className="field__label block">
                {t("reading.session.note")}
                <textarea
                  value={note}
                  maxLength={2_000}
                  aria-describedby="reading-session-note-later"
                  onChange={(event) => {
                    setNote(event.target.value);
                  }}
                  rows={3}
                  className="input mt-1.5"
                  placeholder={t("reading.session.notePlaceholder")}
                />
              </label>
              <p id="reading-session-note-later" className="field__hint mt-1">
                {t("reading.session.noteLater")}
              </p>
            </div>
          )}

          <div className="mt-4 flex flex-wrap items-center gap-2">
            {active !== null ? (
              <>
                <button
                  type="button"
                  disabled={pending}
                  aria-busy={pending}
                  onClick={() => void stop()}
                  className="btn btn--primary"
                >
                  {pending ? t("reading.saving") : t("reading.session.stop")}
                </button>
                <button
                  type="button"
                  disabled={pending}
                  onClick={() => {
                    setConfirmsCancel(true);
                  }}
                  className="btn btn--ghost"
                >
                  {t("reading.session.cancel")}
                </button>
              </>
            ) : (
              <button
                type="button"
                disabled={pending}
                aria-busy={pending}
                onClick={() => void start()}
                className={
                  ended === null ? "btn btn--primary" : "btn btn--secondary"
                }
              >
                {pending
                  ? t("reading.saving")
                  : ended === null
                    ? t("reading.session.start")
                    : t("reading.session.startAnother")}
              </button>
            )}
          </div>

          {confirmsCancel && active !== null ? (
            <Dialog
              title={t("reading.session.cancelTitle")}
              onClose={() => {
                setConfirmsCancel(false);
              }}
              closeDisabled={pending}
            >
              <p className="m-0">{t("reading.session.cancelDescription")}</p>
              <div className="mt-5 flex flex-wrap gap-2">
                <button
                  type="button"
                  disabled={pending}
                  aria-busy={pending}
                  onClick={() => void cancel()}
                  className="btn btn--danger"
                >
                  {t("reading.session.cancelConfirm")}
                </button>
                <button
                  type="button"
                  disabled={pending}
                  onClick={() => {
                    setConfirmsCancel(false);
                  }}
                  className="btn btn--secondary"
                >
                  {t("reading.session.cancelKeep")}
                </button>
              </div>
            </Dialog>
          ) : null}

          {message === null ? null : (
            <p role="alert" className="mt-3 text-sm text-muted">
              {message}
            </p>
          )}
        </>
      )}
    </section>
  );
}

function elapsedSeconds(startedAt: string, now: number): number {
  return Math.max(0, Math.floor((now - new Date(startedAt).getTime()) / 1_000));
}

function formatDuration(totalSeconds: number): string {
  const seconds = Math.max(0, Math.floor(totalSeconds));
  const hours = Math.floor(seconds / 3_600);
  const minutes = Math.floor((seconds % 3_600) / 60);
  return [hours, minutes, seconds % 60]
    .map((value) => value.toString().padStart(2, "0"))
    .join(":");
}

function formatMoment(
  value: string,
  locale: string,
  timeZone?: string,
): string {
  return new Intl.DateTimeFormat(locale, {
    dateStyle: "medium",
    timeStyle: "medium",
    ...(timeZone === undefined ? {} : { timeZone }),
  }).format(new Date(value));
}
