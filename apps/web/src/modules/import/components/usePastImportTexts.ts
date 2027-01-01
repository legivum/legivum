import { useTranslation } from "react-i18next";

import type { PastImport } from "../undoApi";

/** How one import is described wherever it is named. */
export function usePastImportTexts() {
  const { t, i18n } = useTranslation();
  const day = new Intl.DateTimeFormat(i18n.language, { dateStyle: "medium" });
  const time = new Intl.DateTimeFormat(i18n.language, {
    dateStyle: "long",
    timeStyle: "short",
  });
  return {
    when: ({ createdAt }: PastImport) => time.format(new Date(createdAt)),
    what: ({ source, bookCount }: PastImport) =>
      `${source === "goodreads" ? "Goodreads" : source} · ${t("import.undo.books", { count: bookCount })}`,
    /** Null for one that can still be undone. */
    ended: ({ undoneAt, keptCount }: PastImport) =>
      undoneAt === null
        ? null
        : [
            t("import.past.undone", { date: day.format(new Date(undoneAt)) }),
            ...(keptCount === null || keptCount === 0
              ? []
              : [t("import.past.stayed", { count: keptCount })]),
          ].join(", "),
    /** Said where the undo was asked for; null when another window did it. */
    done: (undone: PastImport | null) =>
      [
        t("import.undo.done"),
        ...(Number(undone?.keptCount ?? 0) === 0
          ? []
          : [t("import.undo.doneKept", { count: undone?.keptCount ?? 0 })]),
      ].join(" "),
  };
}
