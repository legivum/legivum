import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useToast } from "../../../shared/ui/toastContext";
import { listImports, type PastImport } from "../undoApi";
import { UndoImportDialog } from "./UndoImportDialog";
import { usePastImportTexts } from "./usePastImportTexts";

/** The reader's earlier imports into this library. Says nothing without any. */
export function PastImports({
  client,
  libraryId,
}: Readonly<{ client: LegivumApiClient; libraryId: string }>) {
  const { t } = useTranslation();
  const notify = useToast();
  const { when, what, ended, done } = usePastImportTexts();
  const [imports, setImports] = useState<readonly PastImport[] | null>([]);
  const [asked, setAsked] = useState(0);
  const [undoing, setUndoing] = useState<PastImport | null>(null);

  useEffect(() => {
    let active = true;
    void listImports(client, libraryId).then((answer) => {
      if (active) setImports(answer);
    });
    return () => {
      active = false;
    };
  }, [client, libraryId, asked]);

  const askAgain = () => {
    setAsked((count) => count + 1);
  };

  if (imports !== null && imports.length === 0) return null;
  return (
    <section className="section" aria-labelledby="past-imports-title">
      <div className="section__head">
        <h2 id="past-imports-title" className="t-h2">
          {t("import.past.title")}
        </h2>
      </div>
      {imports === null ? (
        <p role="alert" className="field__error">
          {t("import.past.failed")}{" "}
          <button
            type="button"
            className="btn btn--ghost btn--sm"
            onClick={askAgain}
          >
            {t("import.undo.retry")}
          </button>
        </p>
      ) : (
        <ul className="item-list">
          {imports.map((past) => (
            <li
              key={past.id}
              className="flex items-center justify-between gap-4 py-3.5"
            >
              <div className="min-w-0">
                <p className="m-0 font-semibold">{when(past)}</p>
                <p className="item-row__meta">
                  {[what(past), ended(past)]
                    .filter((part) => part !== null)
                    .join(" · ")}
                </p>
              </div>
              {past.undoneAt === null ? (
                <button
                  type="button"
                  className="btn btn--secondary btn--sm flex-none"
                  aria-label={t("import.past.undoNamed", {
                    date: when(past),
                  })}
                  onClick={() => {
                    setUndoing(past);
                  }}
                >
                  {t("import.past.undo")}
                </button>
              ) : null}
            </li>
          ))}
        </ul>
      )}
      {undoing === null ? null : (
        <UndoImportDialog
          client={client}
          libraryId={libraryId}
          importId={undoing.id}
          onClose={() => {
            setUndoing(null);
          }}
          onUndone={(undone) => {
            setUndoing(null);
            askAgain();
            notify(done(undone));
          }}
        />
      )}
    </section>
  );
}
