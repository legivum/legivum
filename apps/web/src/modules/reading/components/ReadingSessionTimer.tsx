import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import { Icon } from "../../../shared/ui/Icon";
import {
  listReadingSessions,
  moveReadingSession,
  startReadingSession,
  stopReadingSession,
  type ReadingAttempt,
  type ReadingSession,
} from "../api/readingApi";
import { deviceTimeZone } from "../state/sessionTime";
import {
  SessionSummary,
  StoppedSessionCard,
  type SessionPosition,
} from "./StoppedSessionCard";

export function ReadingSessionTimer({
  client,
  readingId,
  currentAttempt,
  onSessionsChanged,
  onProgressSaved,
}: Readonly<{
  client: LegivumApiClient;
  readingId: string;
  currentAttempt: ReadingAttempt | null;
  onSessionsChanged: () => void;
  onProgressSaved: () => Promise<void>;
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
  // The card is open right after stopping, then folds into a summary.
  const [cardIsOpen, setCardIsOpen] = useState(false);
  const [position, setPosition] = useState<SessionPosition | null>(null);
  const [noteIsOpen, setNoteIsOpen] = useState(false);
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
      setNoteIsOpen(false);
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
      setCardIsOpen(true);
      setPosition(null);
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

          {ended === null ? null : cardIsOpen ? (
            <StoppedSessionCard
              key={ended.id}
              client={client}
              session={ended}
              attempt={currentAttempt}
              position={position}
              onSessionChanged={(session) => {
                setStoppedSession(session);
                onSessionsChanged();
              }}
              onDone={(saved) => {
                setPosition(saved);
                setCardIsOpen(false);
                if (saved !== null) void onProgressSaved();
              }}
            />
          ) : (
            <SessionSummary
              session={ended}
              position={position}
              onEdit={() => {
                setCardIsOpen(true);
              }}
            />
          )}

          {active === null ? null : noteIsOpen || note !== "" ? (
            <label className="field__label mt-4 block">
              {t("reading.session.note")}
              <textarea
                value={note}
                maxLength={2_000}
                // Opened by a tap on "Add a note".
                autoFocus={noteIsOpen}
                onChange={(event) => {
                  // Clearing the text does not close the field under it.
                  setNoteIsOpen(true);
                  setNote(event.target.value);
                }}
                rows={3}
                className="input mt-1.5"
                placeholder={t("reading.session.notePlaceholder")}
              />
            </label>
          ) : (
            <button
              type="button"
              onClick={() => {
                setNoteIsOpen(true);
              }}
              className="btn btn--ghost btn--sm mt-3 -ml-3"
            >
              <Icon name="plus" />
              {t("reading.session.addNote")}
            </button>
          )}

          {active !== null ? (
            <div className="mt-4 flex flex-wrap items-center gap-2">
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
            </div>
          ) : ended !== null && cardIsOpen ? null : (
            <button
              type="button"
              disabled={pending}
              aria-busy={pending}
              onClick={() => void start()}
              className="btn btn--primary mt-4"
            >
              {pending ? t("reading.saving") : t("reading.session.start")}
            </button>
          )}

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
