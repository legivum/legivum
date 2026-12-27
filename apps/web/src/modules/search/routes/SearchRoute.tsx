import {
  type SyntheticEvent,
  useCallback,
  useEffect,
  useRef,
  useState,
} from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useSearchParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import { Icon } from "../../../shared/ui/Icon";
import { PageHeader } from "../../../shared/ui/PageHeader";
import {
  OfflineEmptyState,
  OfflineSavedNotice,
  useLocalDataStore,
} from "../../../offline";
import { useAuth } from "../../identity-access";
import {
  listLibraries,
  listLibraryLocations,
  type LibraryListItem,
  type LibraryLocation,
} from "../../libraries";
import { PrivateBookCover } from "../../media";
import {
  searchBooks,
  type BookReadingStatus,
  type BookSearchFilters,
  type BookSearchItem,
} from "../api/searchApi";
import { searchSavedBooks, type SavedSearchResult } from "../savedBookSearch";

type SearchState = "loading" | "ready" | "error" | "offline-empty";

export function SearchRoute() {
  const { status, apiClient } = useAuth();
  if (status === "loading") return <SearchPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error") return <Navigate to="/" replace />;
  return <AuthenticatedSearch client={apiClient} />;
}

// Quick reading-status shelves; the URL keeps the short name (`show=`).
const shelves = {
  unread: ["NotStarted"],
  reading: ["Reading", "Paused"],
  unfinished: ["NotStarted", "Reading", "Paused", "Abandoned"],
  finished: ["Completed"],
  abandoned: ["Abandoned"],
} as const satisfies Record<string, readonly BookReadingStatus[]>;
type Shelf = keyof typeof shelves;
const shelfNames = Object.keys(shelves) as Shelf[];

function AuthenticatedSearch({ client }: { client: LegivumApiClient }) {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const activeFilters = readFilters(params);
  const shelf = readShelf(params);
  const [draftQuery, setDraftQuery] = useState(activeFilters.query);
  // Only a new search in the address replaces what is being typed; opening the
  // page or choosing a filter leaves it alone.
  const [searchedQuery, setSearchedQuery] = useState(activeFilters.query);
  if (searchedQuery !== activeFilters.query) {
    setSearchedQuery(activeFilters.query);
    setDraftQuery(activeFilters.query);
  }
  const [items, setItems] = useState<readonly BookSearchItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [total, setTotal] = useState<number | null>(null);
  const [state, setState] = useState<SearchState>("loading");
  const [loadingMore, setLoadingMore] = useState(false);
  const [libraries, setLibraries] = useState<readonly LibraryListItem[]>([]);
  const [locations, setLocations] = useState<readonly LibraryLocation[]>([]);
  // What this device knows, while the server does not answer.
  const [saved, setSaved] = useState<SavedSearchResult | null>(null);
  const { status: storeStatus, store, leaseRevision } = useLocalDataStore();
  const offline = saved !== null || state === "offline-empty";
  const requestVersion = useRef(0);

  useEffect(() => {
    let current = true;
    void listLibraries(client).then(async (outcome) => {
      const found =
        outcome.kind === "ok"
          ? outcome.items
          : outcome.kind === "unavailable"
            ? (await store?.readLibraryPage(null).catch(() => null))?.items
            : undefined;
      if (current && found !== undefined) setLibraries(found);
    });
    return () => {
      current = false;
    };
  }, [client, store]);

  useEffect(() => {
    if (activeFilters.libraryId === undefined) {
      queueMicrotask(() => {
        setLocations([]);
      });
      return;
    }
    let current = true;
    void listLibraryLocations(client, activeFilters.libraryId).then(
      (outcome) => {
        if (current && outcome.kind === "ok") setLocations(outcome.items);
      },
    );
    return () => {
      current = false;
    };
  }, [activeFilters.libraryId, client]);

  const load = useCallback(
    async (cursor?: string) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) setState("loading");
      else setLoadingMore(true);
      const outcome = await searchBooks(client, {
        query: activeFilters.query,
        ...(activeFilters.libraryId === undefined
          ? {}
          : { libraryId: activeFilters.libraryId }),
        ...(activeFilters.locationId === undefined
          ? {}
          : { locationId: activeFilters.locationId }),
        ...(activeFilters.state === undefined
          ? {}
          : { state: activeFilters.state }),
        ...(shelf === null ? {} : { readingStatuses: shelves[shelf] }),
        sort: activeFilters.sort ?? "newest",
        ...(cursor === undefined ? {} : { cursor }),
      });
      if (version !== requestVersion.current) return;
      setLoadingMore(false);
      if (outcome.kind === "unavailable" && cursor === undefined) {
        const result =
          store === null
            ? null
            : await searchSavedBooks(store, {
                query: activeFilters.query,
                sort: activeFilters.sort ?? "newest",
                ...(activeFilters.libraryId === undefined
                  ? {}
                  : { libraryId: activeFilters.libraryId }),
                ...(activeFilters.state === undefined
                  ? {}
                  : { state: activeFilters.state }),
              }).catch(() => null);
        if (version !== requestVersion.current) return;
        setItems([]);
        setNextCursor(null);
        setSaved(result);
        setState(result === null ? "offline-empty" : "ready");
        return;
      }
      if (outcome.kind !== "ok") {
        setSaved(null);
        setState("error");
        return;
      }
      setSaved(null);
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      if (cursor === undefined) setTotal(outcome.totalCount);
      setState("ready");
    },
    [
      activeFilters.sort,
      activeFilters.libraryId,
      activeFilters.locationId,
      activeFilters.query,
      activeFilters.state,
      shelf,
      client,
      store,
    ],
  );

  useEffect(() => {
    if (storeStatus === "opening") return;
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
    // An ended lease closes what was found on this device.
  }, [load, leaseRevision, storeStatus]);

  useEffect(() => {
    const searchOnline = () => {
      void load();
    };
    window.addEventListener("online", searchOnline);
    return () => {
      window.removeEventListener("online", searchOnline);
    };
  }, [load]);

  function applyQuery(value: string) {
    const next = new URLSearchParams(params);
    const query = value.trim();
    if (query === "") next.delete("q");
    else next.set("q", query);
    setParams(next);
  }

  function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    applyQuery(draftQuery);
  }

  function updateFilter(name: string, value: string) {
    const next = new URLSearchParams(params);
    if (value === "") next.delete(name);
    else next.set(name, value);
    if (name === "libraryId") next.delete("locationId");
    setParams(next);
  }

  return (
    <section className="page">
      <PageHeader title={t("search.title")} />

      <form onSubmit={submit} role="search" className="stack mb-6">
        <div className="flex gap-2">
          <div className="relative min-w-0 flex-1">
            <Icon
              name="search"
              className="pointer-events-none absolute top-1/2 left-3 -translate-y-1/2 text-muted"
            />
            <input
              id="book-search"
              type="search"
              value={draftQuery}
              minLength={2}
              maxLength={100}
              onChange={(event) => {
                setDraftQuery(event.target.value);
                // Clearing the field goes back to browsing.
                if (event.target.value === "" && activeFilters.query !== "")
                  applyQuery("");
              }}
              placeholder={t("search.queryPlaceholder")}
              aria-label={t("search.queryLabel")}
              className="input min-h-12 pl-10 text-base"
            />
          </div>
          <button type="submit" className="btn btn--primary min-h-12">
            {t("search.submit")}
          </button>
        </div>

        <div
          className="chips"
          role="group"
          aria-label={t("search.readingStatus")}
        >
          {[null, ...shelfNames].map((name) => (
            <button
              key={name ?? "all"}
              type="button"
              aria-pressed={shelf === name}
              // Reading states and places are not saved on the device.
              disabled={offline && name !== null}
              onClick={() => {
                updateFilter("show", name ?? "");
              }}
            >
              {t(`search.shelves.${name ?? "all"}`)}
            </button>
          ))}
        </div>

        <fieldset className="row m-0 border-0 p-0">
          <legend className="sr-only">{t("search.filters")}</legend>
          <SelectFilter
            label={t("search.library")}
            value={activeFilters.libraryId ?? ""}
            onChange={(value) => {
              updateFilter("libraryId", value);
            }}
          >
            <option value="">{t("search.allLibraries")}</option>
            {libraries.map((library) => (
              <option key={library.id} value={library.id}>
                {library.name}
              </option>
            ))}
          </SelectFilter>
          <SelectFilter
            label={t("search.location")}
            value={activeFilters.locationId ?? ""}
            disabled={offline || activeFilters.libraryId === undefined}
            onChange={(value) => {
              updateFilter("locationId", value);
            }}
          >
            <option value="">{t("search.allLocations")}</option>
            {locations.map((location) => (
              <option key={location.id} value={location.id}>
                {location.name}
              </option>
            ))}
          </SelectFilter>
          <SelectFilter
            label={t("search.copyState")}
            value={activeFilters.state ?? "Active"}
            onChange={(value) => {
              updateFilter("state", value);
            }}
          >
            <option value="Active">{t("search.active")}</option>
            <option value="Archived">{t("search.archived")}</option>
          </SelectFilter>
          <SelectFilter
            label={t("search.sort")}
            value={activeFilters.sort ?? "newest"}
            onChange={(value) => {
              updateFilter("sort", value === "newest" ? "" : value);
            }}
          >
            <option value="newest">{t("search.sortNewest")}</option>
            <option value="title">{t("search.sortTitle")}</option>
          </SelectFilter>
        </fieldset>
      </form>

      <div aria-live="polite">
        {state === "loading" ? <SearchPending /> : null}
        {state === "error" ? (
          <SearchMessage
            alert
            title={t("search.errorTitle")}
            description={t("search.errorDescription")}
          />
        ) : null}
        {state === "offline-empty" ? (
          <OfflineEmptyState
            title={t("offline.booksEmptyTitle")}
            description={t("search.offlineEmpty")}
            onRetry={() => void load()}
          />
        ) : null}
        {state === "ready" && saved !== null ? (
          <OfflineSavedNotice fetchedAt={saved.fetchedAt} />
        ) : null}
        {state === "ready" && saved !== null && saved.items.length > 0 ? (
          <>
            <p className="t-caption t-muted mb-3">
              {t("search.resultCount", { count: saved.items.length })}
            </p>
            <SavedResults result={saved} client={client} />
          </>
        ) : null}
        {state === "ready" && (saved?.items ?? items).length === 0 ? (
          <SearchMessage
            title={t("search.emptyTitle")}
            description={t("search.emptyDescription")}
          />
        ) : null}
        {state === "ready" && items.length > 0 ? (
          <>
            {total === null ? null : (
              <p className="t-caption t-muted mb-3">
                {t("search.resultCount", { count: total })}
              </p>
            )}
            <SearchResults items={items} client={client} />
          </>
        ) : null}
        {state === "ready" && nextCursor !== null ? (
          <button
            type="button"
            disabled={loadingMore}
            onClick={() => {
              void load(nextCursor);
            }}
            className="btn btn--secondary mx-auto mt-8 flex"
          >
            {loadingMore ? t("search.loadingMore") : t("search.loadMore")}
          </button>
        ) : null}
      </div>
    </section>
  );
}

function SelectFilter({
  label,
  value,
  disabled = false,
  onChange,
  children,
}: Readonly<{
  label: string;
  value: string;
  disabled?: boolean;
  onChange: (value: string) => void;
  children: React.ReactNode;
}>) {
  return (
    <label className="field">
      <span className="field__label t-caption t-muted">{label}</span>
      <select
        value={value}
        disabled={disabled}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className="input w-auto max-w-56"
      >
        {children}
      </select>
    </label>
  );
}

function SearchResults({
  items,
  client,
}: {
  items: readonly BookSearchItem[];
  client: LegivumApiClient;
}) {
  const { t } = useTranslation();
  return (
    <ul className="book-grid">
      {items.map((book) => {
        const status = readingLabel(t, book);
        const mark =
          book.readingStatus === "Reading" || book.readingStatus === "Paused"
            ? "reading"
            : book.readingStatus === "Completed" || book.hasCompleted
              ? "read"
              : null;
        const authors =
          book.authors.length === 0
            ? t("search.unknownAuthor")
            : book.authors.join(", ");
        return (
          <li key={book.copyId} className="min-w-0">
            <article className="book-card">
              <Link
                to={`/libraries/${book.libraryId}/copies/${book.copyId}`}
                state={{ libraryName: book.libraryName }}
                className="book-card__link"
              >
                <BookCover
                  seed={book.title}
                  design={book.coverDesign}
                  title={book.title}
                  author={authors}
                  format={book.format}
                  mark={mark}
                >
                  <PrivateBookCover
                    client={client}
                    libraryId={book.libraryId}
                    catalogEntryId={book.catalogEntryId}
                    refreshVersion={0}
                    offline={false}
                  />
                </BookCover>
                <div className="book-card__text pr-0">
                  <h2 className="book-card__title">{book.title}</h2>
                  <span className="book-card__author">{authors}</span>
                  <span className="book-card__author">
                    {book.locationName === null
                      ? book.libraryName
                      : `${book.libraryName}, ${book.locationName}`}
                  </span>
                  <span className="sr-only">{status}</span>
                </div>
              </Link>
            </article>
          </li>
        );
      })}
    </ul>
  );
}

// A book's own page needs the server, so these lead nowhere.
function SavedResults({
  result,
  client,
}: {
  result: SavedSearchResult;
  client: LegivumApiClient;
}) {
  const { t } = useTranslation();
  return (
    <ul className="book-grid">
      {result.items.map(({ book, libraryId, libraryName }) => {
        const authors =
          book.authors.length === 0
            ? t("search.unknownAuthor")
            : book.authors.join(", ");
        return (
          <li key={book.id} className="min-w-0">
            <article className="book-card">
              <BookCover
                seed={book.title}
                design={book.coverDesign}
                title={book.title}
                author={authors}
                format={book.format}
              >
                <PrivateBookCover
                  client={client}
                  libraryId={libraryId}
                  catalogEntryId={book.catalogEntryId}
                  refreshVersion={0}
                  offline
                />
              </BookCover>
              <div className="book-card__text pr-0">
                <h2 className="book-card__title">{book.title}</h2>
                <span className="book-card__author">{authors}</span>
                <span className="book-card__author">{libraryName}</span>
              </div>
            </article>
          </li>
        );
      })}
    </ul>
  );
}

function readingLabel(
  t: ReturnType<typeof useTranslation>["t"],
  book: BookSearchItem,
): string {
  if (book.readingStatus === "Reading") return t("search.reading");
  if (book.readingStatus === "Paused") return t("search.paused");
  if (book.readingStatus === "Completed" || book.hasCompleted)
    return t("search.completed");
  if (book.readingStatus === "Abandoned") return t("search.abandoned");
  return t("search.notStarted");
}

function SearchPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
      {t("search.loading")}
    </div>
  );
}

function SearchMessage({
  title,
  description,
  alert = false,
}: {
  title: string;
  description: string;
  alert?: boolean;
}) {
  return (
    <div
      {...(alert ? { role: "alert" as const } : {})}
      className={alert ? "error-state" : "empty"}
    >
      <h2>{title}</h2>
      <p>{description}</p>
    </div>
  );
}

function readFilters(params: URLSearchParams): BookSearchFilters {
  const state = params.get("state");
  const sort = params.get("sort");
  const libraryId = params.get("libraryId");
  const locationId = params.get("locationId");
  return {
    query: params.get("q")?.trim() ?? "",
    ...(libraryId === null ? {} : { libraryId }),
    ...(locationId === null ? {} : { locationId }),
    ...(state === "Archived" ? { state } : { state: "Active" as const }),
    ...(sort === "title" ? { sort } : {}),
  };
}

function readShelf(params: URLSearchParams): Shelf | null {
  const show = params.get("show");
  return shelfNames.find((name) => name === show) ?? null;
}
