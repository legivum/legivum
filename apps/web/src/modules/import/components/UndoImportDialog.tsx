import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { Dialog } from "../../../shared/ui/Dialog";
import {
  previewUndo,
  undoImport,
  type PastImport,
  type UndoFailure,
  type UndoPreview,
  type UndoTarget,
} from "../undoApi";
import { usePastImportTexts } from "./usePastImportTexts";

/** Shows what undoing an import removes and keeps, and asks once. */
export function UndoImportDialog({
  client,
  libraryId,
  importId,
  onClose,
  onUndone,
}: UndoTarget &
  Readonly<{
    onClose: () => void;
    /** Without the import when it had been undone somewhere else. */
    onUndone: (undone: PastImport | null) => void;
  }>) {
  const { t } = useTranslation();
  const [preview, setPreview] = useState<UndoPreview | null>(null);
  const [failure, setFailure] = useState<UndoFailure | null>(null);
  const [removing, setRemoving] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const undone = useRef(onUndone);
  useEffect(() => {
    undone.current = onUndone;
  }, [onUndone]);

  useEffect(() => {
    let active = true;
    void previewUndo({ client, libraryId, importId }).then((answer) => {
      if (!active) return;
      if (answer === "undone") undone.current(null);
      else if (typeof answer === "string") setFailure(answer);
      else setPreview(answer);
    });
    return () => {
      active = false;
    };
  }, [client, libraryId, importId, attempt]);

  const lookAgain = (reason: UndoFailure | null) => {
    setPreview(null);
    setFailure(reason);
    setAttempt((count) => count + 1);
  };

  const remove = async (confirmationToken: string) => {
    setRemoving(true);
    setFailure(null);
    const answer = await undoImport(
      { client, libraryId, importId },
      confirmationToken,
    );
    setRemoving(false);
    if (typeof answer !== "string") onUndone(answer);
    else if (answer === "changed") lookAgain(answer);
    else setFailure(answer);
  };

  return (
    <Dialog
      title={t("import.undo.title")}
      onClose={onClose}
      closeDisabled={removing}
    >
      <div className="stack">
        {failure === null ? null : (
          <p role="alert" className="notice notice--error m-0">
            {t(
              failure === "changed"
                ? "import.undo.changed"
                : `import.failure.${failure === "undone" ? "error" : failure}`,
            )}
          </p>
        )}
        {preview === null ? (
          failure === null || failure === "changed" ? (
            <p role="status" className="m-0">
              {t("import.undo.looking")}
            </p>
          ) : (
            <div>
              <button
                type="button"
                className="btn btn--secondary"
                onClick={() => {
                  lookAgain(null);
                }}
              >
                {t("import.undo.retry")}
              </button>
            </div>
          )
        ) : (
          <UndoDetails
            preview={preview}
            removing={removing}
            onClose={onClose}
            onRemove={() => void remove(preview.confirmationToken)}
          />
        )}
      </div>
    </Dialog>
  );
}

function UndoDetails({
  preview,
  removing,
  onClose,
  onRemove,
}: Readonly<{
  preview: UndoPreview;
  removing: boolean;
  onClose: () => void;
  onRemove: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const { when, what } = usePastImportTexts();
  const { import: past, kept } = preview;
  const keptCount = Number(preview.keptCount);
  const removes = {
    books: Number(preview.removes.books),
    readings: Number(preview.removes.readings),
    ratings: Number(preview.removes.ratings),
    notes: Number(preview.removes.notes),
    toRead: Number(preview.removes.toRead),
    categories: Number(preview.removes.categories),
    returnsToList: Number(preview.removes.returnsToList),
  };
  const own = (["readings", "ratings", "notes"] as const)
    .filter((part) => removes[part] > 0)
    .map((part) => t(`import.undo.${part}`, { count: removes[part] }));
  const nothing =
    removes.books + removes.toRead + removes.categories === 0 &&
    own.length === 0;
  const unnamed = keptCount - kept.length;
  return (
    <>
      <p className="m-0 text-muted">
        {when(past)} · {what(past)}
      </p>
      {nothing ? (
        <p className="m-0">{t("import.undo.nothing")}</p>
      ) : (
        <section>
          <h3 className="t-h3 mt-0 mb-1.5">{t("import.undo.removed")}</h3>
          <ul className="m-0 grid list-none gap-1 p-0">
            {removes.books + own.length === 0 ? null : (
              <li>
                {removes.books === 0 ? null : (
                  <strong>
                    {t("import.undo.books", { count: removes.books })}
                  </strong>
                )}
                {removes.books > 0 && own.length > 0 ? ", " : null}
                {new Intl.ListFormat(i18n.language).format(own)}
              </li>
            )}
            {removes.toRead === 0 ? null : (
              <li>
                <strong>
                  {t("import.undo.books", { count: removes.toRead })}
                </strong>{" "}
                {t("import.undo.fromList")}
              </li>
            )}
            {removes.categories === 0 ? null : (
              <li>
                <strong>
                  {t("import.undo.categories", { count: removes.categories })}
                </strong>
                {", "}
                {t("import.undo.emptyCategory")}
              </li>
            )}
          </ul>
          {removes.returnsToList === 0 ? null : (
            <p className="mt-1.5 mb-0">
              {t("import.undo.returns", { count: removes.returnsToList })}
            </p>
          )}
        </section>
      )}
      {keptCount === 0 ? null : (
        <section>
          <h3 className="t-h3 mt-0 mb-1.5">
            {t("import.undo.kept", { count: keptCount })}
          </h3>
          <p className="item-row__meta mt-0 mb-1.5">
            {t("import.undo.keptHint")}
          </p>
          <ul
            // A long list scrolls by itself, also with the keyboard, so the
            // buttons stay near.
            tabIndex={kept.length > 4 ? 0 : undefined}
            aria-label={t("import.undo.kept", { count: keptCount })}
            className="m-0 grid max-h-64 list-none gap-2 overflow-y-auto p-0"
          >
            {kept.map((book, index) => (
              // One title can be there twice.
              <li key={index}>
                <span className="serif">{book.title}</span>
                <br />
                <span className="item-row__meta">
                  {t(`import.undo.reason.${book.reason}`)}
                </span>
              </li>
            ))}
            {unnamed === 0 ? null : (
              <li className="item-row__meta">
                {t("import.undo.more", { count: unnamed })}
              </li>
            )}
          </ul>
        </section>
      )}
      {nothing ? null : (
        <p className="notice notice--warn m-0">{t("import.undo.forGood")}</p>
      )}
      <div className="flex flex-wrap gap-2">
        {nothing ? null : (
          <button
            type="button"
            className="btn btn--danger"
            disabled={removing}
            onClick={onRemove}
          >
            {t(removing ? "import.undo.removing" : "import.undo.confirm")}
          </button>
        )}
        <button
          type="button"
          className="btn btn--ghost"
          disabled={removing}
          onClick={onClose}
        >
          {t(nothing ? "ui.close" : "import.undo.cancel")}
        </button>
      </div>
    </>
  );
}
