import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { ListedBook } from "../bookList";
import type { ImportOutcome } from "../importRows";
import type { PastImport } from "../undoApi";
import { UndoImportDialog } from "./UndoImportDialog";
import { usePastImportTexts } from "./usePastImportTexts";

export function ImportResult({
  client,
  libraryId,
  importId,
  books,
  outcomes,
  onRestart,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  importId: string;
  books: readonly ListedBook[];
  outcomes: ReadonlyMap<string, ImportOutcome>;
  onRestart: () => void;
}>) {
  const { t } = useTranslation();
  const { done } = usePastImportTexts();
  const [undoing, setUndoing] = useState(false);
  const [undone, setUndone] = useState<{ import: PastImport | null } | null>(
    null,
  );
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
  const links = (
    <div className="flex flex-wrap gap-2">
      <Link to={`/libraries/${libraryId}/books`} className="btn btn--primary">
        {t("import.toLibrary")}
      </Link>
      <button type="button" className="btn btn--ghost" onClick={onRestart}>
        {t("import.otherFile")}
      </button>
    </div>
  );
  if (undone !== null)
    return (
      <div className="stack">
        <p role="status" className="notice notice--success m-0">
          {done(undone.import)}
        </p>
        {links}
      </div>
    );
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
      {links}
      {all.some(({ adds }) => adds.length > 0) ? (
        <div>
          <button
            type="button"
            className="btn btn--danger"
            onClick={() => {
              setUndoing(true);
            }}
          >
            {t("import.undo.offer")}
          </button>
        </div>
      ) : null}
      {undoing ? (
        <UndoImportDialog
          client={client}
          libraryId={libraryId}
          importId={importId}
          onClose={() => {
            setUndoing(false);
          }}
          onUndone={(past) => {
            setUndoing(false);
            setUndone({ import: past });
          }}
        />
      ) : null}
    </div>
  );
}
