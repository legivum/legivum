import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { listBookNotes, type ReadingNote } from "../api/readingNoteApi";
import { ReadingNoteCard } from "./ReadingNoteCard";
import { ReadingNoteDialog, RemoveNoteDialog } from "./ReadingNoteDialogs";

type OpenDialog =
  | Readonly<{ kind: "write"; note: ReadingNote | null }>
  | Readonly<{ kind: "remove"; note: ReadingNote }>;

// The reader's own notes on one book, in the order of its pages.
export function BookNotes({
  client,
  workId,
  currentPage = null,
}: Readonly<{
  client: LegivumApiClient;
  workId: string;
  currentPage?: number | null;
}>) {
  const { t } = useTranslation();
  const [notes, setNotes] = useState<readonly ReadingNote[] | null>(null);
  const [failed, setFailed] = useState(false);
  const [open, setOpen] = useState<OpenDialog | null>(null);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    const loaded = await listBookNotes(client, workId);
    if (version !== requestVersion.current) return;
    setFailed(loaded === null);
    if (loaded !== null) setNotes(loaded);
  }, [client, workId]);

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const done = () => {
    setOpen(null);
    void load();
  };
  return (
    <section className="section" aria-labelledby="book-notes-title">
      <div className="section__head">
        <h2 id="book-notes-title" className="t-h2">
          {t("notes.title")}
        </h2>
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          onClick={() => {
            setOpen({ kind: "write", note: null });
          }}
        >
          <Icon name="plus" size={16} />
          {t("notes.add")}
        </button>
      </div>
      {failed ? (
        <p className="status-text">
          {t("notes.loadFailed")}{" "}
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            onClick={() => void load()}
          >
            {t("notes.retry")}
          </button>
        </p>
      ) : notes === null ? (
        <p role="status" className="status-text">
          {t("notes.loading")}
        </p>
      ) : notes.length === 0 ? (
        <p className="status-text">{t("notes.emptyBook")}</p>
      ) : null}
      {notes === null || notes.length === 0 ? null : (
        <ul className="item-list">
          {notes.map((note) => (
            <li key={note.id}>
              <ReadingNoteCard
                note={note}
                onEdit={() => {
                  setOpen({ kind: "write", note });
                }}
                onRemove={() => {
                  setOpen({ kind: "remove", note });
                }}
              />
            </li>
          ))}
        </ul>
      )}
      {open === null ? null : open.kind === "write" ? (
        <ReadingNoteDialog
          client={client}
          workId={workId}
          note={open.note}
          currentPage={currentPage}
          onClose={() => {
            setOpen(null);
          }}
          onSaved={done}
        />
      ) : (
        <RemoveNoteDialog
          client={client}
          note={open.note}
          onClose={() => {
            setOpen(null);
          }}
          onRemoved={done}
        />
      )}
    </section>
  );
}
