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
import { useAuth } from "../../identity-access";
import {
  listLibraries,
  listLibraryLocations,
  type LibraryListItem,
  type LibraryLocation,
} from "../../libraries";
import {
  searchBooks,
  type BookSearchFilters,
  type BookSearchItem,
} from "../api/searchApi";

type SearchState = "idle" | "loading" | "ready" | "error";

const inputClass =
  "min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function SearchRoute() {
  const { status, apiClient } = useAuth();
  if (status === "loading") return <SearchPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error") return <Navigate to="/" replace />;
  return <AuthenticatedSearch client={apiClient} />;
}

function AuthenticatedSearch({ client }: { client: LegivumApiClient }) {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const activeFilters = readFilters(params);
  const [draftQuery, setDraftQuery] = useState(activeFilters.query);
  const [items, setItems] = useState<readonly BookSearchItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [state, setState] = useState<SearchState>(
    activeFilters.query.length >= 2 ? "loading" : "idle",
  );
  const [loadingMore, setLoadingMore] = useState(false);
  const [libraries, setLibraries] = useState<readonly LibraryListItem[]>([]);
  const [locations, setLocations] = useState<readonly LibraryLocation[]>([]);
  const requestVersion = useRef(0);

  useEffect(() => {
    void listLibraries(client).then((outcome) => {
      if (outcome.kind === "ok") setLibraries(outcome.items);
    });
  }, [client]);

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
        ...(activeFilters.readingStatus === undefined
          ? {}
          : { readingStatus: activeFilters.readingStatus }),
        ...(cursor === undefined ? {} : { cursor }),
      });
      if (version !== requestVersion.current) return;
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        setState("error");
        return;
      }
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setState("ready");
    },
    [
      activeFilters.libraryId,
      activeFilters.locationId,
      activeFilters.query,
      activeFilters.readingStatus,
      activeFilters.state,
      client,
    ],
  );

  useEffect(() => {
    if (activeFilters.query.length < 2) {
      requestVersion.current += 1;
      queueMicrotask(() => {
        setDraftQuery(activeFilters.query);
        setItems([]);
        setNextCursor(null);
        setState("idle");
      });
      return;
    }
    queueMicrotask(() => {
      setDraftQuery(activeFilters.query);
    });
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [
    activeFilters.query,
    activeFilters.libraryId,
    activeFilters.locationId,
    activeFilters.state,
    activeFilters.readingStatus,
    load,
  ]);

  function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    const next = new URLSearchParams(params);
    const query = draftQuery.trim();
    if (query.length >= 2) next.set("q", query);
    else next.delete("q");
    setParams(next);
  }

  function updateFilter(name: string, value: string) {
    const next = new URLSearchParams(params);
    if (value === "") next.delete(name);
    else next.set(name, value);
    if (name === "libraryId") next.delete("locationId");
    setParams(next);
  }

  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-7xl px-5 py-8 sm:px-8 sm:py-12 lg:px-12">
      <div className="border-b border-line pb-7">
        <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("search.eyebrow")}
        </p>
        <h1 className="mt-2 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
          {t("search.title")}
        </h1>
        <p className="mt-3 max-w-2xl leading-7 text-muted">
          {t("search.description")}
        </p>
      </div>

      <form
        onSubmit={submit}
        className="mt-8 rounded-2xl border border-line bg-paper/80 p-5 shadow-sm sm:p-6"
      >
        <label htmlFor="book-search" className="text-sm font-semibold text-ink">
          {t("search.queryLabel")}
        </label>
        <div className="mt-2 flex flex-col gap-3 sm:flex-row">
          <input
            id="book-search"
            type="search"
            value={draftQuery}
            minLength={2}
            maxLength={100}
            onChange={(event) => {
              setDraftQuery(event.target.value);
            }}
            placeholder={t("search.queryPlaceholder")}
            className={inputClass}
          />
          <button
            type="submit"
            className="min-h-11 shrink-0 rounded-full bg-brand px-7 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
          >
            {t("search.submit")}
          </button>
        </div>

        <fieldset className="mt-5 grid gap-4 border-0 p-0 sm:grid-cols-2 lg:grid-cols-4">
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
            disabled={activeFilters.libraryId === undefined}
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
            label={t("search.readingStatus")}
            value={activeFilters.readingStatus ?? ""}
            onChange={(value) => {
              updateFilter("readingStatus", value);
            }}
          >
            <option value="">{t("search.anyReadingStatus")}</option>
            <option value="NotStarted">{t("search.notStarted")}</option>
            <option value="Reading">{t("search.reading")}</option>
            <option value="Paused">{t("search.paused")}</option>
            <option value="Completed">{t("search.completed")}</option>
            <option value="Abandoned">{t("search.abandoned")}</option>
          </SelectFilter>
        </fieldset>
      </form>

      <div className="mt-8" aria-live="polite">
        {state === "idle" ? (
          <SearchMessage
            title={t("search.idleTitle")}
            description={t("search.idleDescription")}
          />
        ) : null}
        {state === "loading" ? <SearchPending /> : null}
        {state === "error" ? (
          <SearchMessage
            alert
            title={t("search.errorTitle")}
            description={t("search.errorDescription")}
          />
        ) : null}
        {state === "ready" && items.length === 0 ? (
          <SearchMessage
            title={t("search.emptyTitle")}
            description={t("search.emptyDescription")}
          />
        ) : null}
        {state === "ready" && items.length > 0 ? (
          <SearchResults items={items} />
        ) : null}
        {state === "ready" && nextCursor !== null ? (
          <button
            type="button"
            disabled={loadingMore}
            onClick={() => {
              void load(nextCursor);
            }}
            className="mt-7 min-h-11 rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink shadow-sm disabled:opacity-70"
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
    <label className="text-sm font-semibold text-ink">
      {label}
      <select
        value={value}
        disabled={disabled}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className={`${inputClass} mt-2 disabled:cursor-not-allowed disabled:opacity-60`}
      >
        {children}
      </select>
    </label>
  );
}

function SearchResults({ items }: { items: readonly BookSearchItem[] }) {
  const { t } = useTranslation();
  return (
    <ul className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-x-5 gap-y-8">
      {items.map((book) => (
        <li key={book.copyId} className="min-w-0">
          <article className="min-w-0">
            <Link
              to={`/libraries/${book.libraryId}/copies/${book.copyId}`}
              aria-label={t("search.openCopy", { title: book.title })}
              className="block rounded-r-xl rounded-l-sm focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
            >
              <div
                data-book-cover
                className={`relative aspect-[2/3] overflow-hidden rounded-r-xl rounded-l-sm border border-line shadow-md transition-transform hover:-translate-y-1 hover:shadow-lg ${book.format === "EBook" ? "bg-accent-soft" : book.format === "Audiobook" ? "bg-paper-warm" : "bg-brand-soft"}`}
              >
                <span
                  aria-hidden
                  className="absolute inset-y-0 left-0 w-2 border-r border-line/70 bg-ink/5"
                />
                <div className="relative flex h-full flex-col px-5 py-5 pl-6">
                  <span className="self-start rounded-full border border-line/70 bg-paper/75 px-2 py-1 text-[0.625rem] font-bold uppercase tracking-eyebrow text-ink">
                    {book.format}
                  </span>
                  <div className="my-auto min-w-0 text-center">
                    <h2 className="overflow-hidden [display:-webkit-box] [overflow-wrap:anywhere] [-webkit-box-orient:vertical] [-webkit-line-clamp:4] font-display text-xl font-semibold leading-tight text-ink">
                      {book.title}
                    </h2>
                    <p className="mt-3 overflow-hidden text-sm text-muted [display:-webkit-box] [-webkit-box-orient:vertical] [-webkit-line-clamp:2]">
                      {book.authors.length === 0
                        ? t("search.unknownAuthor")
                        : book.authors.join(", ")}
                    </p>
                  </div>
                </div>
              </div>
            </Link>
            <div className="mt-3 min-w-0">
              <p className="truncate text-sm font-semibold text-ink">
                {book.libraryName}
              </p>
              <p className="truncate text-xs text-muted">
                {book.locationName ?? t("search.noLocation")} ·{" "}
                {readingLabel(t, book)}
              </p>
            </div>
          </article>
        </li>
      ))}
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
    <div
      role="status"
      className="grid min-h-52 place-items-center rounded-2xl border border-line bg-paper/60 p-8 text-muted"
    >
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
      className="rounded-2xl border border-dashed border-line bg-paper/50 p-8 text-center sm:p-12"
    >
      <h2 className="font-display text-3xl font-semibold text-ink">{title}</h2>
      <p className="mx-auto mt-3 max-w-lg leading-7 text-muted">
        {description}
      </p>
    </div>
  );
}

function readFilters(params: URLSearchParams): BookSearchFilters {
  const state = params.get("state");
  const readingStatus = params.get("readingStatus");
  const libraryId = params.get("libraryId");
  const locationId = params.get("locationId");
  return {
    query: params.get("q")?.trim() ?? "",
    ...(libraryId === null ? {} : { libraryId }),
    ...(locationId === null ? {} : { locationId }),
    ...(state === "Archived" ? { state } : { state: "Active" as const }),
    ...(readingStatus === "NotStarted" ||
    readingStatus === "Reading" ||
    readingStatus === "Paused" ||
    readingStatus === "Completed" ||
    readingStatus === "Abandoned"
      ? { readingStatus }
      : {}),
  };
}
