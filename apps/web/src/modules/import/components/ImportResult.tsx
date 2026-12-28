import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { ListedBook } from "../bookList";
import type { ImportOutcome } from "../importRows";

export function ImportResult({
  libraryId,
  books,
  outcomes,
  onRestart,
}: Readonly<{
  libraryId: string;
  books: readonly ListedBook[];
  outcomes: ReadonlyMap<string, ImportOutcome>;
  onRestart: () => void;
}>) {
  const { t } = useTranslation();
  const all = [...outcomes.values()];
  const count = (test: (outcome: ImportOutcome) => boolean) =>
    all.filter(test).length;
  const lines = [
    ["books", count(({ adds }) => adds.includes("Book"))],
    ["toRead", count(({ adds }) => adds.includes("ToRead"))],
    [
      "completed",
      count(
        ({ status, adds }) =>
          status === "Existing" && adds.some((add) => add !== "ToRead"),
      ),
    ],
  ] as const;
  // The library changed while the reader was looking, or could not take them.
  const missed = books.filter(({ sourceId }) => {
    const status = outcomes.get(sourceId)?.status;
    return status === "Doubtful" || status === "Invalid" || status === "Failed";
  });
  const tooMany = all.some(({ problem }) => problem === "TooManyCategories");
  return (
    <div className="stack">
      <div role="status" className="notice notice--success">
        <p>{t("import.done")}</p>
        {lines.map(([what, number]) =>
          number === 0 ? null : (
            <p key={what}>{t(`import.result.${what}`, { count: number })}</p>
          ),
        )}
      </div>
      {missed.length === 0 ? null : (
        <div className="notice notice--warn">
          <p>{t("import.missed", { count: missed.length })}</p>
          <p>{t(tooMany ? "import.tooManyCategories" : "import.missedHint")}</p>
          <ul className="m-0 ps-5">
            {missed.map((book) => (
              <li key={book.sourceId}>{book.title}</li>
            ))}
          </ul>
        </div>
      )}
      <p className="field__hint m-0">{t("import.noCovers")}</p>
      <div className="flex flex-wrap gap-2">
        <Link to={`/libraries/${libraryId}/books`} className="btn btn--primary">
          {t("import.toLibrary")}
        </Link>
        <button type="button" className="btn btn--ghost" onClick={onRestart}>
          {t("import.otherFile")}
        </button>
      </div>
    </div>
  );
}
