import { useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { createRandomId } from "../../../shared/platform/randomId";
import { useToast } from "../../../shared/ui/toastContext";
import type { BookList, ListedBook } from "../bookList";
import { addRows, compareRows, type ImportFailure } from "../importApi";
import {
  inImportOrder,
  toRow,
  type BookChange,
  type ImportOutcome,
  type ImportRow,
  type ListAnswers,
} from "../importRows";
import { ImportResult } from "./ImportResult";
import { ListQuestions } from "./ListQuestions";
import { ReviewBooks } from "./ReviewBooks";

type Step = "questions" | "review" | "adding" | "done";

/** From the questions about a list to the books in the library. */
export function ImportList({
  client,
  libraryId,
  list,
  onRestart,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  list: BookList;
  onRestart: () => void;
}>) {
  const { t } = useTranslation();
  const notify = useToast();
  // One import, however many parts it is sent in: it can be undone as a whole.
  const [importId] = useState(createRandomId);
  const target = useMemo(
    () => ({ client, libraryId, source: list.source, importId }),
    [client, libraryId, list.source, importId],
  );
  const books = useMemo(() => inImportOrder(list.books), [list.books]);
  const [step, setStep] = useState<Step>("questions");
  const [answers, setAnswers] = useState<ListAnswers>({
    readBooksAreHere: true,
    takeOtherContributors: false,
    shelves: new Set(),
  });
  const [changes, setChanges] = useState<ReadonlyMap<string, BookChange>>(
    () => new Map(),
  );
  /** What the server said it would do, by the book's ID. */
  const [found, setFound] = useState<ReadonlyMap<string, ImportOutcome>>(
    () => new Map(),
  );
  const [added, setAdded] = useState<ReadonlyMap<string, ImportOutcome>>(
    () => new Map(),
  );
  const [sent, setSent] = useState(0);
  // Two rows can be changed before the first answer is here.
  const [requests, setRequests] = useState(0);
  const working = requests > 0;
  const [failure, setFailure] = useState<ImportFailure | null>(null);

  // Books are still on their way: leaving now would stop them.
  useEffect(() => {
    if (step !== "adding" || !working) return;
    const warn = (event: BeforeUnloadEvent) => {
      event.preventDefault();
    };
    window.addEventListener("beforeunload", warn);
    return () => {
      window.removeEventListener("beforeunload", warn);
    };
  }, [step, working]);

  const track = async (
    request: () => Promise<ImportFailure | null>,
  ): Promise<ImportFailure | null> => {
    setRequests((running) => running + 1);
    setFailure(null);
    const problem = await request();
    setRequests((running) => running - 1);
    setFailure(problem);
    return problem;
  };

  // Compares the books as they are with the change, and keeps the change only
  // when the server has answered.
  const compare = async (
    which: readonly ListedBook[],
    update: BookChange = {},
  ) => {
    const changed = new Map(
      which.map(({ sourceId }) => [
        sourceId,
        { ...changes.get(sourceId), ...update },
      ]),
    );
    const rows = which
      .map((book) =>
        toRow(
          book,
          answers,
          changed.get(book.sourceId),
          found.get(book.sourceId),
        ),
      )
      .filter((row) => row !== null);
    const answered: ImportOutcome[] = [];
    const problem = await track(() =>
      compareRows(target, rows, (outcomes) => {
        answered.push(...outcomes);
      }),
    );
    if (problem !== null) {
      // Far down a long list the message above it is out of sight.
      if (step === "review")
        notify(t(`import.failure.${problem}`), undefined, true);
      return false;
    }
    setFound(
      (current) =>
        new Map([
          ...current,
          ...answered.map((outcome) => [outcome.sourceId, outcome] as const),
        ]),
    );
    setChanges((current) => new Map([...current, ...changed]));
    return true;
  };

  // Everything that has something to add. What is doubtful waits.
  const rowsToAdd = (): ImportRow[] =>
    books.flatMap((book) => {
      const outcome = found.get(book.sourceId);
      if (
        outcome === undefined ||
        outcome.adds.length === 0 ||
        outcome.status === "Doubtful"
      )
        return [];
      const row = toRow(book, answers, changes.get(book.sourceId), outcome);
      return row === null ? [] : [row];
    });

  const add = async () => {
    const done = new Map(added);
    const waiting = rowsToAdd().filter(({ sourceId }) => !done.has(sourceId));
    setStep("adding");
    const problem = await track(() =>
      addRows(target, waiting, (outcomes) => {
        for (const outcome of outcomes) done.set(outcome.sourceId, outcome);
        setSent(done.size);
      }),
    );
    setAdded(done);
    if (problem === null) setStep("done");
  };

  if (step === "done")
    return (
      <ImportResult
        client={client}
        libraryId={libraryId}
        importId={importId}
        books={books}
        outcomes={added}
        onRestart={onRestart}
      />
    );
  if (step === "adding") {
    const total = rowsToAdd().length;
    return (
      <div className="stack">
        <p role="status" className="m-0">
          {t("import.adding", { done: sent, count: total })}
        </p>
        <div
          className="progress"
          role="progressbar"
          aria-label={t("import.title")}
          aria-valuemin={0}
          aria-valuemax={total}
          aria-valuenow={sent}
        >
          <span
            style={{ "--value": `${String((sent / total) * 100)}%` } as object}
          />
        </div>
        {failure === null ? (
          <p className="field__hint m-0">{t("import.keepOpen")}</p>
        ) : (
          <>
            <p role="alert" className="notice notice--error">
              {t(`import.failure.${failure}`)} {t("import.stopped")}
            </p>
            <div>
              <button
                type="button"
                className="btn btn--primary"
                onClick={() => void add()}
              >
                {t("import.continue")}
              </button>
            </div>
          </>
        )}
      </div>
    );
  }
  return (
    <>
      {failure === null || step === "review" ? null : (
        <p role="alert" className="notice notice--error mb-4">
          {t(`import.failure.${failure}`)}
        </p>
      )}
      {step === "questions" ? (
        <ListQuestions
          list={list}
          answers={answers}
          working={working}
          onChange={setAnswers}
          onRestart={onRestart}
          onDone={() => {
            void compare(books).then((compared) => {
              if (compared) setStep("review");
            });
          }}
        />
      ) : (
        <ReviewBooks
          books={books}
          unreadable={list.unreadable}
          answers={answers}
          changes={changes}
          found={found}
          count={rowsToAdd().length}
          working={working}
          onChange={compare}
          onBack={() => {
            setStep("questions");
          }}
          onAdd={() => void add()}
        />
      )}
    </>
  );
}
