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
import { ReadingProgressForm } from "./ReadingProgressForm";

export function ReadingSessionTimer({
  client,
  readingId,
  currentAttempt,
  onProgressChanged,
}: Readonly<{
  client: LegivumApiClient;
  readingId: string;
  currentAttempt: ReadingAttempt | null;
  onProgressChanged: () => Promise<void>;
}>) {
  const { t, i18n } = useTranslation();
  const [active, setActive] = useState<ReadingSession | null>(null);
  const [history, setHistory] = useState<readonly ReadingSession[]>([]);
  const [state, setState] = useState<"loading" | "ready" | "error">("loading");
  const [pending, setPending] = useState(false);
  const [note, setNote] = useState("");
  const [message, setMessage] = useState<string | null>(null);
  const [clock, setClock] = useState(() => Date.now());
  const [stoppedSession, setStoppedSession] = useState<ReadingSession | null>(
    null,
  );

  const load = useCallback(async () => {
    const outcome = await listReadingSessions(client, readingId);
    if (outcome.kind !== "ok") {
      setState("error");
      return;
    }
    setActive(outcome.active);
    setHistory(outcome.items);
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
    const timeZoneId =
      Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
    const outcome = await startReadingSession(
      client,
      readingId,
      timeZoneId,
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
    <section
      aria-labelledby="reading-session-heading"
      className="mt-8 rounded-2xl border border-line bg-paper/80 p-5 shadow-sm sm:p-6"
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <p className="text-xs font-bold uppercase tracking-eyebrow text-brand">
            {t("reading.session.eyebrow")}
          </p>
          <h2
            id="reading-session-heading"
            className="mt-2 font-display text-2xl font-semibold text-ink"
          >
            {t("reading.session.title")}
          </h2>
        </div>
        {active === null ? null : (
          <span className="rounded-full bg-brand-soft px-3 py-1 text-xs font-bold text-brand">
            {t("reading.session.live")}
          </span>
        )}
      </div>

      {state === "loading" ? (
        <p role="status" className="mt-4 text-sm text-muted">
          {t("reading.session.loading")}
        </p>
      ) : state === "error" ? (
        <button
          type="button"
          onClick={() => void load()}
          className="mt-4 min-h-11 text-sm font-semibold text-brand underline-offset-4 hover:underline"
        >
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
                className="font-mono text-4xl font-semibold tabular-nums text-ink sm:text-5xl"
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
                <p className="mt-3 rounded-xl border border-line bg-canvas/60 p-3 text-sm text-muted">
                  {t("reading.session.otherReading", {
                    title: active.readingTitle ?? t("reading.session.general"),
                  })}{" "}
                  {active.readingId === null ? null : (
                    <Link
                      to={`/reading/${active.readingId}`}
                      className="font-semibold text-brand underline-offset-4 hover:underline"
                    >
                      {t("reading.session.open")}
                    </Link>
                  )}
                </p>
              )}
            </div>
          )}

          <label className="mt-5 block text-sm font-semibold text-ink">
            {t("reading.session.note")}
            <textarea
              value={note}
              maxLength={2_000}
              onChange={(event) => {
                setNote(event.target.value);
              }}
              rows={3}
              className="mt-2 w-full rounded-xl border border-line bg-canvas px-4 py-3 text-sm text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
              placeholder={t("reading.session.notePlaceholder")}
            />
          </label>

          <button
            type="button"
            disabled={pending}
            aria-busy={pending}
            onClick={() => void (active === null ? start() : stop())}
            className="mt-4 inline-flex min-h-11 items-center rounded-full bg-brand px-5 text-sm font-bold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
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

          {progressSession === null || currentAttempt === null ? null : (
            <div className="mt-6 rounded-xl border border-brand/30 bg-brand-soft/50 p-4 sm:p-5">
              <h3 className="font-display text-xl font-semibold text-ink">
                {t("reading.session.progressTitle")}
              </h3>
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
                  className="mt-2 min-h-10 px-2 text-xs font-bold text-muted underline-offset-4 hover:text-ink hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
                >
                  {t("reading.session.skipProgress")}
                </button>
              </div>
            </div>
          )}

          {history.length === 0 ? null : (
            <div className="mt-7 border-t border-line pt-5">
              <h3 className="font-display text-xl font-semibold text-ink">
                {t("reading.session.recent")}
              </h3>
              <ol className="mt-3 grid gap-3">
                {history.map((session) => (
                  <li
                    key={session.id}
                    className="rounded-xl border border-line bg-canvas/60 p-4"
                  >
                    <p className="font-semibold text-ink">
                      {formatInterval(session, i18n.language)}
                    </p>
                    <p className="mt-1 text-sm text-muted">
                      {formatDuration(Number(session.durationSeconds ?? 0))}
                    </p>
                    {session.note === null ? null : (
                      <p className="mt-3 whitespace-pre-wrap text-sm leading-6 text-ink">
                        {session.note}
                      </p>
                    )}
                  </li>
                ))}
              </ol>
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

function formatInterval(session: ReadingSession, locale: string): string {
  if (session.endedAt === null)
    return formatMoment(session.startedAt, locale, session.timeZoneId);
  const formatter = new Intl.DateTimeFormat(locale, {
    dateStyle: "medium",
    timeStyle: "short",
    timeZone: session.timeZoneId,
  });
  return `${formatter.format(new Date(session.startedAt))} – ${formatter.format(
    new Date(session.endedAt),
  )}`;
}
