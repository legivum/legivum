import { useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  searchSharedEditions,
  type SharedEditionSearchItem,
} from "../../libraries";
import {
  locationForMedium,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import { canonicalFormat, compatibleMedium } from "../intakeDrafts";
import { createRandomId } from "../../../shared/platform/randomId";

const inputClass = "input mt-1.5";

export function SharedDraftForm({
  client,
  defaults,
  disabled,
  libraryId,
  onSave,
}: Readonly<{
  client: LegivumApiClient;
  defaults: IntakeSessionDefaults;
  disabled: boolean;
  libraryId: string;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
}>) {
  const { t } = useTranslation();
  const [query, setQuery] = useState("");
  const [state, setState] = useState<"idle" | "loading" | "ready" | "error">(
    "idle",
  );
  const [results, setResults] = useState<readonly SharedEditionSearchItem[]>(
    [],
  );
  const requestVersion = useRef(0);

  const search = async () => {
    const canonical = query.trim();
    if (
      Array.from(canonical).length < 2 ||
      Array.from(canonical).length > 100 ||
      /[\0\r\n]/u.test(canonical)
    ) {
      setState("error");
      return;
    }
    const version = ++requestVersion.current;
    setState("loading");
    const outcome = await searchSharedEditions(client, canonical);
    if (version !== requestVersion.current) return;
    if (outcome.kind === "ok") {
      setResults(outcome.items);
      setState("ready");
    } else {
      setResults([]);
      setState("error");
    }
  };

  const queue = async (item: SharedEditionSearchItem) => {
    const now = currentTimestamp();
    await onSave({
      id: createRandomId(),
      version: 1,
      libraryId,
      idempotencyKey: createRandomId(),
      source: "SharedCatalog",
      status: "Ready",
      failureKind: null,
      createdAt: now,
      updatedAt: now,
      book: {
        sharedEditionId: item.sharedEditionId,
        title: item.title,
        authors: item.authors,
        isbn: item.isbn,
        format: item.format,
        copyMedium: compatibleMedium(
          canonicalFormat(item.format),
          defaults.copyMedium,
        ),
        hideFromPublic: defaults.hideFromPublic,
        locationId: locationForMedium(
          compatibleMedium(canonicalFormat(item.format), defaults.copyMedium),
          defaults.locationId,
        ),
      },
    });
  };

  return (
    <section className="panel">
      <h2 className="t-h3 mb-3">{t("intake.shared.title")}</h2>
      <form
        role="search"
        onSubmit={(event) => {
          event.preventDefault();
          void search();
        }}
        className="mt-4"
      >
        <label
          className="field__label grid gap-1.5"
          htmlFor="intake-shared-query"
        >
          {t("books.shared.queryLabel")}
        </label>
        <input
          id="intake-shared-query"
          type="search"
          value={query}
          onChange={(event) => {
            setQuery(event.target.value);
          }}
          autoComplete="off"
          className={inputClass}
        />
        <button
          type="submit"
          disabled={disabled || state === "loading"}
          className="btn btn--secondary mt-4"
        >
          {state === "loading"
            ? t("books.shared.searching")
            : t("books.shared.search")}
        </button>
      </form>
      <div aria-live="polite" className="mt-4">
        {state === "error" ? (
          <p className="text-sm font-semibold text-ink">
            {t("books.shared.searchError")}
          </p>
        ) : state === "ready" && results.length === 0 ? (
          <p className="text-sm text-muted">{t("books.shared.empty")}</p>
        ) : (
          <ul className="grid gap-2">
            {results.map((item) => (
              <li key={item.sharedEditionId} className="panel">
                <p className="font-semibold text-ink">{item.title}</p>
                <p className="mt-1 text-xs text-muted">
                  {[
                    item.authors.join(", "),
                    item.isbn === null ? null : `ISBN ${item.isbn}`,
                  ]
                    .filter(Boolean)
                    .join(" · ")}
                </p>
                <button
                  type="button"
                  disabled={disabled}
                  onClick={() => {
                    void queue(item);
                  }}
                  className="btn btn--primary mt-3"
                >
                  {t("intake.shared.queue")}
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
}

function currentTimestamp(): number {
  return Date.now();
}
