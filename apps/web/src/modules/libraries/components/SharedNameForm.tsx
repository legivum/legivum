import { useId, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { renameLibraryNames, type LibraryNameKind } from "../api/libraryApi";
import type { BookName } from "../nameGroups";

// Some spellings of one publisher or author, and the name they will all get. A name that
// does not belong here can be unticked.
export function SharedNameForm({
  client,
  libraryId,
  kind,
  names,
  suggestion,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  kind: LibraryNameKind;
  names: readonly BookName[];
  suggestion: string;
  onChanged: (changedBooks: number) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [left, setLeft] = useState<ReadonlySet<string>>(new Set());
  const [newName, setNewName] = useState(suggestion);
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);

  const wanted = newName.trim();
  const changing = names.filter(
    (item) => !left.has(item.name) && item.name !== wanted,
  );
  const bookCount = changing.reduce((sum, item) => sum + item.bookCount, 0);

  async function apply() {
    if (pending || wanted === "" || bookCount === 0) return;
    setPending(true);
    setFailed(false);
    const outcome = await renameLibraryNames(
      client,
      libraryId,
      kind,
      changing.map((item) => item.name),
      wanted,
    );
    setPending(false);
    if (outcome.kind === "ok") onChanged(outcome.changedBooks);
    else setFailed(true);
  }

  return (
    <form
      className="stack"
      onSubmit={(event) => {
        event.preventDefault();
        void apply();
      }}
    >
      <fieldset className="m-0 min-w-0 border-0 p-0">
        <legend className="sr-only">{t("books.names.together")}</legend>
        <ul className="item-list">
          {names.map((item) => (
            <li key={item.name} className="item-row">
              <input
                id={`${id}-${item.name}`}
                type="checkbox"
                checked={!left.has(item.name)}
                onChange={(event) => {
                  const next = new Set(left);
                  if (event.target.checked) next.delete(item.name);
                  else next.add(item.name);
                  setLeft(next);
                }}
              />
              <label htmlFor={`${id}-${item.name}`} className="min-w-0">
                <span className="break-words">{item.name}</span>{" "}
                <span className="t-caption t-muted whitespace-nowrap">
                  {t("books.names.books", { count: item.bookCount })}
                </span>
              </label>
              <button
                type="button"
                className="btn btn--ghost btn--sm"
                disabled={item.name === wanted}
                aria-label={t("books.names.useName", { name: item.name })}
                onClick={() => {
                  setNewName(item.name);
                }}
              >
                {t("books.names.use")}
              </button>
            </li>
          ))}
        </ul>
      </fieldset>
      <div className="field">
        <label className="field__label" htmlFor={`${id}-name`}>
          {t("books.names.newName")}
        </label>
        <input
          id={`${id}-name`}
          className="input"
          value={newName}
          maxLength={300}
          required
          onChange={(event) => {
            setNewName(event.target.value);
          }}
        />
      </div>
      {failed ? (
        <p role="alert" className="notice notice--error">
          {t("books.names.changeFailed")}
        </p>
      ) : null}
      <div>
        <button
          type="submit"
          className="btn btn--secondary"
          disabled={pending || wanted === "" || bookCount === 0}
        >
          {pending
            ? t("books.names.applying")
            : t("books.names.apply", { count: bookCount })}
        </button>
      </div>
    </form>
  );
}
