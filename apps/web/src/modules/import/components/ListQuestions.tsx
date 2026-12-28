import { useMemo } from "react";
import { useTranslation } from "react-i18next";

import type { BookList } from "../bookList";
import type { ListAnswers } from "../importRows";

/** What the file cannot say, asked once for all of its books. */
export function ListQuestions({
  list,
  answers,
  working,
  onChange,
  onRestart,
  onDone,
}: Readonly<{
  list: BookList;
  answers: ListAnswers;
  working: boolean;
  onChange: (answers: ListAnswers) => void;
  onRestart: () => void;
  onDone: () => void;
}>) {
  const { t } = useTranslation();
  const { shelves, toRead, withOthers } = useMemo(() => {
    const counts = new Map<string, number>();
    for (const name of list.books.flatMap((book) => book.shelves))
      counts.set(name, (counts.get(name) ?? 0) + 1);
    return {
      shelves: [...counts].sort(([, left], [, right]) => right - left),
      toRead: list.books.filter(({ status }) => status === "ToRead").length,
      withOthers: list.books.filter(
        ({ otherContributors }) => otherContributors.length > 0,
      ).length,
    };
  }, [list.books]);

  return (
    <form
      className="stack"
      onSubmit={(event) => {
        event.preventDefault();
        onDone();
      }}
    >
      <p className="m-0">
        {t("import.found", { count: list.books.length })}{" "}
        {toRead === 0 ? null : t("import.foundToRead", { count: toRead })}
      </p>
      <fieldset className="m-0 border-0 p-0">
        <legend className="t-h3">{t("import.owned.question")}</legend>
        {([true, false] as const).map((here) => (
          <label key={String(here)} className="choice">
            <input
              type="radio"
              name="read-books"
              checked={answers.readBooksAreHere === here}
              onChange={() => {
                onChange({ ...answers, readBooksAreHere: here });
              }}
            />
            {t(here ? "import.owned.yes" : "import.owned.no")}
          </label>
        ))}
        <p className="field__hint">{t("import.owned.hint")}</p>
      </fieldset>
      {withOthers === 0 ? null : (
        <div>
          <label className="choice">
            <input
              type="checkbox"
              checked={answers.takeOtherContributors}
              aria-describedby="import-others-hint"
              onChange={(event) => {
                onChange({
                  ...answers,
                  takeOtherContributors: event.target.checked,
                });
              }}
            />
            {t("import.others.take")}
          </label>
          <p id="import-others-hint" className="field__hint">
            {t("import.others.hint", { count: withOthers })}
          </p>
        </div>
      )}
      {shelves.length === 0 ? null : (
        <fieldset className="m-0 border-0 p-0">
          <legend className="t-h3">{t("import.shelves.question")}</legend>
          <p className="field__hint">{t("import.shelves.hint")}</p>
          <ul className="item-list max-h-80 overflow-y-auto">
            {shelves.map(([name, count]) => (
              <li key={name}>
                <label className="item-row">
                  <input
                    type="checkbox"
                    checked={answers.shelves.has(name)}
                    onChange={(event) => {
                      const next = new Set(answers.shelves);
                      if (event.target.checked) next.add(name);
                      else next.delete(name);
                      onChange({ ...answers, shelves: next });
                    }}
                  />
                  <span className="min-w-0 break-words">{name}</span>{" "}
                  <span className="t-caption t-muted">
                    {t("categories.books", { count })}
                  </span>
                </label>
              </li>
            ))}
          </ul>
        </fieldset>
      )}
      <p className="field__hint m-0">{t("import.private")}</p>
      <div className="flex flex-wrap gap-2">
        <button type="submit" className="btn btn--primary" disabled={working}>
          {t(working ? "import.comparing" : "import.compare")}
        </button>
        <button
          type="button"
          className="btn btn--ghost"
          disabled={working}
          onClick={onRestart}
        >
          {t("import.otherFile")}
        </button>
      </div>
      <p className="field__hint m-0">{t("import.nothingYet")}</p>
    </form>
  );
}
