import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  getLibraryBookMetadata,
  updateLibraryBookMetadata,
  type BookMetadata,
  type UpdateBookMetadataRequest,
} from "../api/libraryApi";
import {
  contributorsAreValid,
  optionalLanguage,
  optionalText,
  optionalTextWithin,
  parseBoundedInteger,
  splitContributors,
} from "./bookMetadataValidation";
import { heightText, parseHeight } from "../bookSize";

type EditorState = "loading" | "ready" | "unavailable" | "error";

interface Fields {
  title: string;
  titleLanguage: string;
  originalTitle: string;
  originalTitleLanguage: string;
  subtitle: string;
  editionLanguage: string;
  publisher: string;
  publicationPlace: string;
  publicationYear: string;
  editionNumber: string;
  editionStatement: string;
  isbn: string;
  pageCount: string;
  durationSeconds: string;
  seriesTitle: string;
  seriesNumber: string;
  height: string;
  authors: string;
  translators: string;
}

const inputClass = "input mt-1.5";

export function BookMetadataEditor({
  client,
  libraryId,
  catalogEntryId,
  onClose,
  onUpdated,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  onClose: () => void;
  onUpdated: () => Promise<boolean>;
}>) {
  const { t } = useTranslation();
  const [state, setState] = useState<EditorState>("loading");
  const [metadata, setMetadata] = useState<BookMetadata | null>(null);
  const [fields, setFields] = useState<Fields | null>(null);
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [validation, setValidation] = useState<string | null>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  const titleInput = useRef<HTMLInputElement>(null);
  const saving = useRef(false);

  useEffect(() => {
    const element = dialog.current;
    const returnFocus =
      document.activeElement instanceof HTMLElement
        ? document.activeElement
        : null;
    if (element !== null && !element.open) element.showModal();
    return () => {
      if (element?.open) element.close();
      if (returnFocus?.isConnected) returnFocus.focus();
    };
  }, []);

  useEffect(() => {
    let active = true;
    const load = async () => {
      const outcome = await getLibraryBookMetadata(
        client,
        libraryId,
        catalogEntryId,
      );
      if (!active) return;
      if (outcome.kind === "ok") {
        setMetadata(outcome.metadata);
        setFields(toFields(outcome.metadata));
        setState("ready");
      } else {
        setState(
          outcome.kind === "forbidden" || outcome.kind === "not-found"
            ? "unavailable"
            : "error",
        );
      }
    };
    queueMicrotask(() => {
      void load();
    });
    return () => {
      active = false;
    };
  }, [catalogEntryId, client, libraryId]);

  const change = (key: keyof Fields, value: string) => {
    setFields((current) =>
      current === null ? null : { ...current, [key]: value },
    );
    setValidation(null);
    setMessage(null);
  };

  const save = async () => {
    if (saving.current || metadata === null || fields === null) return;
    const request = createUpdateRequest(metadata, fields);
    if (request === null) {
      setValidation(t("books.edit.validation"));
      queueMicrotask(() => titleInput.current?.focus());
      return;
    }

    saving.current = true;
    setPending(true);
    setValidation(null);
    setMessage(null);
    try {
      const outcome = await updateLibraryBookMetadata(
        client,
        libraryId,
        catalogEntryId,
        request,
      );
      if (outcome.kind === "ok") {
        setMetadata(outcome.metadata);
        setFields(toFields(outcome.metadata));
        const refreshed = await onUpdated();
        setMessage(
          refreshed ? t("books.edit.success") : t("books.edit.refreshError"),
        );
      } else if (outcome.kind !== "unauthorized") {
        setMessage(
          outcome.kind === "invalid"
            ? t("books.edit.validation")
            : outcome.kind === "forbidden"
              ? t("books.edit.forbidden")
              : outcome.kind === "not-found"
                ? t("books.edit.notFound")
                : outcome.kind === "conflict"
                  ? t("books.edit.conflict")
                  : t("books.edit.error"),
        );
      }
    } finally {
      saving.current = false;
      setPending(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      aria-labelledby="book-metadata-editor-title"
      onCancel={(event) => {
        event.preventDefault();
        if (!pending) onClose();
      }}
      className="screen-edges fixed inset-0 m-0 h-full max-h-none w-full max-w-none overflow-y-auto bg-transparent backdrop:bg-ink/35 sm:[--screen-edge:2rem]"
    >
      <section className="panel mx-auto">
        <div className="flex items-start justify-between gap-4 border-b border-line pb-5">
          <div>
            <p className="text-sm font-semibold text-brand">
              {t("books.edit.eyebrow")}
            </p>
            <h2
              id="book-metadata-editor-title"
              className="mt-1 font-display text-3xl font-semibold text-ink"
            >
              {t("books.edit.title")}
            </h2>
          </div>
          <button
            type="button"
            autoFocus
            disabled={pending}
            onClick={onClose}
            className="btn btn--secondary shrink-0"
          >
            {t("books.edit.close")}
          </button>
        </div>

        {state === "loading" ? (
          <p role="status" className="py-8 text-muted">
            {t("books.edit.loading")}
          </p>
        ) : state === "unavailable" ? (
          <p role="alert" className="py-8 text-muted">
            {t("books.edit.notFound")}
          </p>
        ) : state === "error" || metadata === null || fields === null ? (
          <p role="alert" className="py-8 text-muted">
            {t("books.edit.error")}
          </p>
        ) : (
          <form
            noValidate
            className="mt-6"
            onSubmit={(event) => {
              event.preventDefault();
              void save();
            }}
          >
            <fieldset disabled={pending} className="contents">
              <label
                className="block text-sm font-semibold"
                htmlFor="edit-book-title"
              >
                {t("books.add.titleLabel")}
                <input
                  ref={titleInput}
                  id="edit-book-title"
                  value={fields.title}
                  onChange={(event) => {
                    change("title", event.target.value);
                  }}
                  required
                  autoComplete="off"
                  className={inputClass}
                />
              </label>
              <div className="mt-4 grid gap-4 sm:grid-cols-2">
                <EditorInput
                  id="edit-book-authors"
                  label={t("books.add.authorsLabel")}
                  value={fields.authors}
                  onChange={(value) => {
                    change("authors", value);
                  }}
                />
                <EditorInput
                  id="edit-book-translators"
                  label={t("books.add.translatorsLabel")}
                  value={fields.translators}
                  onChange={(value) => {
                    change("translators", value);
                  }}
                />
                <EditorInput
                  id="edit-book-isbn"
                  label={t("books.add.isbnLabel")}
                  value={fields.isbn}
                  onChange={(value) => {
                    change("isbn", value);
                  }}
                />
                <EditorInput
                  id="edit-book-year"
                  label={t("books.add.yearLabel")}
                  value={fields.publicationYear}
                  onChange={(value) => {
                    change("publicationYear", value);
                  }}
                  type="number"
                />
                <EditorInput
                  id="edit-book-pages"
                  label={t("books.add.pagesLabel")}
                  value={fields.pageCount}
                  onChange={(value) => {
                    change("pageCount", value);
                  }}
                  type="number"
                />
                <label className="text-sm font-semibold">
                  {t("books.add.formatLabel")}
                  <span className="mt-2 flex min-h-11 items-center rounded-xl border border-line bg-brand-soft/30 px-3 text-ink">
                    {t(formatTranslationKey(metadata.format))}
                  </span>
                </label>
              </div>
              <details className="panel mt-5">
                <summary className="min-h-11 cursor-pointer content-center rounded-md text-sm font-semibold text-brand">
                  {t("books.add.moreDetails")}
                </summary>
                <div className="mt-4 grid gap-4 sm:grid-cols-2">
                  <EditorInput
                    id="edit-book-title-language"
                    label={t("books.add.titleLanguageLabel")}
                    value={fields.titleLanguage}
                    onChange={(value) => {
                      change("titleLanguage", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-subtitle"
                    label={t("books.add.subtitleLabel")}
                    value={fields.subtitle}
                    onChange={(value) => {
                      change("subtitle", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-original-title"
                    label={t("books.add.originalTitleLabel")}
                    value={fields.originalTitle}
                    onChange={(value) => {
                      change("originalTitle", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-original-title-language"
                    label={t("books.add.originalTitleLanguageLabel")}
                    value={fields.originalTitleLanguage}
                    onChange={(value) => {
                      change("originalTitleLanguage", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-edition-language"
                    label={t("books.add.editionLanguageLabel")}
                    value={fields.editionLanguage}
                    onChange={(value) => {
                      change("editionLanguage", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-publisher"
                    label={t("books.add.publisherLabel")}
                    value={fields.publisher}
                    onChange={(value) => {
                      change("publisher", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-place"
                    label={t("books.add.placeLabel")}
                    value={fields.publicationPlace}
                    onChange={(value) => {
                      change("publicationPlace", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-edition-number"
                    label={t("books.add.editionNumberLabel")}
                    value={fields.editionNumber}
                    onChange={(value) => {
                      change("editionNumber", value);
                    }}
                    type="number"
                  />
                  <EditorInput
                    id="edit-book-edition-statement"
                    label={t("books.add.editionStatementLabel")}
                    value={fields.editionStatement}
                    onChange={(value) => {
                      change("editionStatement", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-series"
                    label={t("books.add.seriesLabel")}
                    value={fields.seriesTitle}
                    onChange={(value) => {
                      change("seriesTitle", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-series-number"
                    label={t("books.add.seriesNumberLabel")}
                    value={fields.seriesNumber}
                    onChange={(value) => {
                      change("seriesNumber", value);
                    }}
                  />
                  <EditorInput
                    id="edit-book-height"
                    label={t("books.add.heightLabel")}
                    value={fields.height}
                    onChange={(value) => {
                      change("height", value);
                    }}
                  />
                  {metadata.format === "Audiobook" ? (
                    <EditorInput
                      id="edit-book-duration"
                      label={t("books.add.durationLabel")}
                      value={fields.durationSeconds}
                      onChange={(value) => {
                        change("durationSeconds", value);
                      }}
                      type="number"
                    />
                  ) : null}
                </div>
              </details>
              {validation === null ? null : (
                <p role="alert" className="mt-4 text-sm font-semibold text-ink">
                  {validation}
                </p>
              )}
              {message === null ? null : (
                <p role="status" className="mt-4 text-sm leading-6 text-muted">
                  {message}
                </p>
              )}
              <button
                type="submit"
                disabled={pending}
                aria-busy={pending}
                className="btn btn--primary btn--block mt-6"
              >
                {pending ? t("books.edit.saving") : t("books.edit.save")}
              </button>
            </fieldset>
          </form>
        )}
      </section>
    </dialog>
  );
}

function formatTranslationKey(
  format: BookMetadata["format"],
): "books.formats.print" | "books.formats.ebook" | "books.formats.audiobook" {
  if (format === "EBook") return "books.formats.ebook";
  if (format === "Audiobook") return "books.formats.audiobook";
  return "books.formats.print";
}

function EditorInput({
  id,
  label,
  value,
  onChange,
  type = "text",
}: Readonly<{
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  type?: "text" | "number";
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
        {...(type === "number" ? { min: 1 } : {})}
        autoComplete="off"
        className={inputClass}
      />
    </label>
  );
}

function toFields(metadata: BookMetadata): Fields {
  return {
    title: metadata.title,
    titleLanguage: metadata.titleLanguage ?? "",
    originalTitle: metadata.originalTitle ?? "",
    originalTitleLanguage: metadata.originalTitleLanguage ?? "",
    subtitle: metadata.subtitle ?? "",
    editionLanguage: metadata.editionLanguage ?? "",
    publisher: metadata.publisher ?? "",
    publicationPlace: metadata.publicationPlace ?? "",
    publicationYear: stringValue(metadata.publicationYear),
    editionNumber: stringValue(metadata.editionNumber),
    editionStatement: metadata.editionStatement ?? "",
    isbn: metadata.isbn ?? "",
    pageCount: stringValue(metadata.pageCount),
    durationSeconds: stringValue(metadata.durationSeconds),
    seriesTitle: metadata.seriesTitle ?? "",
    seriesNumber: metadata.seriesNumber ?? "",
    height: heightText(metadata.heightMillimetres, "en"),
    authors: metadata.authors.join(", "),
    translators: metadata.translators.join(", "),
  };
}

function stringValue(value: number | string | null): string {
  return value === null ? "" : String(value);
}

function createUpdateRequest(
  metadata: BookMetadata,
  fields: Fields,
): UpdateBookMetadataRequest | null {
  const title = fields.title.trim();
  const authors = splitContributors(fields.authors);
  const translators = splitContributors(fields.translators);
  const titleLanguage = optionalLanguage(fields.titleLanguage);
  const originalTitle = optionalText(fields.originalTitle);
  const originalTitleLanguage = optionalLanguage(fields.originalTitleLanguage);
  const subtitle = optionalText(fields.subtitle);
  const editionLanguage = optionalLanguage(fields.editionLanguage);
  const publisher = optionalText(fields.publisher);
  const publicationPlace = optionalText(fields.publicationPlace);
  const editionStatement = optionalText(fields.editionStatement);
  const publicationYear = parseBoundedInteger(fields.publicationYear, 9_999);
  const editionNumber = parseBoundedInteger(fields.editionNumber, 1_000_000);
  const pageCount = parseBoundedInteger(fields.pageCount, 10_000_000);
  const durationSeconds = parseBoundedInteger(
    fields.durationSeconds,
    10_000_000,
  );
  const seriesTitle = optionalText(fields.seriesTitle);
  const seriesNumber = optionalText(fields.seriesNumber);
  const heightMillimetres = parseHeight(fields.height);
  const isbn = fields.isbn.trim();
  if (
    title.length === 0 ||
    Array.from(title).length > 500 ||
    /[\r\n\0]/u.test(title) ||
    !contributorsAreValid(authors) ||
    !contributorsAreValid(translators) ||
    titleLanguage === undefined ||
    originalTitle === undefined ||
    originalTitleLanguage === undefined ||
    subtitle === undefined ||
    editionLanguage === undefined ||
    publisher === undefined ||
    publicationPlace === undefined ||
    editionStatement === undefined ||
    publicationYear === undefined ||
    editionNumber === undefined ||
    pageCount === undefined ||
    durationSeconds === undefined ||
    seriesTitle === undefined ||
    seriesNumber === undefined ||
    heightMillimetres === undefined ||
    (seriesTitle === null && seriesNumber !== null) ||
    !optionalTextWithin(seriesTitle, 300) ||
    !optionalTextWithin(seriesNumber, 40) ||
    (originalTitle === null && originalTitleLanguage !== null) ||
    (metadata.format !== "Audiobook" && durationSeconds !== null) ||
    !optionalTextWithin(originalTitle, 500) ||
    !optionalTextWithin(subtitle, 500) ||
    !optionalTextWithin(publisher, 300) ||
    !optionalTextWithin(publicationPlace, 200) ||
    !optionalTextWithin(editionStatement, 120) ||
    /[\r\n\0]/u.test(isbn)
  ) {
    return null;
  }
  return {
    expectedRevision: metadata.revision,
    title,
    titleLanguage,
    originalTitle,
    originalTitleLanguage,
    subtitle,
    editionLanguage,
    publisher,
    publicationPlace,
    publicationYear,
    editionNumber,
    editionStatement,
    isbn: isbn || null,
    pageCount,
    durationSeconds: metadata.format === "Audiobook" ? durationSeconds : null,
    seriesTitle,
    seriesNumber,
    heightMillimetres,
    authors: authors.length === 0 ? null : authors,
    translators: translators.length === 0 ? null : translators,
  };
}
