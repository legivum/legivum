import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { ListedBook, UnreadableRow } from "../bookList";
import {
  groupOf,
  placingOf,
  type BookChange,
  type ImportOutcome,
  type ListAnswers,
  type RowGroup,
} from "../importRows";
import { CorrectBookDialog } from "./CorrectBookDialog";
import { ReviewRow } from "./ReviewRow";

/** Enough to look through; a list can have thousands. */
const SHOWN = 50;
const groups: readonly RowGroup[] = ["new", "here", "unsure", "left"];

export function ReviewBooks({
  books,
  unreadable,
  answers,
  changes,
  found,
  count,
  working,
  onChange,
  onBack,
  onAdd,
}: Readonly<{
  books: readonly ListedBook[];
  unreadable: readonly UnreadableRow[];
  answers: ListAnswers;
  changes: ReadonlyMap<string, BookChange>;
  found: ReadonlyMap<string, ImportOutcome>;
  /** How many books have something to add. */
  count: number;
  working: boolean;
  onChange: (
    books: readonly ListedBook[],
    change: BookChange,
  ) => Promise<boolean>;
  onBack: () => void;
  onAdd: () => void;
}>) {
  const { t } = useTranslation();
  const [shown, setShown] = useState(SHOWN);
  const [correcting, setCorrecting] = useState<ListedBook | null>(null);
  const byGroup = new Map<RowGroup, ListedBook[]>(
    groups.map((group) => [group, []]),
  );
  for (const book of books) {
    const placing = placingOf(book, answers, changes.get(book.sourceId));
    byGroup.get(groupOf(placing, found.get(book.sourceId)))?.push(book);
  }
  const sizeOf = (group: RowGroup) =>
    (byGroup.get(group)?.length ?? 0) +
    (group === "left" ? unreadable.length : 0);
  const unsure = byGroup.get("unsure") ?? [];
  const [group, setGroup] = useState<RowGroup>(() =>
    unsure.length > 0 ? "unsure" : "new",
  );
  const rows = byGroup.get(group) ?? [];
  const list = useRef<HTMLUListElement>(null);
  const answered = useRef(false);
  // An answered book leaves its group and takes the focus with it.
  useEffect(() => {
    if (!answered.current || working) return;
    answered.current = false;
    if (document.activeElement === document.body) list.current?.focus();
  }, [found, working]);
  const change = (which: readonly ListedBook[], update: BookChange) => {
    answered.current = true;
    return onChange(which, update);
  };

  return (
    <div className="stack" aria-busy={working}>
      <p className="m-0" role="status">
        {t("import.ready", { count })}{" "}
        {unsure.length === 0
          ? null
          : t("import.unsureLeft", { count: unsure.length })}
      </p>
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          className="btn btn--primary"
          disabled={working || count === 0}
          onClick={onAdd}
        >
          {t("import.add")}
        </button>
        <button
          type="button"
          className="btn btn--ghost"
          disabled={working}
          onClick={onBack}
        >
          {t("import.back")}
        </button>
      </div>
      <div
        className="segmented justify-self-start"
        role="group"
        aria-label={t("import.groups.label")}
      >
        {groups.map((name) => (
          <button
            key={name}
            type="button"
            aria-pressed={group === name}
            onClick={() => {
              setGroup(name);
              setShown(SHOWN);
            }}
          >
            {t(`import.groups.${name}`)} {sizeOf(name)}
          </button>
        ))}
      </div>
      <p className="status-text">
        {t(
          sizeOf(group) === 0
            ? "import.groupEmpty"
            : `import.groupHint.${group}`,
        )}
      </p>
      {group === "unsure" && unsure.length > 1 ? (
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            disabled={working}
            onClick={() => void change(unsure, { answer: "same" })}
          >
            {t("import.answer.allSame")}
          </button>
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            disabled={working}
            onClick={() => void change(unsure, { answer: "another" })}
          >
            {t("import.answer.allAnother")}
          </button>
        </div>
      ) : null}
      {sizeOf(group) === 0 ? null : (
        <ul ref={list} tabIndex={-1} className="item-list outline-none">
          {rows.slice(0, shown).map((book) => (
            <ReviewRow
              key={book.sourceId}
              book={book}
              change={changes.get(book.sourceId)}
              placing={placingOf(book, answers, changes.get(book.sourceId))}
              outcome={found.get(book.sourceId)}
              onChange={(update) => void change([book], update)}
              onCorrect={() => {
                setCorrecting(book);
              }}
            />
          ))}
          {group !== "left" || rows.length > shown
            ? null
            : unreadable.map((row) => (
                <li key={row.line} className="py-3">
                  <p className="m-0 wrap-anywhere">
                    {row.text === "" ? "…" : row.text}
                  </p>
                  <p className="t-small t-muted m-0">
                    {t("import.line", { line: row.line })}{" "}
                    {t(`import.unreadable.${row.reason}`)}
                  </p>
                </li>
              ))}
        </ul>
      )}
      {rows.length <= shown ? null : (
        <div>
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            onClick={() => {
              setShown(shown + SHOWN);
            }}
          >
            {t("import.more", { shown, count: rows.length })}
          </button>
        </div>
      )}
      {correcting === null ? null : (
        <CorrectBookDialog
          book={correcting}
          change={changes.get(correcting.sourceId)}
          working={working}
          onClose={() => {
            setCorrecting(null);
          }}
          onSave={(update) => {
            void onChange([correcting], update).then((saved) => {
              if (saved) setCorrecting(null);
            });
          }}
        />
      )}
    </div>
  );
}
