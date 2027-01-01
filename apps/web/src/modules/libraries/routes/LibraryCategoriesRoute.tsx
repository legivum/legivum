import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { normalizeLanguage } from "../../../shared/i18n/languagePreference";
import { Dialog } from "../../../shared/ui/Dialog";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth } from "../../identity-access";
import {
  changeLibraryCategory,
  createLibraryCategory,
  listLibraryCategories,
  removeLibraryCategory,
  type CategoryFailure,
  type LibraryCategory,
} from "../api/categoryApi";
import { WITHOUT_CATEGORY } from "../api/libraryApi";
import { indented, inTreeOrder, possibleParents } from "../categoryTree";
import { commonSubjects, subjectLabel, subjectNamed } from "../commonSubjects";
import {
  mayEditBooks,
  readLibraryState,
  useLibrarySummary,
} from "../state/useLibrarySummary";

export function LibraryCategoriesRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const { t } = useTranslation();
  if (status === "loading")
    return (
      <div role="status" className="pending-state">
        {t("categories.loading")}
      </div>
    );
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined)
    return <Navigate to="/libraries" replace />;
  return (
    <LibraryCategories
      key={libraryId}
      client={apiClient}
      libraryId={libraryId}
    />
  );
}

function LibraryCategories({
  client,
  libraryId,
}: Readonly<{ client: LegivumApiClient; libraryId: string }>) {
  const { t, i18n } = useTranslation();
  const language = normalizeLanguage(i18n.resolvedLanguage);
  const known = readLibraryState(useLocation().state);
  const summary = useLibrarySummary(
    client,
    libraryId,
    known.libraryName,
    known.libraryRole,
  );
  const mayEdit = mayEditBooks(summary.role);
  const notify = useToast();
  const [items, setItems] = useState<
    readonly LibraryCategory[] | "loading" | "error"
  >("loading");
  const [booksWithout, setBooksWithout] = useState<number | null>(null);
  const [editing, setEditing] = useState<LibraryCategory | "new" | null>(null);

  const load = useCallback(async () => {
    const found = await listLibraryCategories(client, libraryId);
    setItems(found?.items ?? "error");
    setBooksWithout(found?.booksWithout ?? null);
  }, [client, libraryId]);
  useEffect(() => {
    queueMicrotask(() => void load());
  }, [load]);

  const connect = async (category: LibraryCategory, subject: string) => {
    const failure = await changeLibraryCategory(
      client,
      libraryId,
      category.id,
      category.name,
      subject,
    );
    if (failure !== null) notify(t("categories.saveFailed"));
    void load();
  };

  const books = `/libraries/${libraryId}/books`;
  return (
    <section className="page page--medium">
      <PageHeader
        crumbs={[
          { label: t("navigation.libraries"), to: "/libraries" },
          {
            label: summary.name ?? t("books.title"),
            to: books,
            state: {
              libraryName: summary.name ?? undefined,
              libraryRole: summary.role ?? undefined,
            },
          },
        ]}
        title={t("categories.title")}
      />
      {mayEdit && typeof items !== "string" ? (
        <button
          type="button"
          className="btn btn--secondary mb-3"
          onClick={() => {
            setEditing("new");
          }}
        >
          {t("categories.new")}
        </button>
      ) : null}
      {items === "loading" ? (
        <div role="status" className="pending-state">
          {t("categories.loading")}
        </div>
      ) : items === "error" ? (
        <div role="alert" className="error-state">
          <h2>{t("categories.failed")}</h2>
          <button
            type="button"
            className="btn btn--secondary"
            onClick={() => {
              setItems("loading");
              void load();
            }}
          >
            {t("books.retry")}
          </button>
        </div>
      ) : items.length === 0 ? (
        <p className="status-text">{t("categories.none")}</p>
      ) : (
        <>
          <p className="field__hint mb-3">{t("categories.hint")}</p>
          <ul className="item-list">
            {booksWithout === null || booksWithout === 0 ? null : (
              <li className="py-3">
                <Link
                  to={`${books}?category=${WITHOUT_CATEGORY}`}
                  className="link"
                >
                  {t("categories.without")}
                </Link>{" "}
                <span className="t-caption t-muted whitespace-nowrap">
                  {t("categories.books", { count: booksWithout })}
                </span>
              </li>
            )}
            {inTreeOrder(items).map(({ category, depth }) => {
              const offered =
                category.subject === null ? subjectNamed(category.name) : null;
              const tiedTo =
                category.subject === null
                  ? null
                  : subjectLabel(category.subject, language);
              return (
                <li
                  key={category.id}
                  className="flex items-center justify-between gap-3 py-3"
                  style={{ paddingInlineStart: `${String(depth * 1.25)}rem` }}
                >
                  <div className="min-w-0">
                    <Link
                      to={`${books}?category=${category.id}`}
                      className="link break-words"
                    >
                      {category.name}
                    </Link>{" "}
                    <span className="t-caption t-muted whitespace-nowrap">
                      {t("categories.books", {
                        count: category.totalBookCount,
                      })}
                    </span>
                    {tiedTo === null ? null : (
                      <p className="t-small t-muted m-0">
                        {t("categories.tiedTo", {
                          subject: tiedTo,
                        })}
                      </p>
                    )}
                    {offered === null || !mayEdit ? null : (
                      <button
                        type="button"
                        className="btn btn--ghost btn--sm -ms-3 mt-1 flex w-fit text-start whitespace-normal"
                        onClick={() => void connect(category, offered)}
                      >
                        {t("categories.tie", {
                          subject: subjectLabel(offered, language),
                        })}
                      </button>
                    )}
                  </div>
                  {mayEdit ? (
                    <button
                      type="button"
                      className="btn btn--secondary btn--sm flex-none"
                      aria-label={t("categories.changeNamed", {
                        name: category.name,
                      })}
                      onClick={() => {
                        setEditing(category);
                      }}
                    >
                      {t("categories.change")}
                    </button>
                  ) : null}
                </li>
              );
            })}
          </ul>
        </>
      )}
      {editing === null ? null : (
        <CategoryEditor
          client={client}
          libraryId={libraryId}
          categories={typeof items === "string" ? [] : items}
          category={editing === "new" ? null : editing}
          onClose={() => {
            setEditing(null);
          }}
          onChanged={() => {
            setEditing(null);
            void load();
          }}
        />
      )}
    </section>
  );
}

function CategoryEditor({
  client,
  libraryId,
  categories,
  category,
  onClose,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  categories: readonly LibraryCategory[];
  /** Null for a new one. */
  category: LibraryCategory | null;
  onClose: () => void;
  onChanged: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const language = normalizeLanguage(i18n.resolvedLanguage);
  const [name, setName] = useState(category?.name ?? "");
  const [parentId, setParentId] = useState(category?.parentId ?? "");
  const [subject, setSubject] = useState<string>(category?.subject ?? "");
  const [removing, setRemoving] = useState(false);
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<CategoryFailure | null>(null);

  const run = async (change: () => Promise<CategoryFailure | null>) => {
    setPending(true);
    setFailure(null);
    const problem = await change();
    setPending(false);
    if (problem === null) onChanged();
    else setFailure(problem);
  };
  const subjects = [...commonSubjects]
    .map(([code, label]) => ({ code, label: label[language] }))
    .sort((left, right) => left.label.localeCompare(right.label, language));

  return (
    <Dialog
      title={category?.name ?? t("categories.new")}
      onClose={onClose}
      closeDisabled={pending}
    >
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault();
          void run(() =>
            category === null
              ? createLibraryCategory(client, libraryId, name, parentId || null)
              : changeLibraryCategory(
                  client,
                  libraryId,
                  category.id,
                  name,
                  subject === "" ? null : subject,
                  { id: parentId || null },
                ),
          );
        }}
      >
        <div className="field">
          <label className="field__label" htmlFor="category-name">
            {t("categories.name")}
          </label>
          <input
            id="category-name"
            className="input"
            required
            maxLength={80}
            autoComplete="off"
            value={name}
            onChange={(event) => {
              setName(event.target.value);
            }}
          />
        </div>
        <div className="field">
          <label className="field__label" htmlFor="category-parent">
            {t("categories.parent")}
          </label>
          <select
            id="category-parent"
            className="input"
            aria-describedby="category-parent-hint"
            value={parentId}
            onChange={(event) => {
              setParentId(event.target.value);
            }}
          >
            <option value="">{t("categories.noParent")}</option>
            {possibleParents(categories, category?.id ?? null).map((place) => (
              <option key={place.category.id} value={place.category.id}>
                {indented(place)}
              </option>
            ))}
          </select>
          <p id="category-parent-hint" className="field__hint">
            {t("categories.parentHint")}
          </p>
        </div>
        {category === null ? null : (
          <div className="field">
            <label className="field__label" htmlFor="category-subject">
              {t("categories.subject")}
            </label>
            <select
              id="category-subject"
              className="input"
              aria-describedby="category-subject-hint"
              value={subject}
              onChange={(event) => {
                setSubject(event.target.value);
              }}
            >
              <option value="">{t("categories.noSubject")}</option>
              {/* One this app does not know stays unless the reader changes it. */}
              {subject === "" || commonSubjects.has(subject) ? null : (
                <option value={subject}>{subject}</option>
              )}
              {subjects.map(({ code, label }) => (
                <option key={code} value={code}>
                  {label}
                </option>
              ))}
            </select>
            <p id="category-subject-hint" className="field__hint">
              {t("categories.subjectHint")}
            </p>
          </div>
        )}
        {failure === null ? null : (
          <p role="alert" className="notice notice--error">
            {failure === "name-taken"
              ? t("categories.nameTaken")
              : failure === "too-deep"
                ? t("categories.tooDeep")
                : t("categories.saveFailed")}
          </p>
        )}
        <div className="flex flex-wrap gap-2">
          <button
            type="submit"
            className="btn btn--primary"
            disabled={pending || name.trim() === ""}
          >
            {pending ? t("categories.saving") : t("categories.save")}
          </button>
          {category === null ? null : (
            <button
              type="button"
              className="btn btn--ghost"
              disabled={pending}
              onClick={() => {
                if (removing)
                  void run(() =>
                    removeLibraryCategory(client, libraryId, category.id),
                  );
                else setRemoving(true);
              }}
            >
              {removing ? t("categories.removeSure") : t("categories.remove")}
            </button>
          )}
        </div>
      </form>
    </Dialog>
  );
}
