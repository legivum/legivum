import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { IntakeSessionDefaults } from "../candidateToDraft";
import {
  extractBookMetadata,
  type OcrBookSuggestions,
  type OcrTextPage,
} from "../ocr/bookMetadataExtraction";
import {
  createOcrDraft,
  fieldsFromOcrSuggestions,
  type OcrDraftFields,
} from "../ocr/ocrDraft";
import {
  recognizeBookPhotos,
  type PhotoOcrEngine,
  type PhotoOcrProgress,
} from "../ocr/photoOcrEngine";
import {
  MAX_OCR_PHOTOS,
  selectOcrPhotos,
  type PhotoSelectionFailure,
} from "../ocr/photoSelection";
import {
  PHOTO_ROLES,
  defaultPhotoRoleForIndex,
  type PhotoRole,
} from "../ocr/photoRoles";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

type SelectedPhoto = Readonly<{
  id: string;
  file: File;
  url: string;
  role: PhotoRole;
}>;

type ResultState = Readonly<{
  pages: readonly OcrTextPage[];
  suggestions: OcrBookSuggestions;
}>;

export function PhotoOcrDraftForm({
  defaults,
  disabled,
  libraryId,
  onSave,
  recognize = recognizeBookPhotos,
  seed,
}: Readonly<{
  defaults: IntakeSessionDefaults;
  disabled: boolean;
  libraryId: string;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
  recognize?: PhotoOcrEngine;
  seed?: Readonly<{ isbn: string; requestId: number }>;
}>) {
  const { t } = useTranslation();
  const [photos, setPhotos] = useState<readonly SelectedPhoto[]>([]);
  const [selectionError, setSelectionError] =
    useState<PhotoSelectionFailure | null>(null);
  const [progress, setProgress] = useState<PhotoOcrProgress | null>(null);
  const [result, setResult] = useState<ResultState | null>(null);
  const [fields, setFields] = useState<OcrDraftFields | null>(null);
  const [status, setStatus] = useState<
    "idle" | "processing" | "failed" | "saving"
  >("idle");
  const [validationError, setValidationError] = useState(false);
  const abortRef = useRef<AbortController | null>(null);
  const photoUrls = useRef(new Set<string>());
  const seededIsbn = seed?.isbn ?? "";
  const headingRef = useRef<HTMLHeadingElement>(null);

  useEffect(
    () => () => {
      abortRef.current?.abort();
      for (const url of photoUrls.current) URL.revokeObjectURL(url);
      photoUrls.current.clear();
    },
    [],
  );

  // When the intake flow bridges here from a not-found/unavailable ISBN lookup,
  // bring this panel into view and announce the carried-over ISBN.
  useEffect(() => {
    if (seed === undefined) return;
    headingRef.current?.scrollIntoView({ behavior: "smooth", block: "center" });
    headingRef.current?.focus({ preventScroll: true });
  }, [seed]);

  const addPhotos = (files: FileList | null) => {
    if (files === null || files.length === 0) return;
    const candidates = Array.from(files);
    const selected = selectOcrPhotos(photos.length, candidates);
    if (selected.kind === "rejected") {
      setSelectionError(selected.failure);
      return;
    }
    setPhotos((current) => [
      ...current,
      ...selected.files.map((file, offset) => {
        const url = URL.createObjectURL(file);
        photoUrls.current.add(url);
        return {
          id: crypto.randomUUID(),
          file,
          url,
          role: defaultPhotoRoleForIndex(current.length + offset),
        };
      }),
    ]);
    setSelectionError(null);
    setResult(null);
    setFields(null);
    setValidationError(false);
  };

  const removePhoto = (photo: SelectedPhoto) => {
    URL.revokeObjectURL(photo.url);
    photoUrls.current.delete(photo.url);
    setPhotos((current) =>
      current.filter((candidate) => candidate.id !== photo.id),
    );
    setResult(null);
    setFields(null);
    setSelectionError(null);
  };

  const changeRole = (photoId: string, role: PhotoRole) => {
    setPhotos((current) =>
      current.map((candidate) =>
        candidate.id === photoId ? { ...candidate, role } : candidate,
      ),
    );
    setResult(null);
    setFields(null);
  };

  const extract = async () => {
    if (photos.length === 0 || status === "processing") return;
    const controller = new AbortController();
    abortRef.current = controller;
    setStatus("processing");
    setProgress({
      photoIndex: 0,
      photoCount: photos.length,
      recognitionProgress: 0,
      status: "starting",
    });
    setResult(null);
    setFields(null);
    const roles = photos.map((photo) => photo.role);
    try {
      const recognized = await recognize(
        photos.map((photo) => photo.file),
        controller.signal,
        setProgress,
      );
      if (controller.signal.aborted) return;
      // Attach each photo's guided role so the extractor can weight fields by
      // where they are most reliably found.
      const pages = recognized.map((page, index) => {
        const role = roles[index];
        return role === undefined ? page : { ...page, role };
      });
      const suggestions = extractBookMetadata(pages);
      const extracted = fieldsFromOcrSuggestions(suggestions);
      setResult({ pages, suggestions });
      // A valid ISBN carried over from an ISBN lookup is authoritative; keep it
      // rather than an OCR guess.
      setFields(
        seededIsbn.length > 0 ? { ...extracted, isbn: seededIsbn } : extracted,
      );
      setStatus("idle");
    } catch (error) {
      if (controller.signal.aborted || isAbortError(error)) {
        setStatus("idle");
      } else {
        setStatus("failed");
      }
    } finally {
      if (abortRef.current === controller) abortRef.current = null;
      setProgress(null);
    }
  };

  const queue = async () => {
    if (fields === null) return;
    const draft = createOcrDraft(libraryId, defaults, fields);
    if (draft === null) {
      setValidationError(true);
      return;
    }
    setStatus("saving");
    if (await onSave(draft)) reset();
    else setStatus("failed");
  };

  const reset = () => {
    for (const photo of photos) {
      URL.revokeObjectURL(photo.url);
      photoUrls.current.delete(photo.url);
    }
    setPhotos([]);
    setResult(null);
    setFields(null);
    setStatus("idle");
    setProgress(null);
    setSelectionError(null);
    setValidationError(false);
  };

  const update = <K extends keyof OcrDraftFields>(
    key: K,
    value: OcrDraftFields[K],
  ) => {
    setFields((current) =>
      current === null ? null : { ...current, [key]: value },
    );
    setValidationError(false);
  };

  const processing = status === "processing";

  return (
    <section className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm">
      <h2
        ref={headingRef}
        tabIndex={-1}
        className="font-display text-2xl font-semibold text-ink focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
      >
        {t("intake.ocr.title")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("intake.ocr.description")}
      </p>
      <p className="mt-3 rounded-xl bg-brand-soft/50 p-3 text-xs leading-5 text-ink">
        {t("intake.ocr.privacy")}
      </p>
      {seededIsbn.length === 0 ? null : (
        <p
          role="status"
          className="mt-3 rounded-xl border border-brand/30 bg-brand-soft/40 p-3 text-sm font-semibold text-ink"
        >
          {t("intake.ocr.seededIsbn", { isbn: seededIsbn })}
        </p>
      )}

      <div className="mt-4 flex flex-wrap gap-3">
        <label className="inline-flex min-h-11 cursor-pointer items-center rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast">
          {t("intake.ocr.takePhoto")}
          <input
            type="file"
            accept="image/jpeg,image/png,image/webp"
            capture="environment"
            disabled={disabled || processing || photos.length >= MAX_OCR_PHOTOS}
            className="sr-only"
            onChange={(event) => {
              addPhotos(event.currentTarget.files);
              event.currentTarget.value = "";
            }}
          />
        </label>
        <label className="inline-flex min-h-11 cursor-pointer items-center rounded-full border border-line bg-canvas px-5 text-sm font-semibold text-ink">
          {t("intake.ocr.choosePhotos")}
          <input
            type="file"
            accept="image/jpeg,image/png,image/webp"
            multiple
            disabled={disabled || processing || photos.length >= MAX_OCR_PHOTOS}
            className="sr-only"
            onChange={(event) => {
              addPhotos(event.currentTarget.files);
              event.currentTarget.value = "";
            }}
          />
        </label>
      </div>
      <p className="mt-2 text-xs text-muted">
        {t("intake.ocr.photoLimit", {
          count: photos.length,
          maximum: MAX_OCR_PHOTOS,
        })}
      </p>

      {selectionError === null ? null : (
        <p role="alert" className="mt-3 text-sm font-semibold text-ink">
          {t(`intake.ocr.errors.${selectionError}`)}
        </p>
      )}

      {photos.length === 0 ? null : (
        <ul
          className="mt-4 grid grid-cols-2 gap-3"
          aria-label={t("intake.ocr.selectedPhotos")}
        >
          {photos.map((photo, index) => (
            <li
              key={photo.id}
              className="overflow-hidden rounded-xl border border-line bg-canvas p-2"
            >
              <img
                src={photo.url}
                alt={t("intake.ocr.photoAlt", { number: index + 1 })}
                className="aspect-[3/4] w-full rounded-lg object-cover"
              />
              <label
                className="mt-2 block text-xs font-semibold text-ink"
                htmlFor={`ocr-photo-role-${photo.id}`}
              >
                {t("intake.ocr.roleFor", { number: index + 1 })}
                <select
                  id={`ocr-photo-role-${photo.id}`}
                  value={photo.role}
                  disabled={processing}
                  onChange={(event) => {
                    changeRole(photo.id, event.target.value as PhotoRole);
                  }}
                  className="mt-1 min-h-11 w-full rounded-lg border border-line bg-canvas px-2 text-sm text-ink disabled:opacity-60"
                >
                  {PHOTO_ROLES.map((role) => (
                    <option key={role} value={role}>
                      {t(`intake.ocr.roles.${role}`)}
                    </option>
                  ))}
                </select>
              </label>
              <button
                type="button"
                disabled={processing}
                onClick={() => {
                  removePhoto(photo);
                }}
                className="mt-2 min-h-11 w-full text-sm font-semibold text-muted underline-offset-4 hover:underline disabled:opacity-60"
              >
                {t("intake.ocr.removePhoto")}
              </button>
            </li>
          ))}
        </ul>
      )}

      <div className="mt-4 flex flex-wrap gap-3">
        <button
          type="button"
          disabled={disabled || processing || photos.length === 0}
          onClick={() => void extract()}
          className="min-h-11 rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast disabled:opacity-60"
        >
          {processing ? t("intake.ocr.processing") : t("intake.ocr.extract")}
        </button>
        {processing ? (
          <button
            type="button"
            onClick={() => abortRef.current?.abort()}
            className="min-h-11 rounded-full border border-line bg-canvas px-5 text-sm font-semibold text-ink"
          >
            {t("intake.ocr.cancel")}
          </button>
        ) : null}
      </div>

      {progress === null ? null : (
        <div className="mt-4" role="status" aria-live="polite">
          <p className="text-sm font-semibold text-ink">
            {t("intake.ocr.progress", {
              current: progress.photoIndex + 1,
              total: progress.photoCount,
              percent: Math.round(progress.recognitionProgress * 100),
            })}
          </p>
          <progress
            className="mt-2 h-2 w-full accent-brand"
            max={progress.photoCount}
            value={progress.photoIndex + progress.recognitionProgress}
          />
        </div>
      )}

      {status === "failed" ? (
        <p role="alert" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.ocr.errors.failed")}
        </p>
      ) : null}

      {fields === null || result === null ? null : (
        <OcrResultForm
          fields={fields}
          result={result}
          disabled={disabled || status === "saving"}
          validationError={validationError}
          onChange={update}
          onQueue={() => void queue()}
        />
      )}
    </section>
  );
}

function OcrResultForm({
  disabled,
  fields,
  onChange,
  onQueue,
  result,
  validationError,
}: Readonly<{
  disabled: boolean;
  fields: OcrDraftFields;
  onChange: <K extends keyof OcrDraftFields>(
    key: K,
    value: OcrDraftFields[K],
  ) => void;
  onQueue: () => void;
  result: ResultState;
  validationError: boolean;
}>) {
  const { t } = useTranslation();
  const uncertain = Object.entries(result.suggestions).filter(
    ([, suggestion]) =>
      suggestion !== null &&
      (suggestion.confidence !== "high" || suggestion.alternatives.length > 0),
  );
  return (
    <form
      className="mt-5 border-t border-line pt-5"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        onQueue();
      }}
    >
      <h3 className="font-display text-xl font-semibold text-ink">
        {t("intake.ocr.reviewTitle")}
      </h3>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("intake.ocr.reviewDescription")}
      </p>
      {uncertain.length === 0 ? null : (
        <p className="mt-3 rounded-xl border border-line bg-canvas p-3 text-xs leading-5 text-ink">
          {t("intake.ocr.uncertain", {
            fields: uncertain.map(([key]) => key).join(", "),
          })}
        </p>
      )}
      <OcrInput
        id="ocr-title"
        label={t("books.add.titleLabel")}
        value={fields.title}
        onChange={(value) => {
          onChange("title", value);
        }}
        required
      />
      <OcrInput
        id="ocr-authors"
        label={t("books.add.authorsLabel")}
        value={fields.authors}
        onChange={(value) => {
          onChange("authors", value);
        }}
      />
      <OcrInput
        id="ocr-translators"
        label={t("books.add.translatorsLabel")}
        value={fields.translators}
        onChange={(value) => {
          onChange("translators", value);
        }}
      />
      <OcrInput
        id="ocr-isbn"
        label={t("books.add.isbnLabel")}
        value={fields.isbn}
        onChange={(value) => {
          onChange("isbn", value);
        }}
        inputMode="numeric"
      />
      <OcrInput
        id="ocr-publisher"
        label={t("books.add.publisherLabel")}
        value={fields.publisher}
        onChange={(value) => {
          onChange("publisher", value);
        }}
      />
      <div className="grid gap-3 sm:grid-cols-2">
        <OcrInput
          id="ocr-year"
          label={t("books.add.yearLabel")}
          value={fields.publicationYear}
          onChange={(value) => {
            onChange("publicationYear", value);
          }}
          inputMode="numeric"
        />
        <OcrInput
          id="ocr-pages"
          label={t("books.add.pagesLabel")}
          value={fields.pageCount}
          onChange={(value) => {
            onChange("pageCount", value);
          }}
          inputMode="numeric"
        />
        <OcrInput
          id="ocr-edition-number"
          label={t("books.add.editionNumberLabel")}
          value={fields.editionNumber}
          onChange={(value) => {
            onChange("editionNumber", value);
          }}
          inputMode="numeric"
        />
        <OcrInput
          id="ocr-edition-statement"
          label={t("books.add.editionStatementLabel")}
          value={fields.editionStatement}
          onChange={(value) => {
            onChange("editionStatement", value);
          }}
        />
      </div>
      <details className="mt-4 rounded-xl border border-line bg-canvas p-3">
        <summary className="cursor-pointer text-sm font-semibold text-ink">
          {t("intake.ocr.rawText")}
        </summary>
        {result.pages.map((page, index) => (
          <pre
            key={index}
            className="mt-3 max-h-48 overflow-auto whitespace-pre-wrap text-xs text-muted"
          >
            {page.text}
          </pre>
        ))}
      </details>
      {validationError ? (
        <p role="alert" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.ocr.errors.validation")}
        </p>
      ) : null}
      <button
        type="submit"
        disabled={disabled}
        className="mt-5 min-h-11 w-full rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast disabled:opacity-60"
      >
        {t("intake.ocr.queue")}
      </button>
    </form>
  );
}

function OcrInput({
  id,
  inputMode,
  label,
  onChange,
  required = false,
  value,
}: Readonly<{
  id: string;
  inputMode?: "numeric";
  label: string;
  onChange: (value: string) => void;
  required?: boolean;
  value: string;
}>) {
  return (
    <label className="mt-3 block text-sm font-semibold" htmlFor={id}>
      {label}
      <input
        id={id}
        value={value}
        required={required}
        {...(inputMode === undefined ? {} : { inputMode })}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className={inputClass}
      />
    </label>
  );
}

function isAbortError(error: unknown): boolean {
  return error instanceof DOMException && error.name === "AbortError";
}
