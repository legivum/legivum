import { useId, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";

import { createUuidV7 } from "../../../offline/uuidV7";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  correctReadingSession,
  recordReadingSession,
  type ReadingSession,
} from "../api/readingApi";
import {
  changeTimes,
  deviceTimeZone,
  sessionInterval,
  untimedInterval,
  utcOffsetMinutes,
  wallClock,
  type SessionTimes,
} from "../state/sessionTime";

type FormError =
  "incomplete" | "future" | "dayTooShort" | "invalid" | "conflict" | "error";

// Adds a past session, or corrects the one given.
export function ReadingSessionDialog({
  client,
  readingId,
  session,
  onClose,
  onSaved,
  onConflict,
}: Readonly<{
  client: LegivumApiClient;
  readingId: string;
  session: ReadingSession | null;
  onClose: () => void;
  onSaved: (session: ReadingSession) => void;
  onConflict: () => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  // Kept across retries, so a lost answer cannot save the session twice.
  const [newSessionId] = useState(() => createUuidV7());
  const [timeZone] = useState(() => session?.timeZoneId ?? deviceTimeZone());
  const [today] = useState(() => wallClock(new Date(), timeZone).day);
  const [initial] = useState(() => initialTimes(session, today, timeZone));
  const [times, setTimes] = useState(initial);
  const [note, setNote] = useState(session?.note ?? "");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<FormError | null>(null);

  const change = (field: keyof SessionTimes, value: string) => {
    setTimes((current) => changeTimes(current, field, value, timeZone));
    setError(null);
  };

  const submit = async (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    const entry = entryTimes(session, initial, times, timeZone);
    if (entry === null) {
      setError("incomplete");
      return;
    }
    if (entry.endedAt.getTime() > Date.now()) {
      setError(entry.timesKnown ? "future" : "dayTooShort");
      return;
    }
    setPending(true);
    setError(null);
    const values = {
      readingId: session === null ? readingId : session.readingId,
      startedAt: entry.startedAtText,
      endedAt: entry.endedAtText,
      timeZoneId: timeZone,
      utcOffsetMinutes: utcOffsetMinutes(entry.startedAt, timeZone),
      note: note.trim() === "" ? null : note,
      timesKnown: entry.timesKnown,
    };
    const outcome = await (session === null
      ? recordReadingSession(client, newSessionId, values)
      : correctReadingSession(client, session.id, session.revision, values));
    setPending(false);
    if (outcome.kind === "ok") {
      onSaved(outcome.session);
      return;
    }
    if (outcome.kind === "conflict") onConflict();
    setError(
      outcome.kind === "conflict" || outcome.kind === "invalid"
        ? outcome.kind
        : "error",
    );
  };

  const timesInvalid =
    error === "incomplete" || error === "future" || error === "dayTooShort";
  const described = `${id}-hint${error === null ? "" : ` ${id}-error`}`;
  return (
    <Dialog
      title={session === null ? t("reading.days.add") : t("reading.days.edit")}
      onClose={onClose}
      closeDisabled={pending}
    >
      <form
        noValidate
        className="fields"
        onSubmit={(event) => void submit(event)}
      >
        <label className="field">
          <span className="field__label">{t("reading.days.form.day")}</span>
          <input
            type="date"
            required
            max={today}
            value={times.day}
            aria-invalid={timesInvalid && times.day === ""}
            onChange={(event) => {
              change("day", event.target.value);
            }}
            className="input max-w-48"
          />
        </label>
        <div className="grid grid-cols-2 gap-4 sm:grid-cols-3">
          <label className="field">
            <span className="field__label">{t("reading.days.form.start")}</span>
            <input
              type="time"
              value={times.start}
              aria-invalid={timesInvalid}
              aria-describedby={described}
              onChange={(event) => {
                change("start", event.target.value);
              }}
              className="input"
            />
          </label>
          <label className="field">
            <span className="field__label">{t("reading.days.form.end")}</span>
            <input
              type="time"
              value={times.end}
              aria-invalid={timesInvalid}
              aria-describedby={described}
              onChange={(event) => {
                change("end", event.target.value);
              }}
              className="input"
            />
          </label>
          <label className="field">
            <span className="field__label">
              {t("reading.days.form.minutes")}
            </span>
            <input
              type="number"
              inputMode="numeric"
              min={1}
              max={1_439}
              value={times.minutes}
              aria-invalid={timesInvalid}
              aria-describedby={described}
              onChange={(event) => {
                change("minutes", event.target.value);
              }}
              className="input"
            />
          </label>
        </div>
        <p id={`${id}-hint`} className="field__hint">
          {t("reading.days.form.hint")}
          {timeZone === deviceTimeZone()
            ? null
            : ` ${t("reading.days.form.timeZone", { timeZone })}`}
        </p>
        <label className="field">
          <span className="field__label">{t("reading.session.note")}</span>
          <textarea
            value={note}
            maxLength={2_000}
            rows={3}
            onChange={(event) => {
              setNote(event.target.value);
            }}
            className="input"
          />
        </label>
        {error === null ? null : (
          <p id={`${id}-error`} role="alert" className="field__error">
            {t(`reading.days.form.${error}`)}
          </p>
        )}
        <div className="row">
          <button
            type="submit"
            disabled={pending}
            aria-busy={pending}
            className="btn btn--primary"
          >
            {pending
              ? t("reading.saving")
              : session === null
                ? t("reading.days.form.save")
                : t("reading.history.save")}
          </button>
          <button
            type="button"
            disabled={pending}
            onClick={onClose}
            className="btn btn--ghost"
          >
            {t("reading.manage.cancel")}
          </button>
        </div>
      </form>
    </Dialog>
  );
}

function initialTimes(
  session: ReadingSession | null,
  today: string,
  timeZone: string,
): SessionTimes {
  if (session?.endedAt == null) {
    return { day: today, start: "", end: "", minutes: "" };
  }
  const start = wallClock(new Date(session.startedAt), timeZone);
  const end = wallClock(new Date(session.endedAt), timeZone);
  return {
    day: start.day,
    start: session.timesKnown ? start.time : "",
    end: session.timesKnown ? end.time : "",
    minutes: String(Math.round(Number(session.durationSeconds ?? 0) / 60)),
  };
}

// The form shows whole minutes. Times left as they were keep their seconds, so
// correcting a note does not shorten what the timer measured.
function entryTimes(
  session: ReadingSession | null,
  initial: SessionTimes,
  times: SessionTimes,
  timeZone: string,
) {
  const unchanged =
    times.day === initial.day &&
    times.start === initial.start &&
    times.end === initial.end &&
    times.minutes === initial.minutes;
  if (session?.endedAt != null && unchanged) {
    return {
      startedAt: new Date(session.startedAt),
      endedAt: new Date(session.endedAt),
      startedAtText: session.startedAt,
      endedAtText: session.endedAt,
      timesKnown: session.timesKnown,
    };
  }
  const untimed = untimedInterval(times, timeZone);
  const interval = untimed ?? sessionInterval(times, timeZone);
  return interval === null
    ? null
    : {
        ...interval,
        startedAtText: interval.startedAt.toISOString(),
        endedAtText: interval.endedAt.toISOString(),
        timesKnown: untimed === null,
      };
}
