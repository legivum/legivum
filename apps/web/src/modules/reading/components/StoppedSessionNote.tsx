import { useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { correctReadingSession, type ReadingSession } from "../api/readingApi";

/**
 * The note of a session that has just ended. People stop the timer first so
 * that writing does not count as reading.
 */
export function StoppedSessionNote({
  client,
  session,
  onSaved,
}: Readonly<{
  client: LegivumApiClient;
  session: ReadingSession & { readonly endedAt: string };
  onSaved: (session: ReadingSession) => void;
}>) {
  const { t } = useTranslation();
  const [note, setNote] = useState(session.note ?? "");
  const [state, setState] = useState<
    "idle" | "saving" | "saved" | "conflict" | "error"
  >("idle");
  const isChanged = note.trim() !== (session.note ?? "").trim();

  const save = async (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    setState("saving");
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
        note: note.trim() === "" ? null : note,
        timesKnown: session.timesKnown,
      },
    );
    if (outcome.kind === "ok") {
      setState("saved");
      onSaved(outcome.session);
      return;
    }
    setState(outcome.kind === "conflict" ? "conflict" : "error");
  };

  return (
    <form className="mt-4" onSubmit={(event) => void save(event)}>
      <label className="field__label block">
        {t("reading.session.stoppedNote")}
        <textarea
          value={note}
          maxLength={2_000}
          rows={3}
          disabled={state === "saving"}
          onChange={(event) => {
            setNote(event.target.value);
            setState("idle");
          }}
          className="input mt-1.5"
          placeholder={t("reading.session.notePlaceholder")}
        />
      </label>
      <div className="mt-2 flex flex-wrap items-center gap-3">
        <button
          type="submit"
          disabled={state === "saving" || !isChanged}
          aria-busy={state === "saving"}
          className="btn btn--secondary btn--sm"
        >
          {state === "saving"
            ? t("reading.saving")
            : t("reading.session.saveNote")}
        </button>
        {state === "saved" ? (
          <span role="status" className="status-text">
            {t("reading.session.noteSaved")}
          </span>
        ) : null}
        {state === "conflict" || state === "error" ? (
          <span role="alert" className="text-sm text-muted">
            {t(`reading.session.${state}`)}
          </span>
        ) : null}
      </div>
    </form>
  );
}
