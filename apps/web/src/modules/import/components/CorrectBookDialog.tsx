import { useId, useState } from "react";
import { useTranslation } from "react-i18next";

import { Dialog } from "../../../shared/ui/Dialog";
import type { ListedBook } from "../bookList";
import { canonicalIsbn } from "../files/isbn";
import type { BookChange } from "../importRows";

export function CorrectBookDialog({
  book,
  change,
  working,
  onClose,
  onSave,
}: Readonly<{
  book: ListedBook;
  change: BookChange | undefined;
  working: boolean;
  onClose: () => void;
  onSave: (change: BookChange) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [fields, setFields] = useState({
    title: change?.title ?? book.title,
    author: change?.author ?? book.authors.join(", "),
    isbn: change?.isbn ?? book.isbn ?? "",
  });
  const isbnIsWrong =
    fields.isbn.trim() !== "" && canonicalIsbn(fields.isbn) === null;
  const field = (name: keyof typeof fields, maxLength: number) => (
    <div className="field">
      <label className="field__label" htmlFor={`${id}-${name}`}>
        {t(`import.fields.${name}`)}
      </label>
      <input
        id={`${id}-${name}`}
        className="input"
        maxLength={maxLength}
        required={name === "title"}
        autoComplete="off"
        inputMode={name === "isbn" ? "numeric" : undefined}
        aria-invalid={name === "isbn" && isbnIsWrong}
        value={fields[name]}
        onChange={(event) => {
          setFields({ ...fields, [name]: event.target.value });
        }}
      />
    </div>
  );
  return (
    <Dialog
      title={t("import.correctTitle")}
      onClose={onClose}
      closeDisabled={working}
    >
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault();
          onSave(fields);
        }}
      >
        {field("title", 500)}
        {field("author", 300)}
        {field("isbn", 32)}
        {isbnIsWrong ? (
          <p role="alert" className="field__hint">
            {t("import.isbnWrong")}
          </p>
        ) : null}
        <div>
          <button
            type="submit"
            className="btn btn--primary"
            disabled={working || isbnIsWrong || fields.title.trim() === ""}
          >
            {t("import.save")}
          </button>
        </div>
      </form>
    </Dialog>
  );
}
