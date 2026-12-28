import { useId, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";

import { createUuidV7 } from "../../../offline/uuidV7";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  addToReadEntry,
  changeToReadNote,
  type ToReadEntry,
  type ToReadFailureKind,
} from "../api/toReadApi";
import { findSameBook } from "../state/sameWantedBook";
import { toReadFailure } from "../state/useToReadActions";

const NOTE_LENGTH = 500;

// A book the reader does not have: only what they remember of it.
export function AddWantedBookDialog({
  client,
  listed,
  onClose,
  onAdded,
}: Readonly<{
  client: LegivumApiClient;
  /** What is on the list, to notice a book that is typed a second time. */
  listed: readonly ToReadEntry[];
  onClose: () => void;
  onAdded: (entry: ToReadEntry) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [book, setBook] = useState({ title: "", author: "", note: "" });
  // Kept across retries of the same book, so a lost answer adds it once.
  const [requestId, setRequestId] = useState(() => createUuidV7());
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<ToReadFailureKind | null>(null);
  const [same, setSame] = useState<ToReadEntry | null>(null);

  const change = (field: keyof typeof book, value: string) => {
    setBook((current) => ({ ...current, [field]: value }));
    setRequestId(createUuidV7());
    setFailure(null);
    if (field !== "note") setSame(null);
  };

  const submit = async (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (book.title.trim() === "") {
      setFailure("invalid");
      return;
    }
    // Said once: pressing the button again adds the book all the same.
    const twin = same === null ? findSameBook(listed, book) : null;
    if (twin !== null) {
      setSame(twin);
      return;
    }
    setPending(true);
    const outcome = await addToReadEntry(client, requestId, book);
    setPending(false);
    if (outcome.kind === "ok") onAdded(outcome.entry);
    else setFailure(outcome.kind);
  };

  return (
    <Dialog
      title={t("toRead.form.title")}
      onClose={onClose}
      closeDisabled={pending}
    >
      <form
        className="stack"
        noValidate
        onSubmit={(event) => void submit(event)}
      >
        <p className="status-text">{t("toRead.form.hint")}</p>
        <div className="field">
          <label className="field__label" htmlFor={`${id}-title`}>
            {t("toRead.form.bookTitle")}
          </label>
          <input
            id={`${id}-title`}
            className="input"
            maxLength={500}
            autoComplete="off"
            required
            aria-invalid={failure === "invalid"}
            value={book.title}
            onChange={(event) => {
              change("title", event.target.value);
            }}
          />
        </div>
        <div className="field">
          <label className="field__label" htmlFor={`${id}-author`}>
            {t("toRead.form.author")}
          </label>
          <input
            id={`${id}-author`}
            className="input"
            maxLength={300}
            autoComplete="off"
            value={book.author}
            onChange={(event) => {
              change("author", event.target.value);
            }}
          />
        </div>
        <NoteField
          id={`${id}-note`}
          value={book.note}
          onChange={(value) => {
            change("note", value);
          }}
        />
        {same === null ? null : (
          <p role="alert" className="notice notice--warn">
            {same.author === null
              ? t("toRead.form.alreadyListed", { title: same.title })
              : t("toRead.form.alreadyListedBy", {
                  title: same.title,
                  author: same.author,
                })}
          </p>
        )}
        {failure === null ? null : (
          <p role="alert" className="notice notice--error">
            {failure === "invalid"
              ? t("toRead.form.titleMissing")
              : toReadFailure(t, failure)}
          </p>
        )}
        <DialogButtons
          pending={pending}
          label={t(
            same === null ? "toRead.form.save" : "toRead.form.addAnyway",
          )}
          onClose={onClose}
        />
      </form>
    </Dialog>
  );
}

export function ToReadNoteDialog({
  client,
  entry,
  onClose,
  onSaved,
}: Readonly<{
  client: LegivumApiClient;
  entry: ToReadEntry;
  onClose: () => void;
  onSaved: (entry: ToReadEntry) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [note, setNote] = useState(entry.note ?? "");
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<ToReadFailureKind | null>(null);

  const submit = async (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    setPending(true);
    const outcome = await changeToReadNote(client, entry, note);
    setPending(false);
    if (outcome.kind === "ok") onSaved(outcome.entry);
    else setFailure(outcome.kind);
  };

  return (
    <Dialog title={entry.title} onClose={onClose} closeDisabled={pending}>
      <form className="stack" onSubmit={(event) => void submit(event)}>
        <NoteField id={`${id}-note`} value={note} onChange={setNote} />
        {failure === null ? null : (
          <p role="alert" className="notice notice--error">
            {toReadFailure(t, failure)}
          </p>
        )}
        <DialogButtons
          pending={pending}
          label={t("toRead.note.save")}
          onClose={onClose}
        />
      </form>
    </Dialog>
  );
}

function NoteField({
  id,
  value,
  onChange,
}: Readonly<{
  id: string;
  value: string;
  onChange: (value: string) => void;
}>) {
  const { t } = useTranslation();
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {t("toRead.note.label")}
      </label>
      <textarea
        id={id}
        className="input"
        rows={3}
        maxLength={NOTE_LENGTH}
        placeholder={t("toRead.note.placeholder")}
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
      />
    </div>
  );
}

function DialogButtons({
  pending,
  label,
  onClose,
}: Readonly<{ pending: boolean; label: string; onClose: () => void }>) {
  const { t } = useTranslation();
  return (
    <div className="row justify-end">
      <button
        type="button"
        className="btn btn--ghost"
        disabled={pending}
        onClick={onClose}
      >
        {t("reading.manage.cancel")}
      </button>
      <button type="submit" className="btn btn--primary" disabled={pending}>
        {pending ? t("reading.saving") : label}
      </button>
    </div>
  );
}
