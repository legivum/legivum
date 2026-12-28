import { useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { addLibraryBook, type AddBookRequest } from "../api/libraryApi";
import { parseHeight } from "../bookSize";
import {
  contributorsAreValid,
  optionalLanguage,
  optionalText,
  optionalTextWithin,
  parseBoundedInteger,
  splitContributors,
} from "./bookMetadataValidation";
import { copyDetailValues, noCopyDetails } from "../copyDetails";
import { CopyFields } from "./CopyFields";
import { createRandomId } from "../../../shared/platform/randomId";

type RetryableCreate = Readonly<{ fingerprint: string; key: string }>;
type Format = "Print" | "EBook" | "Audiobook";

// Adds one book with its first copy. The form stays open after a success so
// several books can be entered in a row.
export function ManualBookForm({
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
  const [copy, setCopy] = useState(noCopyDetails);
  const [editionLanguage, setEditionLanguage] = useState("");
  const [publisher, setPublisher] = useState("");
  const [place, setPlace] = useState("");
  const [editionNumber, setEditionNumber] = useState("");
  const [editionStatement, setEditionStatement] = useState("");
  const [seriesTitle, setSeriesTitle] = useState("");
  const [seriesNumber, setSeriesNumber] = useState("");
  const [height, setHeight] = useState("");
  const [durationSeconds, setDurationSeconds] = useState("");
  const [authors, setAuthors] = useState("");
  const [translators, setTranslators] = useState("");
  const [isbn, setIsbn] = useState("");
  const [publicationYear, setPublicationYear] = useState("");
  const [pageCount, setPageCount] = useState("");
  const [format, setFormat] = useState<Format>("Print");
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
    const canonicalPlace = optionalText(place);
    const canonicalEditionStatement = optionalText(editionStatement);
    const canonicalSeries = optionalText(seriesTitle);
    const canonicalSeriesNumber = optionalText(seriesNumber);
    const heightMillimetres = parseHeight(height);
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
      canonicalPlace === undefined ||
      canonicalEditionStatement === undefined ||
      canonicalSeries === undefined ||
      canonicalSeriesNumber === undefined ||
      heightMillimetres === undefined ||
      (canonicalSeries === null && canonicalSeriesNumber !== null) ||
      !optionalTextWithin(canonicalSeries, 300) ||
      !optionalTextWithin(canonicalSeriesNumber, 40) ||
      (canonicalOriginalTitle === null &&
        canonicalOriginalTitleLanguage !== null) ||
      (format !== "Audiobook" && duration !== null) ||
      !optionalTextWithin(canonicalOriginalTitle, 500) ||
      !optionalTextWithin(canonicalSubtitle, 500) ||
      !optionalTextWithin(canonicalPublisher, 300) ||
      !optionalTextWithin(canonicalPlace, 200) ||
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
      publicationPlace: canonicalPlace,
      publicationYear: year,
      editionNumber: edition,
      editionStatement: canonicalEditionStatement,
      isbn: canonicalIsbn || null,
      pageCount: pages,
      durationSeconds: format === "Audiobook" ? duration : null,
      seriesTitle: canonicalSeries,
      seriesNumber: canonicalSeriesNumber,
      heightMillimetres,
      authors: canonicalAuthors.length === 0 ? null : canonicalAuthors,
      translators:
        canonicalTranslators.length === 0 ? null : canonicalTranslators,
      format,
      copyMedium: medium,
      hideFromPublic: false,
      ...copyDetailValues(copy, format),
    };
    const fingerprint = JSON.stringify(body);
    const key =
      retryable.current?.fingerprint === fingerprint
        ? retryable.current.key
        : createRandomId();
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
      setCopy(noCopyDetails);
      setEditionLanguage("");
      setPublisher("");
      setEditionNumber("");
      setEditionStatement("");
      setSeriesTitle("");
      setSeriesNumber("");
      setHeight("");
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
      titleInput.current?.focus();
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

  const clearDetailsError = () => {
    setDetailsError(null);
  };

  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
      className="fields"
    >
      <div className="field">
        <label className="field__label" htmlFor="book-title">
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
          aria-describedby={
            titleError === null ? undefined : "book-title-error"
          }
          className="input"
        />
        {titleError === null ? null : (
          <p id="book-title-error" role="alert" className="field__error">
            {titleError}
          </p>
        )}
      </div>

      <div className="fields fields--2">
        <TextInput
          id="book-authors"
          label={t("books.add.authorsLabel")}
          value={authors}
          onChange={(value) => {
            setAuthors(value);
            clearDetailsError();
          }}
        />
        <TextInput
          id="book-translators"
          label={t("books.add.translatorsLabel")}
          value={translators}
          onChange={(value) => {
            setTranslators(value);
            clearDetailsError();
          }}
        />
      </div>
      <p className="field__hint -mt-2">{t("books.add.contributorsHint")}</p>

      <div className="fields fields--2">
        <div className="field">
          <label className="field__label" htmlFor="book-format">
            {t("books.add.formatLabel")}
          </label>
          <select
            id="book-format"
            value={format}
            onChange={(event) => {
              const value = event.target.value as Format;
              setFormat(value);
              if (value === "Print") setMedium("Physical");
              if (value === "EBook") setMedium("Digital");
              if (value !== "Audiobook") setDurationSeconds("");
            }}
            className="input"
          >
            <option value="Print">{t("books.formats.print")}</option>
            <option value="EBook">{t("books.formats.ebook")}</option>
            <option value="Audiobook">{t("books.formats.audiobook")}</option>
          </select>
        </div>
        {format === "Audiobook" ? (
          <div className="field">
            <label className="field__label" htmlFor="book-medium">
              {t("books.add.mediumLabel")}
            </label>
            <select
              id="book-medium"
              value={medium}
              onChange={(event) => {
                setMedium(event.target.value as typeof medium);
              }}
              className="input"
            >
              <option value="Physical">{t("books.media.physical")}</option>
              <option value="Digital">{t("books.media.digital")}</option>
            </select>
          </div>
        ) : null}
        <TextInput
          id="book-isbn"
          label={t("books.add.isbnLabel")}
          value={isbn}
          inputMode="numeric"
          onChange={(value) => {
            setIsbn(value);
            clearDetailsError();
          }}
        />
        <TextInput
          id="book-year"
          label={t("books.add.yearLabel")}
          value={publicationYear}
          type="number"
          min={1}
          max={9999}
          onChange={(value) => {
            setPublicationYear(value);
            clearDetailsError();
          }}
        />
        <TextInput
          id="book-pages"
          label={t("books.add.pagesLabel")}
          value={pageCount}
          type="number"
          min={1}
          max={10_000_000}
          onChange={(value) => {
            setPageCount(value);
            clearDetailsError();
          }}
        />
      </div>

      <details className="disclosure">
        <summary>{t("books.add.moreDetails")}</summary>
        <p className="field__hint mb-4">
          {t("books.add.moreDetailsDescription")}
        </p>
        <div className="fields fields--2">
          <TextInput
            id="book-subtitle"
            label={t("books.add.subtitleLabel")}
            value={subtitle}
            onChange={setSubtitle}
          />
          <TextInput
            id="book-title-language"
            label={t("books.add.titleLanguageLabel")}
            value={titleLanguage}
            onChange={setTitleLanguage}
          />
          <TextInput
            id="book-original-title"
            label={t("books.add.originalTitleLabel")}
            value={originalTitle}
            onChange={setOriginalTitle}
          />
          <TextInput
            id="book-original-title-language"
            label={t("books.add.originalTitleLanguageLabel")}
            value={originalTitleLanguage}
            onChange={setOriginalTitleLanguage}
          />
          <TextInput
            id="book-publisher"
            label={t("books.add.publisherLabel")}
            value={publisher}
            onChange={setPublisher}
          />
          <TextInput
            id="book-place"
            label={t("books.add.placeLabel")}
            value={place}
            onChange={setPlace}
          />
          <TextInput
            id="book-edition-language"
            label={t("books.add.editionLanguageLabel")}
            value={editionLanguage}
            onChange={setEditionLanguage}
          />
          <TextInput
            id="book-edition-number"
            label={t("books.add.editionNumberLabel")}
            value={editionNumber}
            onChange={setEditionNumber}
            type="number"
            min={1}
            max={1_000_000}
          />
          <TextInput
            id="book-edition-statement"
            label={t("books.add.editionStatementLabel")}
            value={editionStatement}
            onChange={setEditionStatement}
          />
          <TextInput
            id="book-series"
            label={t("books.add.seriesLabel")}
            value={seriesTitle}
            onChange={setSeriesTitle}
          />
          <TextInput
            id="book-series-number"
            label={t("books.add.seriesNumberLabel")}
            value={seriesNumber}
            onChange={setSeriesNumber}
          />
          <TextInput
            id="book-height"
            label={t("books.add.heightLabel")}
            value={height}
            onChange={setHeight}
          />
          {format === "Audiobook" ? (
            <TextInput
              id="book-duration"
              label={t("books.add.durationLabel")}
              value={durationSeconds}
              onChange={setDurationSeconds}
              type="number"
              min={1}
              max={10_000_000}
            />
          ) : null}
        </div>
        <h3 className="t-h3 mt-6 mb-3">{t("copy.addDetails")}</h3>
        <div className="stack">
          <CopyFields
            idPrefix="book-copy"
            fields={copy}
            format={format}
            onChange={(change) => {
              setCopy((current) => ({ ...current, ...change }));
            }}
          />
        </div>
      </details>

      {detailsError === null ? null : (
        <p role="alert" className="field__error">
          {detailsError}
        </p>
      )}

      <div className="row justify-between">
        {message === null ? (
          <span />
        ) : (
          <p role="status" className="status-text">
            {message}
          </p>
        )}
        <button
          type="submit"
          disabled={pending}
          aria-busy={pending}
          className="btn btn--primary"
        >
          {pending ? t("books.add.submitting") : t("books.add.submit")}
        </button>
      </div>
    </form>
  );
}

function TextInput({
  id,
  label,
  value,
  onChange,
  type = "text",
  inputMode,
  min,
  max,
}: Readonly<{
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  type?: "text" | "number";
  inputMode?: "numeric";
  min?: number;
  max?: number;
}>) {
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        type={type}
        {...(inputMode === undefined ? {} : { inputMode })}
        {...(min === undefined ? {} : { min })}
        {...(max === undefined ? {} : { max })}
        autoComplete="off"
        className="input"
      />
    </div>
  );
}
