import { useId, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";

import { createUuidV7 } from "../../../offline/uuidV7";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  NOTE_LIMITS,
  removeReadingNote,
  saveReadingNote,
  type NoteFailure,
  type ReadingNote,
} from "../api/readingNoteApi";

// Writes a note or changes one. The quote and the reader's words are apart, so
// it stays clear later whose sentence it was.
export function ReadingNoteDialog({
  client,
  workId,
  note,
  currentPage = null,
  onClose,
  onSaved,
}: Readonly<{
  client: LegivumApiClient;
  workId: string;
  /** The note to change; `null` writes a new one. */
  note: ReadingNote | null;
  /** Where the reader is in the book, offered for a new note. */
  currentPage?: number | null;
  onClose: () => void;
  onSaved: () => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  // Kept across retries, so a lost answer writes the note once.
  const [noteId] = useState(() => note?.id ?? createUuidV7());
  const [first] = useState(() => ({
    quote: note?.quote ?? "",
    text: note?.text ?? "",
    page: String((note === null ? currentPage : note.page) ?? ""),
  }));
  const [fields, setFields] = useState(first);
  const [pending, setPending] = useState(false);
  const [leaving, setLeaving] = useState(false);
  const [failure, setFailure] = useState<NoteFailure | "empty" | "page" | null>(
    null,
  );

  const change = (field: keyof typeof fields, value: string) => {
    setFields((current) => ({ ...current, [field]: value }));
    setFailure(null);
    setLeaving(false);
  };
  const changed =
    fields.quote !== first.quote ||
    fields.text !== first.text ||
    fields.page !== first.page;

  const submit = async (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    const quote = fields.quote.trim();
    const text = fields.text.trim();
    const page = fields.page.trim() === "" ? null : Number(fields.page);
    if (quote === "" && text === "") {
      setFailure("empty");
      return;
    }
    if (
      page !== null &&
      (!Number.isInteger(page) || page < 1 || page > NOTE_LIMITS.page)
    ) {
      setFailure("page");
      return;
    }
    setPending(true);
    const outcome = await saveReadingNote(
      client,
      noteId,
      workId,
      {
        quote: quote === "" ? null : quote,
        text: text === "" ? null : text,
        page,
      },
      note,
    );
    setPending(false);
    if (outcome === "ok") onSaved();
    else setFailure(outcome);
  };

  return (
    <Dialog
      title={t(note === null ? "notes.add" : "notes.edit")}
      onClose={() => {
        // A long quote is not thrown away by one wrong tap.
        if (changed && !leaving) setLeaving(true);
        else onClose();
      }}
      closeDisabled={pending}
    >
      <form
        className="stack"
        noValidate
        onSubmit={(event) => void submit(event)}
      >
        <div className="field">
          <label className="field__label" htmlFor={`${id}-quote`}>
            {t("notes.quote")}
          </label>
          <textarea
            id={`${id}-quote`}
            className="input serif"
            rows={4}
            maxLength={NOTE_LIMITS.quote}
            aria-describedby={`${id}-quote-hint`}
            aria-invalid={failure === "empty"}
            value={fields.quote}
            onChange={(event) => {
              change("quote", event.target.value);
            }}
          />
          <p id={`${id}-quote-hint`} className="field__hint">
            {t("notes.quoteHint")}
          </p>
        </div>
        <div className="field">
          <label className="field__label" htmlFor={`${id}-text`}>
            {t("notes.text")}
          </label>
          <textarea
            id={`${id}-text`}
            className="input"
            rows={4}
            maxLength={NOTE_LIMITS.text}
            aria-invalid={failure === "empty"}
            value={fields.text}
            onChange={(event) => {
              change("text", event.target.value);
            }}
          />
        </div>
        <div className="field">
          <label className="field__label" htmlFor={`${id}-page`}>
            {t("notes.page")}
          </label>
          <input
            id={`${id}-page`}
            className="input max-w-32"
            type="number"
            inputMode="numeric"
            min={1}
            max={NOTE_LIMITS.page}
            aria-invalid={failure === "page"}
            value={fields.page}
            onChange={(event) => {
              change("page", event.target.value);
            }}
          />
        </div>
        {failure === null ? null : (
          <p role="alert" className="notice notice--error">
            {t(`notes.failure.${failure}`)}
          </p>
        )}
        {leaving ? (
          <div role="alert" className="notice notice--warn">
            <span>{t("notes.unsaved")}</span>
            <button
              type="button"
              className="btn btn--secondary btn--sm"
              onClick={onClose}
            >
              {t("notes.discard")}
            </button>
          </div>
        ) : null}
        <div>
          <button type="submit" className="btn btn--primary" disabled={pending}>
            {t(pending ? "notes.saving" : "notes.save")}
          </button>
        </div>
      </form>
    </Dialog>
  );
}

export function RemoveNoteDialog({
  client,
  note,
  onClose,
  onRemoved,
}: Readonly<{
  client: LegivumApiClient;
  note: ReadingNote;
  onClose: () => void;
  onRemoved: () => void;
}>) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<"conflict" | "error" | null>(null);
  const remove = async () => {
    setPending(true);
    const outcome = await removeReadingNote(client, note);
    setPending(false);
    if (outcome === "ok") onRemoved();
    else setFailure(outcome);
  };
  return (
    <Dialog
      title={t("notes.removeTitle")}
      onClose={onClose}
      closeDisabled={pending}
    >
      <div className="stack">
        <p className="line-clamp-4 whitespace-pre-line">
          {note.quote ?? note.text}
        </p>
        <p className="status-text">{t("notes.removeHint")}</p>
        {failure === null ? null : (
          <p role="alert" className="notice notice--error">
            {t(`notes.failure.${failure}`)}
          </p>
        )}
        <div className="row justify-end">
          <button
            type="button"
            className="btn btn--ghost"
            disabled={pending}
            onClick={onClose}
          >
            {t("notes.keep")}
          </button>
          <button
            type="button"
            className="btn btn--danger"
            disabled={pending}
            onClick={() => void remove()}
          >
            {t("notes.remove")}
          </button>
        </div>
      </div>
    </Dialog>
  );
}
