import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useAuth } from "../../identity-access";
import {
  addLibraryBook,
  listLibraryBooks,
  type AddBookRequest,
  type BookListItem,
} from "../api/libraryApi";

type ListState = "loading" | "ready" | "error" | "unavailable";
type RetryableCreate = Readonly<{ fingerprint: string; key: string }>;

export function LibraryBooksRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const location = useLocation();
  const libraryName = readLibraryName(location.state);

  if (status === "loading") return <BooksPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined) {
    return <Navigate to="/libraries" replace />;
  }
  return (
    <AuthenticatedLibraryBooks
      client={apiClient}
      libraryId={libraryId}
      {...(libraryName === undefined ? {} : { libraryName })}
    />
  );
}

export function AuthenticatedLibraryBooks({
  client,
  libraryId,
  libraryName,
}: {
  client: LegivumApiClient;
  libraryId: string;
  libraryName?: string;
}) {
  const { t } = useTranslation();
  const [items, setItems] = useState<readonly BookListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [state, setState] = useState<ListState>("loading");
  const [loadingMore, setLoadingMore] = useState(false);
  const requestVersion = useRef(0);

  const load = useCallback(
    async (cursor?: string) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) setState("loading");
      else setLoadingMore(true);
      const outcome = await listLibraryBooks(client, libraryId, cursor);
      if (version !== requestVersion.current) return false;
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        if (outcome.kind !== "unauthorized") {
          setState(
            outcome.kind === "forbidden" || outcome.kind === "not-found"
              ? "unavailable"
              : "error",
          );
        }
        return false;
      }
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setState("ready");
      return true;
    },
    [client, libraryId],
  );

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-7xl px-5 py-8 sm:px-8 sm:py-12 lg:px-12">
      <div className="border-b border-line pb-7">
        <Link
          to="/libraries"
          className="inline-flex min-h-11 items-center rounded-full text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
        >
          {t("books.backToLibraries")}
        </Link>
        <p className="mt-4 text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("books.eyebrow")}
        </p>
        <h1 className="mt-2 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
          {libraryName ?? t("books.title")}
        </h1>
        <p className="mt-3 max-w-2xl leading-7 text-muted">
          {t("books.description")}
        </p>
      </div>

      <div className="mt-8 grid gap-8 lg:grid-cols-[minmax(19rem,25rem)_1fr] lg:items-start">
        <AddBookForm client={client} libraryId={libraryId} onCreated={load} />
        <div aria-live="polite">
          {state === "loading" ? (
            <BooksPending />
          ) : state === "error" ? (
            <BooksError onRetry={() => void load()} />
          ) : state === "unavailable" ? (
            <BooksUnavailable />
          ) : items.length === 0 ? (
            <EmptyBooks />
          ) : (
            <BookList items={items} />
          )}
          {state === "ready" && nextCursor !== null ? (
            <button
              type="button"
              disabled={loadingMore}
              aria-busy={loadingMore}
              onClick={() => void load(nextCursor)}
              className="mt-6 inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink shadow-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
            >
              {loadingMore ? t("books.loadingMore") : t("books.loadMore")}
            </button>
          ) : null}
        </div>
      </div>
    </section>
  );
}

function readLibraryName(state: unknown): string | undefined {
  if (
    typeof state !== "object" ||
    state === null ||
    !("libraryName" in state) ||
    typeof state.libraryName !== "string"
  ) {
    return undefined;
  }
  return state.libraryName;
}

function AddBookForm({
  client,
  libraryId,
  onCreated,
}: {
  client: LegivumApiClient;
  libraryId: string;
  onCreated: () => Promise<boolean>;
}) {
  const { t } = useTranslation();
  const [title, setTitle] = useState("");
  const [authors, setAuthors] = useState("");
  const [translators, setTranslators] = useState("");
  const [isbn, setIsbn] = useState("");
  const [publicationYear, setPublicationYear] = useState("");
  const [pageCount, setPageCount] = useState("");
  const [format, setFormat] = useState<"Print" | "EBook" | "Audiobook">(
    "Print",
  );
  const [medium, setMedium] = useState<"Physical" | "Digital">("Physical");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [titleError, setTitleError] = useState<string | null>(null);
  const [detailsError, setDetailsError] = useState<string | null>(null);
  const titleInput = useRef<HTMLInputElement>(null);
  const retryable = useRef<RetryableCreate | null>(null);

  const submit = async () => {
    const canonicalTitle = title.trim();
    if (
      canonicalTitle.length === 0 ||
      Array.from(canonicalTitle).length > 500 ||
      /[\r\n\0]/u.test(canonicalTitle)
    ) {
      setTitleError(t("books.add.titleValidation"));
      setMessage(null);
      retryable.current = null;
      queueMicrotask(() => titleInput.current?.focus());
      return;
    }

    const canonicalAuthors = splitContributors(authors);
    const canonicalTranslators = splitContributors(translators);
    const canonicalIsbn = isbn.trim();
    const year = parseBoundedInteger(publicationYear, 9_999);
    const pages = parseBoundedInteger(pageCount, 10_000_000);
    const contributorsAreInvalid =
      !contributorsAreValid(canonicalAuthors) ||
      !contributorsAreValid(canonicalTranslators);
    if (
      year === undefined ||
      pages === undefined ||
      contributorsAreInvalid ||
      /[\r\n\0]/u.test(canonicalIsbn)
    ) {
      setDetailsError(t("books.add.detailsValidation"));
      setMessage(null);
      retryable.current = null;
      return;
    }
    const body: AddBookRequest = {
      title: canonicalTitle,
      titleLanguage: null,
      originalTitle: null,
      originalTitleLanguage: null,
      subtitle: null,
      editionLanguage: null,
      publisher: null,
      publicationYear: year,
      editionNumber: null,
      editionStatement: null,
      isbn: canonicalIsbn || null,
      pageCount: pages,
      durationSeconds: null,
      authors: canonicalAuthors.length === 0 ? null : canonicalAuthors,
      translators:
        canonicalTranslators.length === 0 ? null : canonicalTranslators,
      format,
      copyMedium: medium,
    };
    const fingerprint = JSON.stringify(body);
    const key =
      retryable.current?.fingerprint === fingerprint
        ? retryable.current.key
        : crypto.randomUUID();
    retryable.current = { fingerprint, key };
    setTitleError(null);
    setDetailsError(null);
    setMessage(null);
    setPending(true);
    const outcome = await addLibraryBook(client, libraryId, key, body);
    if (outcome.kind === "created") {
      retryable.current = null;
      setTitle("");
      setAuthors("");
      setTranslators("");
      setIsbn("");
      setPublicationYear("");
      setPageCount("");
      const refreshed = await onCreated();
      setMessage(
        refreshed ? t("books.add.success") : t("books.add.refreshError"),
      );
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "invalid" || outcome.kind === "conflict") {
        retryable.current = null;
      }
      setMessage(
        outcome.kind === "invalid"
          ? t("books.add.validation")
          : outcome.kind === "forbidden"
            ? t("books.add.forbidden")
            : outcome.kind === "not-found"
              ? t("books.add.notFound")
              : outcome.kind === "conflict"
                ? t("books.add.conflict")
                : t("books.add.error"),
      );
    }
    setPending(false);
  };

  const inputClass =
    "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
      className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm backdrop-blur-sm sm:p-6"
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("books.add.title")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("books.add.description")}
      </p>

      <label className="mt-6 block text-sm font-semibold" htmlFor="book-title">
        {t("books.add.titleLabel")}
      </label>
      <input
        ref={titleInput}
        id="book-title"
        value={title}
        onChange={(event) => {
          setTitle(event.target.value);
          setTitleError(null);
        }}
        required
        autoComplete="off"
        aria-invalid={titleError !== null}
        aria-describedby={titleError === null ? undefined : "book-title-error"}
        className={inputClass}
      />
      {titleError === null ? null : (
        <p
          id="book-title-error"
          role="alert"
          className="mt-2 text-sm font-semibold text-ink"
        >
          {titleError}
        </p>
      )}

      <label
        className="mt-4 block text-sm font-semibold"
        htmlFor="book-authors"
      >
        {t("books.add.authorsLabel")}
      </label>
      <input
        id="book-authors"
        value={authors}
        onChange={(event) => {
          setAuthors(event.target.value);
          setDetailsError(null);
        }}
        autoComplete="off"
        className={inputClass}
      />

      <label
        className="mt-4 block text-sm font-semibold"
        htmlFor="book-translators"
      >
        {t("books.add.translatorsLabel")}
      </label>
      <input
        id="book-translators"
        value={translators}
        onChange={(event) => {
          setTranslators(event.target.value);
          setDetailsError(null);
        }}
        autoComplete="off"
        className={inputClass}
      />

      <div className="mt-4 grid gap-4 sm:grid-cols-2">
        <label className="text-sm font-semibold" htmlFor="book-isbn">
          {t("books.add.isbnLabel")}
          <input
            id="book-isbn"
            value={isbn}
            onChange={(event) => {
              setIsbn(event.target.value);
              setDetailsError(null);
            }}
            inputMode="numeric"
            autoComplete="off"
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold" htmlFor="book-year">
          {t("books.add.yearLabel")}
          <input
            id="book-year"
            value={publicationYear}
            onChange={(event) => {
              setPublicationYear(event.target.value);
              setDetailsError(null);
            }}
            type="number"
            min="1"
            max="9999"
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold" htmlFor="book-pages">
          {t("books.add.pagesLabel")}
          <input
            id="book-pages"
            value={pageCount}
            onChange={(event) => {
              setPageCount(event.target.value);
              setDetailsError(null);
            }}
            type="number"
            min="1"
            max="10000000"
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold" htmlFor="book-format">
          {t("books.add.formatLabel")}
          <select
            id="book-format"
            value={format}
            onChange={(event) => {
              const value = event.target.value as typeof format;
              setFormat(value);
              if (value === "Print") setMedium("Physical");
              if (value === "EBook") setMedium("Digital");
            }}
            className={inputClass}
          >
            <option value="Print">{t("books.formats.print")}</option>
            <option value="EBook">{t("books.formats.ebook")}</option>
            <option value="Audiobook">{t("books.formats.audiobook")}</option>
          </select>
        </label>
        <label className="text-sm font-semibold" htmlFor="book-medium">
          {t("books.add.mediumLabel")}
          <select
            id="book-medium"
            value={medium}
            disabled={format !== "Audiobook"}
            onChange={(event) => {
              setMedium(event.target.value as typeof medium);
            }}
            className={inputClass}
          >
            <option value="Physical">{t("books.media.physical")}</option>
            <option value="Digital">{t("books.media.digital")}</option>
          </select>
        </label>
      </div>

      {detailsError === null ? null : (
        <p role="alert" className="mt-4 text-sm font-semibold text-ink">
          {detailsError}
        </p>
      )}

      <button
        type="submit"
        disabled={pending}
        aria-busy={pending}
        className="mt-6 inline-flex min-h-11 w-full items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand disabled:opacity-70"
      >
        {pending ? t("books.add.submitting") : t("books.add.submit")}
      </button>
      {message === null ? null : (
        <p role="status" className="mt-4 text-sm leading-6 text-muted">
          {message}
        </p>
      )}
    </form>
  );
}

function splitContributors(value: string): string[] {
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
}

function contributorsAreValid(items: readonly string[]): boolean {
  return (
    items.length <= 16 &&
    items.every(
      (item) => Array.from(item).length <= 300 && !/[\r\n\0]/u.test(item),
    )
  );
}

function parseBoundedInteger(
  value: string,
  maximum: number,
): number | null | undefined {
  if (value === "") return null;
  const parsed = Number(value);
  return Number.isInteger(parsed) && parsed >= 1 && parsed <= maximum
    ? parsed
    : undefined;
}

function BooksPending() {
  const { t } = useTranslation();
  return (
    <div
      role="status"
      className="grid min-h-52 place-items-center rounded-2xl border border-line bg-paper/60 p-8 text-muted"
    >
      {t("books.loading")}
    </div>
  );
}

function EmptyBooks() {
  const { t } = useTranslation();
  return (
    <div className="rounded-2xl border border-dashed border-line bg-paper/50 p-8 text-center sm:p-12">
      <h2 className="font-display text-3xl font-semibold">
        {t("books.emptyTitle")}
      </h2>
      <p className="mx-auto mt-3 max-w-lg leading-7 text-muted">
        {t("books.emptyDescription")}
      </p>
    </div>
  );
}

function BooksError({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="rounded-2xl border border-line bg-paper p-8">
      <h2 className="font-display text-2xl font-semibold">
        {t("books.errorTitle")}
      </h2>
      <p className="mt-3 text-muted">{t("books.errorDescription")}</p>
      <button
        type="button"
        onClick={onRetry}
        className="mt-6 min-h-11 rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
      >
        {t("books.retry")}
      </button>
    </div>
  );
}

function BooksUnavailable() {
  const { t } = useTranslation();
  return (
    <div role="alert" className="rounded-2xl border border-line bg-paper p-8">
      <h2 className="font-display text-2xl font-semibold">
        {t("books.unavailableTitle")}
      </h2>
      <p className="mt-3 text-muted">{t("books.unavailableDescription")}</p>
    </div>
  );
}

function BookList({ items }: { items: readonly BookListItem[] }) {
  const { t } = useTranslation();
  return (
    <ul className="grid gap-4 sm:grid-cols-2">
      {items.map((book) => (
        <li
          key={book.id}
          className="min-w-0 rounded-2xl border border-line bg-paper/80 p-5 shadow-sm"
        >
          <div className="flex items-start justify-between gap-3">
            <h2 className="min-w-0 [overflow-wrap:anywhere] font-display text-xl font-semibold">
              {book.title}
            </h2>
            <span className="shrink-0 rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-brand">
              {book.format === "EBook"
                ? t("books.formats.ebook")
                : book.format === "Audiobook"
                  ? t("books.formats.audiobook")
                  : t("books.formats.print")}
            </span>
          </div>
          {book.subtitle === null ? null : (
            <p className="mt-1 text-sm text-muted">{book.subtitle}</p>
          )}
          <p className="mt-4 text-sm font-medium text-ink">
            {book.authors.length === 0
              ? t("books.unknownAuthor")
              : book.authors.join(", ")}
          </p>
          {book.translators.length === 0 ? null : (
            <p className="mt-2 text-sm text-muted">
              {t("books.translatedBy", { names: book.translators.join(", ") })}
            </p>
          )}
          <div className="mt-4 flex flex-wrap gap-2 text-xs text-muted">
            <span>
              {book.medium === "Digital"
                ? t("books.media.digital")
                : t("books.media.physical")}
            </span>
            {book.isbn === null ? null : <span>· ISBN {book.isbn}</span>}
          </div>
        </li>
      ))}
    </ul>
  );
}
