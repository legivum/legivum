import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { addLibraryBook, reuseSharedBook } from "../../libraries";
import {
  canonicalFormat,
  createReviewedDraft,
  isDraftMetadataEdited,
  mediumOptions,
  toAddRequest,
  type IntakeReviewFields,
} from "../intakeDrafts";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function DraftReviewCard({
  client,
  draft,
  onRemove,
  onSave,
}: Readonly<{
  client: LegivumApiClient;
  draft: IntakeDraftV1;
  onRemove: (draft: IntakeDraftV1) => Promise<void>;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
}>) {
  const { t } = useTranslation();
  const [fields, setFields] = useState<IntakeReviewFields>(() =>
    fieldsFrom(draft),
  );
  const [pending, setPending] = useState(false);
  const [validationError, setValidationError] = useState(false);
  const [submitError, setSubmitError] = useState(false);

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
    const outcome =
      next.source === "Manual"
        ? await addLibraryBook(
            client,
            next.libraryId,
            next.idempotencyKey,
            toAddRequest(next.book),
          )
        : await reuseSharedBook(client, next.libraryId, next.idempotencyKey, {
            sharedEditionId: next.book.sharedEditionId,
            copyMedium: next.book.copyMedium,
            hideFromPublic: next.book.hideFromPublic,
          });
    const succeeded = outcome.kind === "created";
    await onSave({
      ...next,
      status: succeeded ? "Added" : "Ready",
      failureKind: succeeded ? null : outcome.kind,
      updatedAt: Date.now(),
    });
    setSubmitError(!succeeded);
    setPending(false);
  };

  const options = mediumOptions(fields.format);
  return (
    <article
      aria-label={draft.book.title}
      className="rounded-2xl border border-line bg-paper p-5 shadow-sm"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-xs font-bold uppercase tracking-eyebrow text-brand">
          {t(
            draft.source === "Manual"
              ? "intake.queue.manual"
              : "intake.queue.shared",
          )}
        </span>
        <span className="rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-ink">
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
        disabled={draft.status === "Added"}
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
        disabled={draft.status === "Added"}
        onChange={(event) => {
          update("subtitle", event.target.value);
        }}
        className={inputClass}
      />
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`draft-authors-${draft.id}`}
      >
        {t("books.add.authorsLabel")}
      </label>
      <input
        id={`draft-authors-${draft.id}`}
        value={fields.authors}
        disabled={draft.status === "Added"}
        onChange={(event) => {
          update("authors", event.target.value);
        }}
        className={inputClass}
      />
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`draft-translators-${draft.id}`}
      >
        {t("books.add.translatorsLabel")}
      </label>
      <input
        id={`draft-translators-${draft.id}`}
        value={fields.translators}
        disabled={draft.status === "Added"}
        onChange={(event) => {
          update("translators", event.target.value);
        }}
        className={inputClass}
      />
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`draft-isbn-${draft.id}`}
      >
        {t("books.add.isbnLabel")}
      </label>
      <input
        id={`draft-isbn-${draft.id}`}
        value={fields.isbn}
        disabled={draft.status === "Added"}
        onChange={(event) => {
          update("isbn", event.target.value);
        }}
        inputMode="numeric"
        className={inputClass}
      />
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <label className="text-sm font-semibold">
          {t("books.add.formatLabel")}
          <select
            value={fields.format}
            disabled={draft.status === "Added"}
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
        <label className="text-sm font-semibold">
          {t("books.add.mediumLabel")}
          <select
            value={fields.copyMedium}
            disabled={draft.status === "Added" || options.length === 1}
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
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <label className="text-sm font-semibold">
          {t("books.add.publisherLabel")}
          <input
            value={fields.publisher}
            disabled={draft.status === "Added"}
            onChange={(event) => {
              update("publisher", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold">
          {t("books.add.yearLabel")}
          <input
            value={fields.publicationYear}
            disabled={draft.status === "Added"}
            inputMode="numeric"
            onChange={(event) => {
              update("publicationYear", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold">
          {t("books.add.pagesLabel")}
          <input
            value={fields.pageCount}
            disabled={draft.status === "Added"}
            inputMode="numeric"
            onChange={(event) => {
              update("pageCount", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold">
          {t("books.add.titleLanguageLabel")}
          <input
            value={fields.titleLanguage}
            disabled={draft.status === "Added"}
            onChange={(event) => {
              update("titleLanguage", event.target.value);
            }}
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold">
          {t("books.add.editionLanguageLabel")}
          <input
            value={fields.editionLanguage}
            disabled={draft.status === "Added"}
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
          disabled={draft.status === "Added"}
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
              disabled={pending}
              onClick={() => {
                void save();
              }}
              className="min-h-11 rounded-full border border-line bg-canvas px-5 text-sm font-semibold text-ink disabled:opacity-70"
            >
              {t("intake.queue.save")}
            </button>
            <button
              type="button"
              disabled={pending}
              onClick={() => {
                void submit();
              }}
              className="min-h-11 rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast disabled:opacity-70"
            >
              {pending ? t("intake.queue.adding") : t("intake.queue.add")}
            </button>
          </>
        ) : null}
        <button
          type="button"
          disabled={pending}
          onClick={() => {
            void onRemove(draft);
          }}
          className="min-h-11 rounded-full px-3 text-sm font-semibold text-muted underline-offset-4 hover:underline disabled:opacity-70"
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
    publicationYear: draft.book.publicationYear?.toString() ?? "",
    pageCount: draft.book.pageCount?.toString() ?? "",
    authors: draft.book.authors.join(", "),
    translators: (draft.book.translators ?? []).join(", "),
    isbn: draft.book.isbn ?? "",
    format: canonicalFormat(draft.book.format),
    copyMedium: draft.book.copyMedium,
    hideFromPublic: draft.book.hideFromPublic,
  };
}
