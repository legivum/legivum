import { useId } from "react";
import { useTranslation } from "react-i18next";

import type { ListedBook } from "../bookList";
import type { BookChange, ImportOutcome, Placing } from "../importRows";

export function ReviewRow({
  book,
  change,
  placing,
  outcome,
  onChange,
  onCorrect,
}: Readonly<{
  book: ListedBook;
  change: BookChange | undefined;
  placing: Placing;
  outcome: ImportOutcome | undefined;
  onChange: (change: BookChange) => void;
  onCorrect: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const title = change?.title ?? book.title;
  const author = change?.author ?? book.authors.join(", ");
  const match = outcome?.match ?? null;
  const date =
    book.finishedOn === null
      ? (book.finishedYear?.toString() ?? null)
      : new Intl.DateTimeFormat(i18n.language, {
          dateStyle: "medium",
          timeZone: "UTC",
        }).format(new Date(`${book.finishedOn}T00:00:00Z`));

  const number = (value: number) =>
    new Intl.NumberFormat(i18n.language).format(value);
  const facts = [
    book.status === null ? null : t(`import.status.${book.status}`),
    book.status === "Finished" || book.status === "Abandoned"
      ? (date ?? t("import.noDate"))
      : null,
    book.stars === null
      ? null
      : t("import.stars", { count: book.stars, stars: number(book.stars) }),
    book.notes.length === 0 ? null : t("import.notes"),
  ].filter((fact) => fact !== null);
  const isNew = outcome?.status === "New";
  // For a book that is here already, what is missing there.
  const completes =
    outcome?.status !== "Existing"
      ? null
      : outcome.adds.length > 0
        ? t("import.completes", {
            what: outcome.adds.map((add) => t(`import.adds.${add}`)).join(", "),
          })
        : t(
            match?.wasImported === true
              ? "import.importedBefore"
              : "import.complete",
          );

  return (
    <li className="grid gap-2 py-3" data-book={book.sourceId}>
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="serif m-0 break-words">{title}</p>
          <p className="t-small t-muted m-0">
            {author === "" ? t("import.unknownAuthor") : author}
          </p>
          <p className="t-small t-muted m-0">{facts.join(" · ")}</p>
        </div>
        {placing === "skip" ? null : (
          <button
            type="button"
            className="btn btn--ghost btn--sm flex-none"
            aria-label={t("import.correctNamed", { title })}
            onClick={onCorrect}
          >
            {t("import.correct")}
          </button>
        )}
      </div>
      {placing !== "skip" && outcome?.status === "Invalid" ? (
        <p className="t-small m-0">{t("import.invalid")}</p>
      ) : null}
      {book.stars === null || book.starsInFile === null ? null : (
        <p className="t-small m-0">
          {t("import.starsRounded", {
            given: number(book.starsInFile),
            stars: number(book.stars),
          })}
        </p>
      )}
      {book.leftOut.map((what) => (
        <p key={what} className="t-small m-0">
          {t(`import.leftOut.${what}`)}
        </p>
      ))}
      {completes === null ? null : <p className="t-small m-0">{completes}</p>}
      {match === null || placing === "skip" || isNew ? null : (
        <p className="t-small t-muted m-0">
          {t("import.match", {
            title: match.title,
            author: match.authors.join(", ") || t("import.unknownAuthor"),
            library: match.libraryName,
          })}
          {match.isbn === null ? null : ` ISBN ${match.isbn}`}
        </p>
      )}
      {outcome?.status === "Doubtful" && placing !== "skip" ? (
        <div className="flex flex-wrap gap-2">
          {(["same", "another"] as const).map((answer) => (
            <button
              key={answer}
              type="button"
              className="btn btn--secondary btn--sm"
              aria-label={`${t(`import.answer.${answer}`)}: ${title}`}
              onClick={() => {
                onChange({ answer });
              }}
            >
              {t(`import.answer.${answer}`)}
            </button>
          ))}
        </div>
      ) : null}
      {match?.wasImported === true ? null : (
        <div className="flex items-center gap-2">
          <label htmlFor={id} className="sr-only">
            {t("import.placing.label", { title })}
          </label>
          <select
            id={id}
            className="input w-auto max-w-full"
            value={placing}
            onChange={(event) => {
              onChange({ placing: event.target.value as Placing });
            }}
          >
            <option value="here">{t("import.placing.here")}</option>
            <option value="elsewhere">
              {t(
                book.status === "ToRead"
                  ? "import.placing.listOnly"
                  : "import.placing.archive",
              )}
            </option>
            <option value="skip">{t("import.placing.skip")}</option>
          </select>
        </div>
      )}
    </li>
  );
}
