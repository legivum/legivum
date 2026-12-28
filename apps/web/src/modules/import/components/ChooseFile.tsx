import { useState } from "react";
import { useTranslation } from "react-i18next";

import { Icon } from "../../../shared/ui/Icon";
import type { BookList } from "../bookList";
import { readGoodreads } from "../files/goodreads";
import { decodeText } from "../files/textFile";

/** A list of ten thousand books with reviews is a few megabytes. */
const LARGEST_FILE = 50_000_000;

type Problem = "unknown-file" | "empty" | "too-large" | "unreadable";

export function ChooseFile({
  onRead,
}: Readonly<{ onRead: (list: BookList) => void }>) {
  const { t } = useTranslation();
  const [reading, setReading] = useState(false);
  const [problem, setProblem] = useState<Problem | null>(null);

  const read = async (file: File) => {
    setProblem(null);
    if (file.size > LARGEST_FILE) {
      setProblem("too-large");
      return;
    }
    setReading(true);
    try {
      const list = readGoodreads(decodeText(await file.arrayBuffer()));
      if (list === null) setProblem("unknown-file");
      else if (list.books.length === 0 && list.unreadable.length === 0)
        setProblem("empty");
      else onRead(list);
    } catch {
      setProblem("unreadable");
    } finally {
      setReading(false);
    }
  };

  return (
    <div className="stack">
      <p className="m-0">{t("import.intro")}</p>
      <ol className="m-0 grid list-decimal gap-1 ps-5">
        <li>{t("import.how.open")}</li>
        <li>{t("import.how.export")}</li>
        <li>{t("import.how.choose")}</li>
      </ol>
      <div>
        <label className="btn btn--primary">
          <Icon name="list" size={18} />
          {t(reading ? "import.reading" : "import.choose")}
          <input
            type="file"
            // Phones hide files of an unexpected type, and they disagree on
            // what a CSV file is.
            accept=".csv,text/csv,text/comma-separated-values,application/csv,application/vnd.ms-excel,text/plain"
            className="sr-only"
            disabled={reading}
            onChange={(event) => {
              const file = event.target.files?.[0];
              if (file !== undefined) void read(file);
              event.target.value = "";
            }}
          />
        </label>
      </div>
      {problem === null ? null : (
        <p role="alert" className="notice notice--error">
          {t(`import.problem.${problem}`)}
        </p>
      )}
      <p className="field__hint m-0">{t("import.nothingYet")}</p>
    </div>
  );
}
