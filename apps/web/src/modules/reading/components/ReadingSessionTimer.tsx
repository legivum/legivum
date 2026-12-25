import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  listReadingSessions,
  startReadingSession,
  stopReadingSession,
  type ReadingAttempt,
  type ReadingSession,
} from "../api/readingApi";
import { deviceTimeZone } from "../state/sessionTime";
import { durationText } from "../state/durationText";
import { ReadingProgressForm } from "./ReadingProgressForm";

export function ReadingSessionTimer({
  client,
  readingId,
  currentAttempt,
  onProgressChanged,
  onSessionStopped,
  onShowDays,
}: Readonly<{
  client: LegivumApiClient;
  readingId: string;
  currentAttempt: ReadingAttempt | null;
  onProgressChanged: () => Promise<void>;
  onSessionStopped: () => void;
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
  const [savedSeconds, setSavedSeconds] = useState<number | null>(null);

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
    setStoppedSession(null);
    setSavedSeconds(null);
    const outcome = await startReadingSession(
      client,
      readingId,
      deviceTimeZone(),
      -new Date().getTimezoneOffset(),
      note.trim() === "" ? null : note,
    );
    setPending(false);
    if (outcome.kind === "ok") {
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
      setSavedSeconds(
        outcome.session.readingId === readingId
          ? Number(outcome.session.durationSeconds ?? 0)
          : null,
      );
      onSessionStopped();
      await load();
      return;
    }
    setMessage(
      outcome.kind === "conflict"
        ? t("reading.session.conflict")
        : t("reading.session.error"),
    );
  };

  const progressSession = stoppedSession?.endedAt ? stoppedSession : null;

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
            <p className="mt-4 text-sm leading-6 text-muted">
              {t("reading.session.ready")}
            </p>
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

          <label className="field__label mt-4 block">
            {t("reading.session.note")}
            <textarea
              value={note}
              maxLength={2_000}
              onChange={(event) => {
                setNote(event.target.value);
              }}
              rows={3}
              className="input mt-1.5"
              placeholder={t("reading.session.notePlaceholder")}
            />
          </label>

          <button
            type="button"
            disabled={pending}
            aria-busy={pending}
            onClick={() => void (active === null ? start() : stop())}
            className="btn btn--primary mt-4"
          >
            {pending
              ? t("reading.saving")
              : active === null
                ? t("reading.session.start")
                : t("reading.session.stop")}
          </button>

          {message === null ? null : (
            <p role="alert" className="mt-3 text-sm text-muted">
              {message}
            </p>
          )}

          {savedSeconds === null ? null : (
            <div className="row mt-4">
              <p role="status" className="status-text">
                {t("reading.session.saved", {
                  duration: durationText(t, savedSeconds),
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
          )}

          {progressSession === null || currentAttempt === null ? null : (
            <div className="notice notice--success mt-5">
              <h3 className="t-h3">{t("reading.session.progressTitle")}</h3>
              <p className="mt-1 text-sm leading-6 text-muted">
                {t("reading.session.progressDescription")}
              </p>
              <div className="mt-4">
                <ReadingProgressForm
                  key={progressSession.id}
                  attempt={currentAttempt}
                  readingId={readingId}
                  initialValue={currentAttempt.latestProgress?.value}
                  occurredAt={progressSession.endedAt}
                  valueLabel={t("reading.session.endingPosition")}
                  submitLabel={t("reading.session.saveProgress")}
                  onChanged={onProgressChanged}
                  onSaved={() => {
                    setStoppedSession(null);
                  }}
                />
                <button
                  type="button"
                  onClick={() => {
                    setStoppedSession(null);
                  }}
                  className="btn btn--ghost btn--sm mt-2"
                >
                  {t("reading.session.skipProgress")}
                </button>
              </div>
            </div>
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
