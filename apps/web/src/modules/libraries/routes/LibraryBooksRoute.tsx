import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
} from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import {
  OfflineEmptyState,
  OfflineSavedNotice,
  useLocalDataStore,
  type OfflineBookProjection,
} from "../../../offline";
import { useAuth } from "../../identity-access";
import { StartReadingActions, useReadingStates } from "../../reading";
import {
  addLibraryBook,
  listLibraryBooks,
  type AddBookRequest,
  type BookListItem,
  type CopyLifecycleState,
} from "../api/libraryApi";
import { BookCardActions } from "../components/BookCardActions";
import { BookCoverEditor } from "../components/BookCoverEditor";
import { BookMetadataEditor } from "../components/BookMetadataEditor";
import { PrivateBookCover } from "../components/PrivateBookCover";
import {
  contributorsAreValid,
  optionalLanguage,
  optionalText,
  optionalTextWithin,
  parseBoundedInteger,
  splitContributors,
} from "../components/bookMetadataValidation";
import { SharedCatalogForm } from "../components/SharedCatalogForm";

type ListState =
  "loading" | "ready" | "error" | "unavailable" | "offline-empty";
type AddMode = "manual" | "shared";
type RetryableCreate = Readonly<{ fingerprint: string; key: string }>;

const inputClass = "field-control mt-2";

export function LibraryBooksRoute() {
  const { status, account, apiClient } = useAuth();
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
      isInstanceAdmin={account?.isInstanceAdmin ?? false}
      {...(libraryName === undefined ? {} : { libraryName })}
    />
  );
}

export function AuthenticatedLibraryBooks({
  client,
  libraryId,
  isInstanceAdmin,
  libraryName,
}: {
  client: LegivumApiClient;
  libraryId: string;
  isInstanceAdmin: boolean;
  libraryName?: string;
}) {
  const { t } = useTranslation();
  const [items, setItems] = useState<readonly BookListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [listState, setListState] = useState<ListState>("loading");
  const [offline, setOffline] = useState(false);
  const [offlineFetchedAt, setOfflineFetchedAt] = useState<string | null>(null);
  const [copyState, setCopyState] = useState<CopyLifecycleState>("Active");
  const [loadingMore, setLoadingMore] = useState(false);
  const [editingCatalogEntryId, setEditingCatalogEntryId] = useState<
    string | null
  >(null);
  const [editingCoverEntryId, setEditingCoverEntryId] = useState<string | null>(
    null,
  );
  const [coverRefreshVersion, setCoverRefreshVersion] = useState(0);
  const requestVersion = useRef(0);
  const {
    status: localStoreStatus,
    store,
    revision: localRevision,
    leaseRevision: localLeaseRevision,
  } = useLocalDataStore();

  const load = useCallback(
    async (
      cursor?: string,
      preserveVisibleItems = false,
      localOnly = false,
    ) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) {
        if (!preserveVisibleItems) setListState("loading");
      } else {
        setLoadingMore(true);
      }
      const outcome = localOnly
        ? { kind: "unavailable" as const }
        : await listLibraryBooks(client, libraryId, copyState, cursor);
      if (version !== requestVersion.current) return false;
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        if (outcome.kind === "unavailable") {
          setOffline(true);
          let cached;
          try {
            cached = await store?.readBookPage(libraryId, copyState, null);
          } catch {
            cached = undefined;
          }
          if (version !== requestVersion.current) return false;
          if (cached !== null && cached !== undefined) {
            setItems(toBookListItems(cached.items));
            setNextCursor(cached.nextCursor);
            setOfflineFetchedAt(cached.fetchedAt);
            setListState("ready");
            return true;
          }
          if (cursor === undefined && !preserveVisibleItems) {
            setItems([]);
            setNextCursor(null);
            setOfflineFetchedAt(null);
            setListState("offline-empty");
          } else if (cursor !== undefined) {
            setNextCursor(null);
          }
          return false;
        }
        if (outcome.kind !== "unauthorized" && !preserveVisibleItems) {
          setListState(
            outcome.kind === "forbidden" || outcome.kind === "not-found"
              ? "unavailable"
              : "error",
          );
        }
        return false;
      }
      try {
        await store?.replaceBookPage({
          cursor: cursor ?? null,
          fetchedAt: new Date().toISOString(),
          items: outcome.items,
          libraryId,
          nextCursor: outcome.nextCursor,
          state: copyState,
        });
      } catch {
        // Local cache failures must not turn a valid server response into an error.
      }
      if (version !== requestVersion.current) return false;
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setOffline(false);
      setOfflineFetchedAt(null);
      setListState("ready");
      return true;
    },
    [client, copyState, libraryId, store],
  );

  const refreshOffline = useEffectEvent(() => {
    if (offline) void load(undefined, false, true);
  });
  useEffect(() => {
    queueMicrotask(() => {
      refreshOffline();
    });
  }, [localLeaseRevision]);

  const refreshChangedData = useEffectEvent(() => {
    void load(undefined, false, offline);
  });
  useEffect(() => {
    if (localRevision !== undefined && localRevision > 0)
      queueMicrotask(() => {
        refreshChangedData();
      });
  }, [localRevision]);

  useEffect(() => {
    if (localStoreStatus === "opening") return;
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load, localStoreStatus]);

  useEffect(() => {
    const reloadOnline = () => {
      void load();
    };
    window.addEventListener("online", reloadOnline);
    return () => {
      window.removeEventListener("online", reloadOnline);
    };
  }, [load]);

  const refreshVisibleItems = useCallback(() => load(undefined, true), [load]);

  return (
    <section className="page-shell">
      {offline ||
      listState !== "ready" ||
      editingCatalogEntryId === null ? null : (
        <BookMetadataEditor
          client={client}
          libraryId={libraryId}
          catalogEntryId={editingCatalogEntryId}
          onClose={() => {
            setEditingCatalogEntryId(null);
          }}
          onUpdated={refreshVisibleItems}
        />
      )}
      {offline ||
      listState !== "ready" ||
      editingCoverEntryId === null ? null : (
        <BookCoverEditor
          client={client}
          libraryId={libraryId}
          catalogEntryId={editingCoverEntryId}
          onClose={() => {
            setEditingCoverEntryId(null);
          }}
          onChanged={() => {
            setCoverRefreshVersion((version) => version + 1);
          }}
        />
      )}
      <PageHeader
        context={t("books.eyebrow")}
        title={
          listState === "ready"
            ? (libraryName ?? t("books.title"))
            : t("books.title")
        }
        description={t("books.description")}
        actions={
          <>
            <Link to="/libraries" className="button-secondary">
              {t("books.backToLibraries")}
            </Link>
            {!offline ? (
              <Link
                to={`/libraries/${libraryId}/intake`}
                state={{ libraryName }}
                className="button-primary"
              >
                {t("books.openIntake")}
              </Link>
            ) : null}
          </>
        }
      />

      <div
        className={`mt-8 grid gap-8 lg:items-start ${offline ? "lg:grid-cols-1" : "lg:grid-cols-[minmax(19rem,25rem)_1fr]"}`}
      >
        {offline ? null : (
          <AddBookPanel
            client={client}
            libraryId={libraryId}
            onCreated={load}
          />
        )}
        <div aria-live="polite">
          {offlineFetchedAt === null ? null : (
            <OfflineSavedNotice fetchedAt={offlineFetchedAt} />
          )}
          <div
            className="collection-tabs"
            aria-label={t("books.filters.label")}
          >
            {(["Active", "Archived"] as const).map((value) => (
              <button
                key={value}
                type="button"
                aria-pressed={copyState === value}
                onClick={() => {
                  setCopyState(value);
                }}
                className="focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
              >
                {value === "Active"
                  ? t("books.filters.active")
                  : t("books.filters.archived")}
              </button>
            ))}
          </div>
          {listState === "loading" ? (
            <BooksPending />
          ) : listState === "error" ? (
            <BooksError onRetry={() => void load()} />
          ) : listState === "unavailable" ? (
            <BooksUnavailable />
          ) : listState === "offline-empty" ? (
            <OfflineEmptyState
              title={t("offline.booksEmptyTitle")}
              description={t("offline.booksEmptyDescription")}
              onRetry={() => void load()}
            />
          ) : items.length === 0 ? (
            <EmptyBooks archived={copyState === "Archived"} />
          ) : (
            <BookList
              items={items}
              client={client}
              libraryId={libraryId}
              isInstanceAdmin={isInstanceAdmin}
              onPromoted={refreshVisibleItems}
              onEdit={setEditingCatalogEntryId}
              onEditCover={setEditingCoverEntryId}
              coverRefreshVersion={coverRefreshVersion}
              readOnly={offline}
            />
          )}
          {listState === "ready" && nextCursor !== null && !offline ? (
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

function AddBookPanel({
  client,
  libraryId,
  onCreated,
}: {
  client: LegivumApiClient;
  libraryId: string;
  onCreated: () => Promise<boolean>;
}) {
  const { t } = useTranslation();
  const [mode, setMode] = useState<AddMode>("manual");

  return (
    <div className="editor-panel">
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("books.add.title")}
      </h2>
      <fieldset className="mt-4 min-w-0">
        <legend className="text-sm font-semibold text-ink">
          {t("books.add.modeLegend")}
        </legend>
        <div className="mt-3 flex flex-wrap gap-2">
          <AddModeOption
            value="manual"
            label={t("books.add.modeManual")}
            mode={mode}
            onSelect={setMode}
          />
          <AddModeOption
            value="shared"
            label={t("books.add.modeShared")}
            mode={mode}
            onSelect={setMode}
          />
        </div>
      </fieldset>
      {mode === "manual" ? (
        <AddBookForm
          client={client}
          libraryId={libraryId}
          onCreated={onCreated}
        />
      ) : (
        <SharedCatalogForm
          client={client}
          libraryId={libraryId}
          onCreated={onCreated}
          inputClass={inputClass}
        />
      )}
    </div>
  );
}

function AddModeOption({
  value,
  label,
  mode,
  onSelect,
}: Readonly<{
  value: AddMode;
  label: string;
  mode: AddMode;
  onSelect: (mode: AddMode) => void;
}>) {
  return (
    <label className="inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-md border border-line bg-canvas px-4 text-sm font-semibold text-ink has-[:checked]:border-brand has-[:checked]:bg-brand-soft/40">
      <input
        type="radio"
        name="book-add-mode"
        value={value}
        checked={mode === value}
        onChange={() => {
          onSelect(value);
        }}
        className="size-4 accent-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
      />
      {label}
    </label>
  );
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
  const [titleLanguage, setTitleLanguage] = useState("");
  const [originalTitle, setOriginalTitle] = useState("");
  const [originalTitleLanguage, setOriginalTitleLanguage] = useState("");
  const [subtitle, setSubtitle] = useState("");
  const [editionLanguage, setEditionLanguage] = useState("");
  const [publisher, setPublisher] = useState("");
  const [editionNumber, setEditionNumber] = useState("");
  const [editionStatement, setEditionStatement] = useState("");
  const [durationSeconds, setDurationSeconds] = useState("");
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
    const edition = parseBoundedInteger(editionNumber, 1_000_000);
    const duration = parseBoundedInteger(durationSeconds, 10_000_000);
    const canonicalTitleLanguage = optionalLanguage(titleLanguage);
    const canonicalOriginalTitle = optionalText(originalTitle);
    const canonicalOriginalTitleLanguage = optionalLanguage(
      originalTitleLanguage,
    );
    const canonicalSubtitle = optionalText(subtitle);
    const canonicalEditionLanguage = optionalLanguage(editionLanguage);
    const canonicalPublisher = optionalText(publisher);
    const canonicalEditionStatement = optionalText(editionStatement);
    const contributorsAreInvalid =
      !contributorsAreValid(canonicalAuthors) ||
      !contributorsAreValid(canonicalTranslators);
    if (
      year === undefined ||
      pages === undefined ||
      edition === undefined ||
      duration === undefined ||
      canonicalTitleLanguage === undefined ||
      canonicalOriginalTitle === undefined ||
      canonicalOriginalTitleLanguage === undefined ||
      canonicalSubtitle === undefined ||
      canonicalEditionLanguage === undefined ||
      canonicalPublisher === undefined ||
      canonicalEditionStatement === undefined ||
      (canonicalOriginalTitle === null &&
        canonicalOriginalTitleLanguage !== null) ||
      (format !== "Audiobook" && duration !== null) ||
      !optionalTextWithin(canonicalOriginalTitle, 500) ||
      !optionalTextWithin(canonicalSubtitle, 500) ||
      !optionalTextWithin(canonicalPublisher, 300) ||
      !optionalTextWithin(canonicalEditionStatement, 120) ||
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
      titleLanguage: canonicalTitleLanguage,
      originalTitle: canonicalOriginalTitle,
      originalTitleLanguage: canonicalOriginalTitleLanguage,
      subtitle: canonicalSubtitle,
      editionLanguage: canonicalEditionLanguage,
      publisher: canonicalPublisher,
      publicationYear: year,
      editionNumber: edition,
      editionStatement: canonicalEditionStatement,
      isbn: canonicalIsbn || null,
      pageCount: pages,
      durationSeconds: format === "Audiobook" ? duration : null,
      authors: canonicalAuthors.length === 0 ? null : canonicalAuthors,
      translators:
        canonicalTranslators.length === 0 ? null : canonicalTranslators,
      format,
      copyMedium: medium,
      hideFromPublic: false,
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
      setTitleLanguage("");
      setOriginalTitle("");
      setOriginalTitleLanguage("");
      setSubtitle("");
      setEditionLanguage("");
      setPublisher("");
      setEditionNumber("");
      setEditionStatement("");
      setDurationSeconds("");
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

  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
      className="mt-5"
    >
      <p className="text-sm leading-6 text-muted">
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
              if (value !== "Audiobook") setDurationSeconds("");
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

      <details className="mt-5 rounded-xl border border-line bg-canvas/60 p-4">
        <summary className="min-h-11 cursor-pointer content-center rounded-md text-sm font-semibold text-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand">
          {t("books.add.moreDetails")}
        </summary>
        <p className="mt-2 text-sm leading-6 text-muted">
          {t("books.add.moreDetailsDescription")}
        </p>
        <div className="mt-4 grid gap-4 sm:grid-cols-2">
          <OptionalInput
            id="book-title-language"
            label={t("books.add.titleLanguageLabel")}
            value={titleLanguage}
            onChange={setTitleLanguage}
            inputClass={inputClass}
          />
          <OptionalInput
            id="book-subtitle"
            label={t("books.add.subtitleLabel")}
            value={subtitle}
            onChange={setSubtitle}
            inputClass={inputClass}
          />
          <OptionalInput
            id="book-original-title"
            label={t("books.add.originalTitleLabel")}
            value={originalTitle}
            onChange={setOriginalTitle}
            inputClass={inputClass}
          />
          <OptionalInput
            id="book-original-title-language"
            label={t("books.add.originalTitleLanguageLabel")}
            value={originalTitleLanguage}
            onChange={setOriginalTitleLanguage}
            inputClass={inputClass}
          />
          <OptionalInput
            id="book-edition-language"
            label={t("books.add.editionLanguageLabel")}
            value={editionLanguage}
            onChange={setEditionLanguage}
            inputClass={inputClass}
          />
          <OptionalInput
            id="book-publisher"
            label={t("books.add.publisherLabel")}
            value={publisher}
            onChange={setPublisher}
            inputClass={inputClass}
          />
          <OptionalInput
            id="book-edition-number"
            label={t("books.add.editionNumberLabel")}
            value={editionNumber}
            onChange={setEditionNumber}
            inputClass={inputClass}
            type="number"
            min={1}
            max={1_000_000}
          />
          <OptionalInput
            id="book-edition-statement"
            label={t("books.add.editionStatementLabel")}
            value={editionStatement}
            onChange={setEditionStatement}
            inputClass={inputClass}
          />
          {format === "Audiobook" ? (
            <OptionalInput
              id="book-duration"
              label={t("books.add.durationLabel")}
              value={durationSeconds}
              onChange={setDurationSeconds}
              inputClass={inputClass}
              type="number"
              min={1}
              max={10_000_000}
            />
          ) : null}
        </div>
      </details>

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

function OptionalInput({
  id,
  label,
  value,
  onChange,
  inputClass,
  type = "text",
  min,
  max,
}: Readonly<{
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  inputClass: string;
  type?: "text" | "number";
  min?: number;
  max?: number;
}>) {
  return (
    <label className="text-sm font-semibold" htmlFor={id}>
      {label}
      <input
        id={id}
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        type={type}
        {...(min === undefined ? {} : { min })}
        {...(max === undefined ? {} : { max })}
        autoComplete="off"
        className={inputClass}
      />
    </label>
  );
}

function BooksPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state text-muted">
      {t("books.loading")}
    </div>
  );
}

function EmptyBooks({ archived }: { archived: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="empty-state">
      <h2>
        {archived ? t("books.emptyArchivedTitle") : t("books.emptyTitle")}
      </h2>
      <p>
        {archived
          ? t("books.emptyArchivedDescription")
          : t("books.emptyDescription")}
      </p>
    </div>
  );
}

function BooksError({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="error-state">
      <h2>{t("books.errorTitle")}</h2>
      <p>{t("books.errorDescription")}</p>
      <button type="button" onClick={onRetry} className="button-primary mt-6">
        {t("books.retry")}
      </button>
    </div>
  );
}

function BooksUnavailable() {
  const { t } = useTranslation();
  return (
    <div role="alert" className="error-state">
      <h2>{t("books.unavailableTitle")}</h2>
      <p>{t("books.unavailableDescription")}</p>
    </div>
  );
}

function BookList({
  items,
  client,
  libraryId,
  isInstanceAdmin,
  onPromoted,
  onEdit,
  onEditCover,
  coverRefreshVersion,
  readOnly,
}: {
  items: readonly BookListItem[];
  client: LegivumApiClient;
  libraryId: string;
  isInstanceAdmin: boolean;
  onPromoted: () => Promise<boolean>;
  onEdit: (catalogEntryId: string) => void;
  onEditCover: (catalogEntryId: string) => void;
  coverRefreshVersion: number;
  readOnly: boolean;
}) {
  const { t } = useTranslation();
  const readingStates = useReadingStates(
    client,
    readOnly ? [] : items.map((book) => book.workId),
  );
  return (
    <ul className="grid grid-cols-[repeat(auto-fill,minmax(9rem,1fr))] gap-x-4 gap-y-8 sm:gap-x-5">
      {items.map((book) => {
        const titleId = `book-title-${book.id}`;

        return (
          <li key={book.id} className="min-w-0">
            <article aria-labelledby={titleId} className="min-w-0">
              {readOnly ? (
                <BookCover
                  book={book}
                  titleId={titleId}
                  client={client}
                  libraryId={libraryId}
                  refreshVersion={coverRefreshVersion}
                  offline={readOnly}
                />
              ) : (
                <Link
                  to={`/libraries/${libraryId}/copies/${book.id}`}
                  aria-label={t("books.card.openCopy", { title: book.title })}
                  className="block rounded-r-xl rounded-l-sm focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
                >
                  <BookCover
                    book={book}
                    titleId={titleId}
                    client={client}
                    libraryId={libraryId}
                    refreshVersion={coverRefreshVersion}
                    offline={readOnly}
                  />
                </Link>
              )}

              <div className="mt-3 min-w-0 px-1">
                {book.translators.length === 0 ? null : (
                  <p className="[overflow-wrap:anywhere] text-xs leading-5 text-muted">
                    {t("books.translatedBy", {
                      names: book.translators.join(", "),
                    })}
                  </p>
                )}
                <div className="mt-1 flex flex-wrap gap-x-1 text-xs text-muted">
                  <span>
                    {book.medium === "Digital"
                      ? t("books.media.digital")
                      : t("books.media.physical")}
                  </span>
                  {book.isbn === null ? null : <span>· ISBN {book.isbn}</span>}
                </div>
                {readOnly ? null : (
                  <>
                    <button
                      type="button"
                      onClick={() => {
                        onEditCover(book.catalogEntryId);
                      }}
                      className="mt-2 inline-flex min-h-10 items-center text-xs font-bold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
                    >
                      {t("books.cover.manage")}
                    </button>
                    <Link
                      to={`/libraries/${libraryId}/copies/${book.id}`}
                      className="mt-2 inline-flex min-h-10 items-center text-xs font-bold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
                    >
                      {t("books.card.manageCopy")}
                    </Link>
                    <StartReadingActions
                      client={client}
                      targetKind="LibraryCatalogEntry"
                      targetId={book.catalogEntryId}
                      copyId={book.id}
                      readingState={
                        readingStates.byWorkId.get(book.workId) ?? null
                      }
                      stateLoaded={readingStates.loaded}
                      stateAvailable={readingStates.available}
                    />
                    <BookCardActions
                      client={client}
                      libraryId={libraryId}
                      book={book}
                      isInstanceAdmin={isInstanceAdmin}
                      onPromoted={onPromoted}
                      onEdit={() => {
                        onEdit(book.catalogEntryId);
                      }}
                    />
                  </>
                )}
              </div>
            </article>
          </li>
        );
      })}
    </ul>
  );
}

function BookCover({
  book,
  titleId,
  client,
  libraryId,
  refreshVersion,
  offline,
}: {
  readonly book: BookListItem;
  readonly titleId: string;
  readonly client: LegivumApiClient;
  readonly libraryId: string;
  readonly refreshVersion: number;
  readonly offline: boolean;
}) {
  const { t } = useTranslation();
  const formatLabel =
    book.format === "EBook"
      ? t("books.formats.ebook")
      : book.format === "Audiobook"
        ? t("books.formats.audiobook")
        : t("books.formats.print");
  const authorLabel =
    book.authors.length === 0
      ? t("books.unknownAuthor")
      : book.authors.join(", ");
  return (
    <div
      data-book-cover
      className={`relative aspect-[2/3] overflow-hidden rounded-r-xl rounded-l-sm border border-line shadow-md transition-transform duration-200 hover:-translate-y-1 hover:shadow-lg ${bookCoverTone(book.format)}`}
    >
      <PrivateBookCover
        client={client}
        libraryId={libraryId}
        catalogEntryId={book.catalogEntryId}
        refreshVersion={refreshVersion}
        offline={offline}
      />
      <span
        aria-hidden="true"
        className="absolute inset-y-0 left-0 w-2 border-r border-line/70 bg-ink/5"
      />
      <span
        aria-hidden="true"
        className="absolute inset-3 rounded-r-lg rounded-l-sm border border-line/50"
      />
      <span
        aria-hidden="true"
        className="absolute inset-y-2 right-0 w-1 rounded-l-full bg-canvas/60"
      />
      <div className="relative flex h-full min-w-0 flex-col px-4 py-4 pl-5 sm:px-5 sm:py-5 sm:pl-6">
        <span className="self-start rounded-full border border-line/70 bg-paper/75 px-2 py-1 text-[0.625rem] font-bold uppercase tracking-eyebrow text-ink backdrop-blur-sm">
          {formatLabel}
        </span>
        <div className="my-auto min-w-0 py-3 text-center">
          <h2
            id={titleId}
            className="overflow-hidden [display:-webkit-box] [overflow-wrap:anywhere] [-webkit-box-orient:vertical] [-webkit-line-clamp:4] font-display text-lg font-semibold leading-tight text-ink sm:text-xl"
          >
            {book.title}
          </h2>
          {book.subtitle === null ? null : (
            <p className="mt-2 overflow-hidden [display:-webkit-box] [overflow-wrap:anywhere] [-webkit-box-orient:vertical] [-webkit-line-clamp:2] text-xs leading-5 text-ink">
              {book.subtitle}
            </p>
          )}
        </div>
        <p className="overflow-hidden [display:-webkit-box] [overflow-wrap:anywhere] [-webkit-box-orient:vertical] [-webkit-line-clamp:2] text-center text-xs font-semibold leading-5 text-ink">
          {authorLabel}
        </p>
      </div>
    </div>
  );
}

function bookCoverTone(format: BookListItem["format"]): string {
  if (format === "EBook") return "bg-accent-soft";
  if (format === "Audiobook") return "bg-paper-warm";
  return "bg-brand-soft";
}

function toBookListItems(
  items: readonly OfflineBookProjection[],
): readonly BookListItem[] {
  return items.map((item) => ({
    ...item,
    authors: [...item.authors],
    translators: [...item.translators],
  }));
}
