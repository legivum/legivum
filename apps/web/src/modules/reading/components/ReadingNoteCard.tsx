import type { ReactNode } from "react";
import { useTranslation } from "react-i18next";

import { Menu, MenuItem } from "../../../shared/ui/Menu";
import type { ReadingNote } from "../api/readingNoteApi";

export function ReadingNoteCard({
  note,
  heading,
  onShare,
  onEdit,
  onRemove,
}: Readonly<{
  note: ReadingNote;
  /** The book, where notes on several are listed. */
  heading?: ReactNode;
  /** Offered for notes with a quote. */
  onShare: () => void;
  onEdit: () => void;
  onRemove: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const date = new Intl.DateTimeFormat(i18n.language, {
    dateStyle: "medium",
  }).format(new Date(note.createdAt));
  return (
    <article className="flex items-start gap-3 py-4">
      <div className="grid min-w-0 flex-1 gap-2">
        {heading}
        {note.quote === null ? null : (
          <blockquote className="serif m-0 border-l-2 border-brand pl-3 wrap-anywhere whitespace-pre-line">
            {note.quote}
          </blockquote>
        )}
        {note.text === null ? null : (
          <p className="m-0 wrap-anywhere whitespace-pre-line">{note.text}</p>
        )}
        <p className="t-caption t-muted m-0">
          {note.page === null
            ? date
            : `${t("notes.onPage", { page: Number(note.page) })} · ${date}`}
        </p>
      </div>
      <Menu label={t("notes.actions")}>
        <MenuItem icon="pencil" onSelect={onEdit}>
          {t("notes.edit")}
        </MenuItem>
        {note.quote === null ? null : (
          <MenuItem icon="share" onSelect={onShare}>
            {t("notes.share")}
          </MenuItem>
        )}
        <MenuItem icon="close" onSelect={onRemove}>
          {t("notes.remove")}
        </MenuItem>
      </Menu>
    </article>
  );
}
