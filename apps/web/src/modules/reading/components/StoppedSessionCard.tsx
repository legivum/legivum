import { useId, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  correctReadingSession,
  type ProgressUnit,
  type ReadingAttempt,
  type ReadingSession,
} from "../api/readingApi";
import { durationText } from "../state/durationText";
import { progressValueIsValid } from "../state/progressValue";
import { useReadingProgressSync } from "../sync/readingProgressSyncContext";

export type EndedSession = ReadingSession & { readonly endedAt: string };

export interface SessionPosition {
  readonly unit: ProgressUnit;
  readonly value: number;
}

/**
 * What a reader may want to add once the timer has stopped: where they are and
 * a thought. The time itself is already saved, so everything here is optional
 * and one button saves it all.
 */
export function StoppedSessionCard({
  client,
  session,
  attempt,
  position,
  onSessionChanged,
  onDone,
}: Readonly<{
  client: LegivumApiClient;
  session: EndedSession;
  attempt: ReadingAttempt | null;
  /** What an earlier round of this card saved. */
  position: SessionPosition | null;
  onSessionChanged: (session: ReadingSession) => void;
  /** The position saved for this session, or null if none was. */
  onDone: (position: SessionPosition | null) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const sync = useReadingProgressSync();
  const latest = position ?? attempt?.latestProgress ?? null;
  const [unit, setUnit] = useState<ProgressUnit>(latest?.unit ?? "Page");
  const [value, setValue] = useState(
    latest === null ? "" : String(latest.value),
  );
  const [note, setNote] = useState(session.note ?? "");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  // One update of a reading waits at a time; the form above shows its state.
  const isWaiting = sync.operations.some(
    (operation) => operation.readingAttemptId === attempt?.id,
  );
  const mayMove = attempt !== null && sync.available && !isWaiting;

  const saveNote = async (): Promise<string | null> => {
    const text = note.trim() === "" ? null : note;
    if ((text ?? "").trim() === (session.note ?? "").trim()) return null;
    const outcome = await correctReadingSession(
      client,
      session.id,
      session.revision,
      {
        readingId: session.readingId,
        startedAt: session.startedAt,
        endedAt: session.endedAt,
        timeZoneId: session.timeZoneId,
        utcOffsetMinutes: Number(session.utcOffsetMinutes),
        note: text,
        timesKnown: session.timesKnown,
      },
    );
    if (outcome.kind === "ok") {
      onSessionChanged(outcome.session);
      return null;
    }
    return outcome.kind === "conflict"
      ? t("reading.session.conflict")
      : t("reading.session.noteError");
  };

  const save = async (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    const entered = { unit, value: Number(value) };
    const moved =
      mayMove &&
      value.trim() !== "" &&
      (entered.unit !== latest?.unit || entered.value !== Number(latest.value));
    if (moved && !progressValueIsValid(entered.unit, entered.value)) {
      setMessage(t("reading.progress.invalid"));
      return;
    }
    setPending(true);
    setMessage(null);
    // The note first: if it fails, saving again repeats nothing.
    let problem = await saveNote();
    if (problem === null && moved) {
      const outcome = await sync.enqueue({
        expectedRevision: attempt.revision,
        observedAt: session.endedAt,
        readingAttemptId: attempt.id,
        readingId: session.readingId ?? "",
        ...entered,
      });
      problem =
        outcome.kind === "enqueued"
          ? null
          : outcome.kind === "already-unresolved"
            ? t("reading.progress.sync.alreadyPending")
            : outcome.kind === "full"
              ? t("reading.progress.sync.full")
              : t("reading.progress.sync.unavailable");
    }
    setPending(false);
    if (problem === null) onDone(moved ? entered : position);
    else setMessage(problem);
  };

  return (
    <form
      noValidate
      className="fields mt-4"
      onSubmit={(event) => void save(event)}
    >
      <p role="status" className="m-0 font-semibold">
        {t("reading.session.ended", {
          duration: durationText(t, Number(session.durationSeconds ?? 0)),
        })}
      </p>
      {attempt === null ? null : (
        <fieldset disabled={pending || !mayMove} className="contents">
          <div className="field">
            <label htmlFor={`${id}-value`} className="field__label">
              {t("reading.session.position")}
            </label>
            <div className="flex gap-2">
              <input
                id={`${id}-value`}
                type="number"
                inputMode="decimal"
                min="0"
                step={unit === "Percent" ? "0.01" : "1"}
                value={value}
                onChange={(event) => {
                  setValue(event.target.value);
                }}
                className="input w-28"
              />
              <select
                aria-label={t("reading.progress.unit")}
                value={unit}
                onChange={(event) => {
                  setUnit(event.target.value as ProgressUnit);
                }}
                className="input w-auto"
              >
                <option value="Page">{t("reading.units.page")}</option>
                <option value="Percent">{t("reading.units.percent")}</option>
                <option value="Location">{t("reading.units.location")}</option>
                <option value="Seconds">{t("reading.units.seconds")}</option>
              </select>
            </div>
            {mayMove ? null : (
              <p className="field__hint">
                {isWaiting
                  ? t("reading.progress.sync.alreadyPending")
                  : t("reading.progress.sync.unavailable")}
              </p>
            )}
          </div>
        </fieldset>
      )}
      <label className="field">
        <span className="field__label">{t("reading.session.note")}</span>
        <textarea
          value={note}
          maxLength={2_000}
          rows={3}
          disabled={pending}
          onChange={(event) => {
            setNote(event.target.value);
          }}
          className="input"
          placeholder={t("reading.session.notePlaceholder")}
        />
      </label>
      {message === null ? null : (
        <p role="alert" className="field__error">
          {message}
        </p>
      )}
      <div className="flex flex-wrap items-center gap-2">
        <button
          type="submit"
          disabled={pending}
          aria-busy={pending}
          className="btn btn--primary"
        >
          {pending ? t("reading.saving") : t("reading.session.save")}
        </button>
        <button
          type="button"
          disabled={pending}
          onClick={() => {
            onDone(position);
          }}
          className="btn btn--ghost"
        >
          {t("reading.session.skip")}
        </button>
      </div>
    </form>
  );
}

/** The card folded away, with the way back to it. */
export function SessionSummary({
  session,
  position,
  onEdit,
}: Readonly<{
  session: EndedSession;
  position: SessionPosition | null;
  onEdit: () => void;
}>) {
  const { t } = useTranslation();
  const details = [
    position === null
      ? null
      : t(`reading.units.value.${position.unit}`, { value: position.value }),
    session.note === null ? null : t("reading.session.noteAdded"),
  ].filter((text) => text !== null);
  return (
    <div className="notice notice--success mt-4">
      <p role="status" className="m-0 font-semibold">
        {t("reading.session.summary", {
          duration: durationText(t, Number(session.durationSeconds ?? 0)),
        })}
      </p>
      {details.length === 0 ? null : (
        <p className="mt-1 mb-0">{details.join(" · ")}</p>
      )}
      <button
        type="button"
        onClick={onEdit}
        className="link mt-1 justify-self-start"
      >
        {t("reading.session.edit")}
      </button>
    </div>
  );
}
