import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { submitIntakeDraft } from "../batchIntake";
import {
  canonicalFormat,
  createReviewedDraft,
  isDraftMetadataEdited,
  isDraftReviewEdited,
  mediumOptions,
  type IntakeReviewFields,
} from "../intakeDrafts";
import { LocationPicker } from "./LocationPicker";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";
import { ContributorAutocomplete } from "./ContributorAutocomplete";

const inputClass = "input mt-1.5";

export function DraftReviewCard({
  client,
  disabled = false,
  draft,
  locations,
  onAdded,
  onRemove,
  onSave,
  onDirtyChange,
}: Readonly<{
  client: LegivumApiClient;
  disabled?: boolean;
  draft: IntakeDraftV1;
  locations: LibraryLocationsState;
  onAdded: (draft: IntakeDraftV1, catalogEntryId: string) => Promise<void>;
  onRemove: (draft: IntakeDraftV1) => Promise<void>;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
  onDirtyChange: (draftId: string, dirty: boolean) => void;
}>) {
  const { t } = useTranslation();
  const [fields, setFields] = useState<IntakeReviewFields>(() =>
    fieldsFrom(draft),
  );
  const [pending, setPending] = useState(false);
  const [validationError, setValidationError] = useState(false);
  const [submitError, setSubmitError] = useState(false);
  const dirty = isDraftReviewEdited(draft, fields);

  useEffect(() => {
    onDirtyChange(draft.id, dirty);
    return () => {
      onDirtyChange(draft.id, false);
    };
  }, [dirty, draft.id, onDirtyChange]);

  const update = <K extends keyof IntakeReviewFields>(
    key: K,
    value: IntakeReviewFields[K],
  ) => {
    setFields((current) => ({ ...current, [key]: value }));
    setValidationError(false);
    setSubmitError(false);
  };

  const reviewed = () => createReviewedDraft(draft, fields);
  const save = async () => {
    const next = reviewed();
    if (next === null) {
      setValidationError(true);
      return null;
    }
    return (await onSave(next)) ? next : null;
  };
  const submit = async () => {
    const next = await save();
    if (next === null) return;
    setPending(true);
    const submitted = await submitIntakeDraft(client, next);
    if (submitted.catalogEntryId !== null)
      await onAdded(submitted.draft, submitted.catalogEntryId);
    await onSave(submitted.draft);
    setSubmitError(submitted.catalogEntryId === null);
    setPending(false);
  };

  const options = mediumOptions(fields.format);
  return (
    <article aria-label={draft.book.title} className="panel">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="marker marker--brand self-start">
          {t(
            draft.source === "Manual"
              ? "intake.queue.manual"
              : "intake.queue.shared",
          )}
        </span>
        <span className="marker">
          {t(
            draft.status === "Added"
              ? "intake.queue.added"
              : "intake.queue.ready",
          )}
        </span>
      </div>
      <label
        className="mt-4 block text-sm font-semibold"
        htmlFor={`draft-title-${draft.id}`}
      >
        {t("books.add.titleLabel")}
      </label>
      <input
        id={`draft-title-${draft.id}`}
        value={fields.title}
        disabled={disabled || draft.status === "Added"}
        onChange={(event) => {
          update("title", event.target.value);
        }}
        className={inputClass}
      />
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`draft-subtitle-${draft.id}`}
      >
        {t("books.add.subtitleLabel")}
      </label>
      <input
        id={`draft-subtitle-${draft.id}`}
        value={fields.subtitle}
        disabled={disabled || draft.status === "Added"}
        onChange={(event) => {
          update("subtitle", event.target.value);
        }}
        className={inputClass}
      />
      <div className="mt-3">
        <ContributorAutocomplete
          client={client}
          id={`draft-authors-${draft.id}`}
          value={fields.authors}
          disabled={disabled || draft.status === "Added"}
          kind="authors"
          label={t("books.add.authorsLabel")}
          onChange={(value) => {
            update("authors", value);
          }}
        />
      </div>
      <div className="mt-3">
        <ContributorAutocomplete
          client={client}
          id={`draft-translators-${draft.id}`}
          value={fields.translators}
          disabled={disabled || draft.status === "Added"}
          kind="translators"
          label={t("books.add.translatorsLabel")}
          onChange={(value) => {
            update("translators", value);
          }}
        />
      </div>
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`draft-isbn-${draft.id}`}
      >
        {t("books.add.isbnLabel")}
      </label>
      <input
        id={`draft-isbn-${draft.id}`}
        value={fields.isbn}
        disabled={disabled || draft.status === "Added"}
        onChange={(event) => {
          update("isbn", event.target.value);
        }}
        inputMode="numeric"
        className={inputClass}
      />
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <label className="field__label grid gap-1.5">
          {t("books.add.formatLabel")}
          <select
            value={fields.format}
            disabled={disabled || draft.status === "Added"}
            onChange={(event) => {
              const format = event.target.value as IntakeReviewFields["format"];
              update("format", format);
              update("copyMedium", mediumOptions(format)[0]);
            }}
            className={inputClass}
          >
            <option value="Print">{t("books.formats.print")}</option>
            <option value="EBook">{t("books.formats.ebook")}</option>
            <option value="Audiobook">{t("books.formats.audiobook")}</option>
          </select>
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.mediumLabel")}
          <select
            value={fields.copyMedium}
            disabled={
              disabled || draft.status === "Added" || options.length === 1
            }
            onChange={(event) => {
              update(
                "copyMedium",
                event.target.value as IntakeReviewFields["copyMedium"],
              );
            }}
            className={inputClass}
          >
            {options.map((value) => (
              <option key={value} value={value}>
                {t(
                  value === "Digital"
                    ? "books.media.digital"
                    : "books.media.physical",
                )}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="mt-3">
        <LocationPicker
          idPrefix={`draft-${draft.id}`}
          label={t("copy.location")}
          value={fields.locationId ?? ""}
          disabled={draft.status === "Added"}
          digital={fields.copyMedium === "Digital"}
          locations={locations}
          onChange={(value) => {
            update("locationId", value === "" ? null : value);
          }}
        />
        {fields.copyMedium === "Digital" && draft.book.locationId !== null ? (
          <p role="status" className="mt-2 text-xs leading-5 text-ink">
            {t("intake.location.willClear")}
          </p>
        ) : null}
      </div>
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <ContributorAutocomplete
          client={client}
          id={`draft-publisher-${draft.id}`}
          value={fields.publisher}
          disabled={disabled || draft.status === "Added"}
          kind="publishers"
          label={t("books.add.publisherLabel")}
          onChange={(value) => {
            update("publisher", value);
          }}
        />
        <label className="field__label grid gap-1.5">
          {t("books.add.placeLabel")}
          <input
            value={fields.publicationPlace}
            disabled={disabled || draft.status === "Added"}
            onChange={(event) => {
              update("publicationPlace", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.yearLabel")}
          <input
            value={fields.publicationYear}
            disabled={disabled || draft.status === "Added"}
            inputMode="numeric"
            onChange={(event) => {
              update("publicationYear", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.pagesLabel")}
          <input
            value={fields.pageCount}
            disabled={disabled || draft.status === "Added"}
            inputMode="numeric"
            onChange={(event) => {
              update("pageCount", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.editionNumberLabel")}
          <input
            value={fields.editionNumber}
            disabled={disabled || draft.status === "Added"}
            inputMode="numeric"
            onChange={(event) => {
              update("editionNumber", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.editionStatementLabel")}
          <input
            value={fields.editionStatement}
            disabled={disabled || draft.status === "Added"}
            onChange={(event) => {
              update("editionStatement", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.titleLanguageLabel")}
          <input
            value={fields.titleLanguage}
            disabled={disabled || draft.status === "Added"}
            onChange={(event) => {
              update("titleLanguage", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.editionLanguageLabel")}
          <input
            value={fields.editionLanguage}
            disabled={disabled || draft.status === "Added"}
            onChange={(event) => {
              update("editionLanguage", event.target.value);
            }}
            className={inputClass}
          />
        </label>
      </div>
      <label className="mt-4 flex min-h-11 items-center gap-3 text-sm font-semibold">
        <input
          type="checkbox"
          checked={fields.hideFromPublic}
          disabled={disabled || draft.status === "Added"}
          onChange={(event) => {
            update("hideFromPublic", event.target.checked);
          }}
          className="size-4 accent-brand"
        />
        {t("intake.queue.private")}
      </label>
      {draft.source === "SharedCatalog" &&
      isDraftMetadataEdited(draft, fields) ? (
        <p className="mt-2 text-xs leading-5 text-muted">
          {t("intake.queue.editedShared")}
        </p>
      ) : null}
      {validationError ? (
        <p role="alert" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.manual.validation")}
        </p>
      ) : null}
      {submitError ? (
        <p role="status" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.queue.submitError")}
        </p>
      ) : null}
      <div className="mt-5 flex flex-wrap gap-3">
        {draft.status === "Ready" ? (
          <>
            <button
              type="button"
              disabled={disabled || pending}
              onClick={() => {
                void save();
              }}
              className="btn btn--secondary"
            >
              {t("intake.queue.save")}
            </button>
            <button
              type="button"
              disabled={disabled || pending}
              onClick={() => {
                void submit();
              }}
              className="btn btn--primary"
            >
              {pending ? t("intake.queue.adding") : t("intake.queue.add")}
            </button>
          </>
        ) : null}
        <button
          type="button"
          disabled={disabled || pending}
          onClick={() => {
            void onRemove(draft);
          }}
          className="btn btn--ghost btn--sm"
        >
          {t("intake.queue.remove")}
        </button>
      </div>
    </article>
  );
}

function fieldsFrom(draft: IntakeDraftV1): IntakeReviewFields {
  return {
    title: draft.book.title,
    subtitle: draft.book.subtitle ?? "",
    titleLanguage: draft.book.titleLanguage ?? "",
    editionLanguage: draft.book.editionLanguage ?? "",
    publisher: draft.book.publisher ?? "",
    publicationPlace: draft.book.publicationPlace ?? "",
    publicationYear: draft.book.publicationYear?.toString() ?? "",
    editionNumber: draft.book.editionNumber?.toString() ?? "",
    editionStatement: draft.book.editionStatement ?? "",
    pageCount: draft.book.pageCount?.toString() ?? "",
    authors: draft.book.authors.join(", "),
    translators: (draft.book.translators ?? []).join(", "),
    isbn: draft.book.isbn ?? "",
    format: canonicalFormat(draft.book.format),
    copyMedium: draft.book.copyMedium,
    hideFromPublic: draft.book.hideFromPublic,
    locationId: draft.book.locationId,
  };
}
