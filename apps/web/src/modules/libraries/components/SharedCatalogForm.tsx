import { useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { StartReadingActions, useReadingStates } from "../../reading";
import {
  reuseSharedBook,
  searchSharedEditions,
  type ReuseSharedBookRequest,
  type SharedEditionSearchItem,
} from "../api/libraryApi";

type SearchState = "idle" | "loading" | "ready" | "error";
type CopyMedium = ReuseSharedBookRequest["copyMedium"];
type RetryableReuse = Readonly<{ fingerprint: string; key: string }>;

const minimumQueryLength = 2;
const maximumQueryLength = 100;

export function SharedCatalogForm({
  client,
  libraryId,
  onCreated,
  inputClass,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  onCreated: () => Promise<boolean>;
  inputClass: string;
}>) {
  const { t } = useTranslation();
  const [query, setQuery] = useState("");
  const [queryError, setQueryError] = useState<string | null>(null);
  const [searchState, setSearchState] = useState<SearchState>("idle");
  const [results, setResults] = useState<readonly SharedEditionSearchItem[]>(
    [],
  );
  const [selected, setSelected] = useState<SharedEditionSearchItem | null>(
    null,
  );
  const [medium, setMedium] = useState<CopyMedium>("Physical");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const queryInput = useRef<HTMLInputElement>(null);
  const searchVersion = useRef(0);
  const retryable = useRef<RetryableReuse | null>(null);

  const search = async () => {
    const canonicalQuery = query.trim();
    const length = Array.from(canonicalQuery).length;
    if (
      length < minimumQueryLength ||
      length > maximumQueryLength ||
      /[\r\n\0]/u.test(canonicalQuery)
    ) {
      setQueryError(t("books.shared.queryValidation"));
      queryInput.current?.focus();
      return;
    }

    const version = ++searchVersion.current;
    setQueryError(null);
    setMessage(null);
    setSelected(null);
    setSearchState("loading");
    const outcome = await searchSharedEditions(client, canonicalQuery);
    if (version !== searchVersion.current) return;
    if (outcome.kind === "ok") {
      setResults(outcome.items);
      setSearchState("ready");
      return;
    }
    setResults([]);
    if (outcome.kind !== "unauthorized") setSearchState("error");
  };

  const select = (item: SharedEditionSearchItem) => {
    setSelected(item);
    setMedium(mediumOptionsFor(item.format)[0]);
    setMessage(null);
  };

  const add = async () => {
    if (selected === null) return;
    const body: ReuseSharedBookRequest = {
      sharedEditionId: selected.sharedEditionId,
      copyMedium: medium,
      hideFromPublic: false,
    };
    const fingerprint = JSON.stringify(body);
    const key =
      retryable.current?.fingerprint === fingerprint
        ? retryable.current.key
        : crypto.randomUUID();
    retryable.current = { fingerprint, key };
    setMessage(null);
    setPending(true);
    const outcome = await reuseSharedBook(client, libraryId, key, body);
    if (outcome.kind === "created") {
      retryable.current = null;
      setSelected(null);
      const refreshed = await onCreated();
      setMessage(
        refreshed ? t("books.shared.success") : t("books.shared.refreshError"),
      );
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "invalid" || outcome.kind === "conflict") {
        retryable.current = null;
      }
      setMessage(
        outcome.kind === "invalid"
          ? t("books.shared.validation")
          : outcome.kind === "forbidden"
            ? t("books.shared.forbidden")
            : outcome.kind === "not-found"
              ? t("books.shared.notFound")
              : outcome.kind === "edition-missing"
                ? t("books.shared.editionMissing")
                : outcome.kind === "conflict"
                  ? t("books.shared.conflict")
                  : t("books.shared.addError"),
      );
    }
    setPending(false);
  };

  const mediumOptions =
    selected === null
      ? ["Physical" as const]
      : mediumOptionsFor(selected.format);

  return (
    <div className="mt-5">
      <p className="text-sm leading-6 text-muted">
        {t("books.shared.description")}
      </p>

      <form
        noValidate
        role="search"
        onSubmit={(event) => {
          event.preventDefault();
          void search();
        }}
        className="mt-6"
      >
        <label
          className="block text-sm font-semibold"
          htmlFor="shared-catalog-query"
        >
          {t("books.shared.queryLabel")}
        </label>
        <p
          id="shared-catalog-query-hint"
          className="mt-1 text-xs leading-5 text-muted"
        >
          {t("books.shared.queryHint")}
        </p>
        <input
          ref={queryInput}
          id="shared-catalog-query"
          type="search"
          value={query}
          onChange={(event) => {
            setQuery(event.target.value);
            setQueryError(null);
          }}
          autoComplete="off"
          aria-invalid={queryError !== null}
          aria-describedby={
            queryError === null
              ? "shared-catalog-query-hint"
              : "shared-catalog-query-hint shared-catalog-query-error"
          }
          className={inputClass}
        />
        {queryError === null ? null : (
          <p
            id="shared-catalog-query-error"
            role="alert"
            className="mt-2 text-sm font-semibold text-ink"
          >
            {queryError}
          </p>
        )}
        <button
          type="submit"
          disabled={searchState === "loading"}
          aria-busy={searchState === "loading"}
          className="mt-4 inline-flex min-h-11 items-center justify-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink shadow-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
        >
          {searchState === "loading"
            ? t("books.shared.searching")
            : t("books.shared.search")}
        </button>
      </form>

      <div aria-live="polite" className="mt-5">
        {searchState === "idle" ? (
          <p className="text-sm leading-6 text-muted">
            {t("books.shared.idle")}
          </p>
        ) : searchState === "loading" ? (
          <p className="text-sm leading-6 text-muted">
            {t("books.shared.loading")}
          </p>
        ) : searchState === "error" ? (
          <p className="text-sm font-semibold leading-6 text-ink">
            {t("books.shared.searchError")}
          </p>
        ) : results.length === 0 ? (
          <p className="text-sm leading-6 text-muted">
            {t("books.shared.empty")}
          </p>
        ) : (
          <SharedResultList
            client={client}
            results={results}
            selectedId={selected?.sharedEditionId ?? null}
            onSelect={select}
          />
        )}
      </div>

      {selected === null ? null : (
        <form
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            void add();
          }}
          className="mt-5"
        >
          <label
            className="block text-sm font-semibold"
            htmlFor="shared-catalog-medium"
          >
            {t("books.shared.mediumLabel")}
          </label>
          <select
            id="shared-catalog-medium"
            value={medium}
            disabled={mediumOptions.length === 1}
            onChange={(event) => {
              setMedium(event.target.value);
            }}
            className={inputClass}
          >
            {mediumOptions.map((option) => (
              <option key={option} value={option}>
                {option === "Digital"
                  ? t("books.media.digital")
                  : t("books.media.physical")}
              </option>
            ))}
          </select>
          <button
            type="submit"
            disabled={pending}
            aria-busy={pending}
            className="mt-5 inline-flex min-h-11 w-full items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand disabled:opacity-70"
          >
            {pending ? t("books.shared.adding") : t("books.shared.add")}
          </button>
        </form>
      )}

      {message === null ? null : (
        <p role="status" className="mt-4 text-sm leading-6 text-muted">
          {message}
        </p>
      )}
    </div>
  );
}

function SharedResultList({
  client,
  results,
  selectedId,
  onSelect,
}: Readonly<{
  client: LegivumApiClient;
  results: readonly SharedEditionSearchItem[];
  selectedId: string | null;
  onSelect: (item: SharedEditionSearchItem) => void;
}>) {
  const { t } = useTranslation();
  const readingStates = useReadingStates(
    client,
    results.map((item) => item.workId),
  );
  return (
    <fieldset className="min-w-0">
      <legend className="text-sm font-semibold text-ink">
        {t("books.shared.resultsLegend")}
      </legend>
      <ul className="mt-3 grid gap-2">
        {results.map((item) => (
          <li key={item.sharedEditionId} className="min-w-0">
            <label className="flex min-h-11 cursor-pointer items-start gap-3 rounded-xl border border-line bg-canvas p-3 text-sm has-[:checked]:border-brand has-[:checked]:bg-brand-soft/40">
              <input
                type="radio"
                name="shared-catalog-edition"
                value={item.sharedEditionId}
                checked={selectedId === item.sharedEditionId}
                onChange={() => {
                  onSelect(item);
                }}
                className="mt-1 size-4 shrink-0 accent-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
              />
              <span className="min-w-0">
                <span className="block font-semibold [overflow-wrap:anywhere] text-ink">
                  {item.title}
                </span>
                {item.subtitle === null ? null : (
                  <span className="mt-1 block [overflow-wrap:anywhere] text-xs leading-5 text-muted">
                    {item.subtitle}
                  </span>
                )}
                <span className="mt-1 block [overflow-wrap:anywhere] text-xs leading-5 text-muted">
                  {[
                    item.authors.length === 0
                      ? t("books.unknownAuthor")
                      : item.authors.join(", "),
                    t(formatKey(item.format)),
                    ...(item.isbn === null ? [] : [`ISBN ${item.isbn}`]),
                  ].join(" · ")}
                </span>
              </span>
            </label>
            <StartReadingActions
              client={client}
              targetKind="SharedEdition"
              targetId={item.sharedEditionId}
              readingState={readingStates.byWorkId.get(item.workId) ?? null}
              stateLoaded={readingStates.loaded}
              stateAvailable={readingStates.available}
            />
          </li>
        ))}
      </ul>
    </fieldset>
  );
}

function formatKey(format: string): string {
  if (format === "EBook") return "books.formats.ebook";
  if (format === "Audiobook") return "books.formats.audiobook";
  return "books.formats.print";
}

// The API rejects a copy medium the shared edition format cannot carry, so the
// form only ever offers the compatible options.
function mediumOptionsFor(
  format: string,
): readonly [CopyMedium, ...CopyMedium[]] {
  if (format === "EBook") return ["Digital"];
  if (format === "Audiobook") return ["Physical", "Digital"];
  return ["Physical"];
}
