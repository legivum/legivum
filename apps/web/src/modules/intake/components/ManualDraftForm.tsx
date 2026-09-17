import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  locationForMedium,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import {
  compatibleMedium,
  parseAuthors,
  validManualFields,
} from "../intakeDrafts";
import { ContributorAutocomplete } from "./ContributorAutocomplete";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function ManualDraftForm({
  client,
  disabled,
  defaults,
  libraryId,
  onSave,
  seed,
}: Readonly<{
  client: LegivumApiClient;
  disabled: boolean;
  defaults: IntakeSessionDefaults;
  libraryId: string;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
  seed?: Readonly<{ isbn: string; requestId: number }>;
}>) {
  const { t } = useTranslation();
  const [title, setTitle] = useState("");
  const [authors, setAuthors] = useState("");
  const [publisher, setPublisher] = useState("");
  const [isbn, setIsbn] = useState(seed?.isbn ?? "");
  const [editionNumber, setEditionNumber] = useState("");
  const [editionStatement, setEditionStatement] = useState("");
  const [format, setFormat] = useState<"Print" | "EBook" | "Audiobook">(
    "Print",
  );
  const [validationError, setValidationError] = useState(false);
  const [pending, setPending] = useState(false);
  const titleInput = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (seed === undefined) return;
    titleInput.current?.scrollIntoView({ behavior: "smooth", block: "center" });
    titleInput.current?.focus({ preventScroll: true });
  }, [seed]);

  const submit = async () => {
    const canonicalTitle = title.trim();
    const canonicalAuthors = parseAuthors(authors);
    const canonicalPublisher = publisher.trim();
    const canonicalIsbn = isbn.trim();
    const canonicalEditionStatement = editionStatement.trim();
    const canonicalEditionNumber = parseEditionNumber(editionNumber);
    if (
      !validManualFields(canonicalTitle, canonicalAuthors, canonicalIsbn) ||
      Array.from(canonicalPublisher).length > 300 ||
      /[\0\r\n]/u.test(canonicalPublisher) ||
      canonicalEditionNumber === undefined ||
      Array.from(canonicalEditionStatement).length > 120 ||
      /[\0\r\n]/u.test(canonicalEditionStatement)
    ) {
      setValidationError(true);
      return;
    }
    setPending(true);
    const now = Date.now();
    const saved = await onSave({
      id: crypto.randomUUID(),
      version: 1,
      libraryId,
      idempotencyKey: crypto.randomUUID(),
      source: "Manual",
      status: "Ready",
      failureKind: null,
      createdAt: now,
      updatedAt: now,
      book: {
        title: canonicalTitle,
        authors: canonicalAuthors,
        publisher: canonicalPublisher || null,
        isbn: canonicalIsbn || null,
        editionNumber: canonicalEditionNumber,
        editionStatement: canonicalEditionStatement || null,
        format,
        copyMedium: compatibleMedium(format, defaults.copyMedium),
        hideFromPublic: defaults.hideFromPublic,
        locationId: locationForMedium(
          compatibleMedium(format, defaults.copyMedium),
          defaults.locationId,
        ),
      },
    });
    if (saved) {
      setTitle("");
      setAuthors("");
      setPublisher("");
      setIsbn("");
      setEditionNumber("");
      setEditionStatement("");
      setFormat("Print");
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
      className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm"
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("intake.manual.title")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("intake.manual.description")}
      </p>
      <label
        className="mt-5 block text-sm font-semibold"
        htmlFor="intake-title"
      >
        {t("books.add.titleLabel")}
      </label>
      <input
        id="intake-title"
        ref={titleInput}
        value={title}
        onChange={(event) => {
          setTitle(event.target.value);
          setValidationError(false);
        }}
        autoComplete="off"
        required
        className={inputClass}
      />
      <div className="mt-4">
        <ContributorAutocomplete
          client={client}
          id="intake-authors"
          value={authors}
          kind="authors"
          label={t("books.add.authorsLabel")}
          disabled={disabled}
          onChange={(value) => {
            setAuthors(value);
            setValidationError(false);
          }}
        />
      </div>
      <div className="mt-4">
        <ContributorAutocomplete
          client={client}
          id="intake-publisher"
          value={publisher}
          kind="publishers"
          label={t("books.add.publisherLabel")}
          disabled={disabled}
          onChange={(value) => {
            setPublisher(value);
            setValidationError(false);
          }}
        />
      </div>
      <label className="mt-4 block text-sm font-semibold" htmlFor="intake-isbn">
        {t("books.add.isbnLabel")}
      </label>
      <input
        id="intake-isbn"
        value={isbn}
        onChange={(event) => {
          setIsbn(event.target.value);
          setValidationError(false);
        }}
        inputMode="numeric"
        autoComplete="off"
        className={inputClass}
      />
      <label
        className="mt-4 block text-sm font-semibold"
        htmlFor="intake-format"
      >
        {t("books.add.formatLabel")}
      </label>
      <select
        id="intake-format"
        value={format}
        onChange={(event) => {
          setFormat(event.target.value as typeof format);
        }}
        className={inputClass}
      >
        <option value="Print">{t("books.formats.print")}</option>
        <option value="EBook">{t("books.formats.ebook")}</option>
        <option value="Audiobook">{t("books.formats.audiobook")}</option>
      </select>
      <div className="mt-4 grid gap-3 sm:grid-cols-2">
        <label
          className="text-sm font-semibold"
          htmlFor="intake-edition-number"
        >
          {t("books.add.editionNumberLabel")}
          <input
            id="intake-edition-number"
            value={editionNumber}
            onChange={(event) => {
              setEditionNumber(event.target.value);
              setValidationError(false);
            }}
            type="number"
            min={1}
            max={1_000_000}
            className={inputClass}
          />
        </label>
        <label
          className="text-sm font-semibold"
          htmlFor="intake-edition-statement"
        >
          {t("books.add.editionStatementLabel")}
          <input
            id="intake-edition-statement"
            value={editionStatement}
            onChange={(event) => {
              setEditionStatement(event.target.value);
              setValidationError(false);
            }}
            autoComplete="off"
            className={inputClass}
          />
        </label>
      </div>
      {validationError ? (
        <p role="alert" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.manual.validation")}
        </p>
      ) : null}
      <button
        type="submit"
        disabled={disabled || pending}
        className="mt-5 inline-flex min-h-11 w-full items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast disabled:opacity-70"
      >
        {t("intake.manual.queue")}
      </button>
    </form>
  );
}

function parseEditionNumber(value: string): number | null | undefined {
  const canonical = value.trim();
  if (canonical.length === 0) return null;
  if (!/^\d+$/u.test(canonical)) return undefined;
  const parsed = Number(canonical);
  return Number.isSafeInteger(parsed) && parsed > 0 && parsed <= 1_000_000
    ? parsed
    : undefined;
}
