import { useEffect, useId, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  getBookCategories,
  giveCategories,
  listLibraryCategories,
  MOST_CATEGORIES,
  setBookCategories,
  type CategoryFailure,
} from "../api/categoryApi";
import { inTreeOrder } from "../categoryTree";
import { lettersOf } from "../nameGroups";

type Choice = Readonly<{ name: string; chosen: boolean; depth: number }>;

// The categories of one book, or categories to give to several. A name typed
// here that the library does not have yet becomes a new category.
export function CategoryDialog({
  client,
  libraryId,
  books,
  onClose,
  onSaved,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  books: readonly Readonly<{ catalogEntryId: string; title: string }>[];
  onClose: () => void;
  onSaved: () => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const only = books.length === 1 ? books[0] : undefined;
  const onlyId = only?.catalogEntryId;
  const [choices, setChoices] = useState<
    readonly Choice[] | "loading" | "error"
  >("loading");
  const [typed, setTyped] = useState("");
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<CategoryFailure | null>(null);

  useEffect(() => {
    let left = false;
    void Promise.all([
      listLibraryCategories(client, libraryId),
      onlyId === undefined ? [] : getBookCategories(client, libraryId, onlyId),
    ]).then(([all, own]) => {
      if (left) return;
      const ownIds = new Set(own?.map((item) => item.id));
      setChoices(
        all === null || own === null
          ? "error"
          : inTreeOrder(all.items).map(
              ({ category: { id: categoryId, name }, depth }) => ({
                name,
                depth,
                chosen: ownIds.has(categoryId),
              }),
            ),
      );
    });
    return () => {
      left = true;
    };
  }, [client, libraryId, onlyId]);

  const known = typeof choices === "string" ? [] : choices;
  const chosen = known.filter((choice) => choice.chosen);

  // The list with the typed name chosen, as a category it has or a new one.
  const withTyped = (): readonly Choice[] => {
    const name = typed.trim();
    if (name === "") return known;
    const key = lettersOf(name);
    return known.some((choice) => lettersOf(choice.name) === key)
      ? known.map((choice) =>
          lettersOf(choice.name) === key ? { ...choice, chosen: true } : choice,
        )
      : // A new one lies at the top; first, where the reader sees it at once.
        [{ name, chosen: true, depth: 0 }, ...known];
  };

  const save = async () => {
    // A name still in the field counts, whether or not "Add" was pressed.
    const all = withTyped();
    const names = all
      .filter((choice) => choice.chosen)
      .map((choice) => choice.name);
    setChoices(all);
    setTyped("");
    setPending(true);
    setFailure(null);
    const problem =
      onlyId === undefined
        ? await giveCategories(
            client,
            libraryId,
            books.map((book) => book.catalogEntryId),
            names,
          )
        : await setBookCategories(client, libraryId, onlyId, names);
    setPending(false);
    if (problem === null) onSaved();
    else setFailure(problem);
  };

  const tooMany = chosen.length > MOST_CATEGORIES;
  return (
    <Dialog
      title={
        only === undefined
          ? t("categories.giveTitle", { count: books.length })
          : t("categories.bookTitle", { title: only.title })
      }
      onClose={onClose}
      closeDisabled={pending}
    >
      {choices === "loading" ? (
        <p role="status" className="status-text">
          {t("categories.loading")}
        </p>
      ) : choices === "error" ? (
        <p role="alert" className="notice notice--error">
          {t("categories.failed")}
        </p>
      ) : (
        <form
          className="stack"
          onSubmit={(event) => {
            event.preventDefault();
            void save();
          }}
        >
          <div className="field">
            <label className="field__label" htmlFor={id}>
              {t("categories.new")}
            </label>
            <div className="flex gap-2">
              <input
                id={id}
                className="input min-w-0 flex-1"
                value={typed}
                maxLength={80}
                autoComplete="off"
                placeholder={t("categories.example")}
                onChange={(event) => {
                  setTyped(event.target.value);
                }}
                onKeyDown={(event) => {
                  // Enter adds the name first and saves when there is none.
                  if (event.key !== "Enter" || typed.trim() === "") return;
                  event.preventDefault();
                  setChoices(withTyped());
                  setTyped("");
                }}
              />
              <button
                type="button"
                className="btn btn--secondary"
                disabled={typed.trim() === ""}
                onClick={() => {
                  setChoices(withTyped());
                  setTyped("");
                }}
              >
                {t("categories.add")}
              </button>
            </div>
          </div>
          {known.length === 0 ? null : (
            <fieldset className="m-0 min-w-0 border-0 p-0">
              <legend className="sr-only">{t("categories.title")}</legend>
              <ul className="item-list">
                {known.map((choice) => (
                  <li key={choice.name}>
                    <label
                      className="item-row"
                      style={{
                        paddingInlineStart: `${String(choice.depth * 1.25)}rem`,
                      }}
                    >
                      <input
                        type="checkbox"
                        checked={choice.chosen}
                        onChange={() => {
                          setChoices(
                            known.map((other) =>
                              other === choice
                                ? { ...other, chosen: !other.chosen }
                                : other,
                            ),
                          );
                        }}
                      />
                      <span className="min-w-0 break-words">{choice.name}</span>
                    </label>
                  </li>
                ))}
              </ul>
            </fieldset>
          )}
          {failure !== null || tooMany ? (
            <p role="alert" className="notice notice--error">
              {tooMany || failure === "too-many"
                ? t("categories.tooMany", { maximum: MOST_CATEGORIES })
                : t("categories.saveFailed")}
            </p>
          ) : null}
          <div className="sticky bottom-0 bg-surface py-2">
            <button
              type="submit"
              className="btn btn--primary"
              disabled={
                pending ||
                tooMany ||
                (only === undefined &&
                  chosen.length === 0 &&
                  typed.trim() === "")
              }
            >
              {pending ? t("categories.saving") : t("categories.save")}
            </button>
          </div>
        </form>
      )}
    </Dialog>
  );
}
