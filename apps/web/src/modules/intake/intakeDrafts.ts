import type { IntakeDraftV1, IntakeManualBookV1 } from "../../offline";
import {
  copyDetailFields,
  copyDetailValues,
  heightText,
  parseHeight,
  type AddBookRequest,
  type CopyDetailFields,
} from "../libraries";
import { locationForMedium } from "./candidateToDraft";
import { createRandomId } from "../../shared/platform/randomId";

export interface IntakeReviewFields extends CopyDetailFields {
  readonly title: string;
  readonly subtitle: string;
  readonly titleLanguage: string;
  readonly editionLanguage: string;
  readonly publisher: string;
  readonly publicationPlace: string;
  readonly publicationYear: string;
  readonly editionNumber: string;
  readonly editionStatement: string;
  readonly pageCount: string;
  readonly seriesTitle: string;
  readonly seriesNumber: string;
  /** In centimetres, as it is typed. */
  readonly height: string;
  readonly authors: string;
  readonly translators: string;
  readonly isbn: string;
  readonly format: "Print" | "EBook" | "Audiobook";
  readonly copyMedium: "Physical" | "Digital";
  readonly hideFromPublic: boolean;
  readonly locationId: string | null;
}

export function fieldsOf(draft: IntakeDraftV1): IntakeReviewFields {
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
    seriesTitle: draft.book.seriesTitle ?? "",
    seriesNumber: draft.book.seriesNumber ?? "",
    height: heightText(draft.book.heightMillimetres, "en"),
    authors: draft.book.authors.join(", "),
    translators: (draft.book.translators ?? []).join(", "),
    isbn: draft.book.isbn ?? "",
    format: canonicalFormat(draft.book.format),
    copyMedium: draft.book.copyMedium,
    hideFromPublic: draft.book.hideFromPublic,
    locationId: draft.book.locationId,
    ...copyDetailFields(draft.book),
  };
}

/** The same draft, saying this about the copy in hand. */
export function withCopyDetails(
  draft: IntakeDraftV1,
  fields: CopyDetailFields,
): IntakeDraftV1 {
  const details = copyDetailValues(fields, draft.book.format);
  return draft.source === "Manual"
    ? { ...draft, book: { ...draft.book, ...details } }
    : { ...draft, book: { ...draft.book, ...details } };
}

export function createReviewedDraft(
  draft: IntakeDraftV1,
  fields: IntakeReviewFields,
): IntakeDraftV1 | null {
  const title = fields.title.trim();
  const authors = parseAuthors(fields.authors);
  const translators = parseAuthors(fields.translators);
  const isbn = fields.isbn.trim();
  const subtitle = optionalText(fields.subtitle, 500);
  const titleLanguage = optionalText(fields.titleLanguage, 35);
  const editionLanguage = optionalText(fields.editionLanguage, 35);
  const publisher = optionalText(fields.publisher, 300);
  const publicationPlace = optionalText(fields.publicationPlace, 200);
  const publicationYear = optionalInteger(fields.publicationYear, 9_999);
  const editionNumber = optionalInteger(fields.editionNumber, 1_000_000);
  const editionStatement = optionalText(fields.editionStatement, 120);
  const pageCount = optionalInteger(fields.pageCount, 10_000_000);
  const seriesTitle = optionalText(fields.seriesTitle, 300);
  const seriesNumber = optionalText(fields.seriesNumber, 40);
  const heightMillimetres = parseHeight(fields.height);
  if (
    !validTitle(title) ||
    !validAuthors(authors) ||
    !validAuthors(translators) ||
    !validIsbn(isbn) ||
    subtitle === undefined ||
    titleLanguage === undefined ||
    editionLanguage === undefined ||
    publisher === undefined ||
    publicationPlace === undefined ||
    publicationYear === undefined ||
    editionNumber === undefined ||
    editionStatement === undefined ||
    pageCount === undefined ||
    seriesTitle === undefined ||
    seriesNumber === undefined ||
    (seriesTitle === null && seriesNumber !== null) ||
    heightMillimetres === undefined ||
    !validCopyDetails(fields)
  ) {
    return null;
  }
  const metadataChanged = isDraftMetadataEdited(draft, fields);
  const common = {
    id: draft.id,
    version: 1 as const,
    libraryId: draft.libraryId,
    status: draft.status,
    failureKind: null,
    createdAt: draft.createdAt,
    updatedAt: Date.now(),
  };
  const next: IntakeDraftV1 =
    draft.source === "SharedCatalog" && !metadataChanged
      ? {
          ...common,
          idempotencyKey: draft.idempotencyKey,
          source: "SharedCatalog",
          book: {
            ...draft.book,
            copyMedium: fields.copyMedium,
            hideFromPublic: fields.hideFromPublic,
            locationId: locationForMedium(fields.copyMedium, fields.locationId),
            ...copyDetailValues(fields, draft.book.format),
          },
        }
      : {
          ...common,
          idempotencyKey: draft.idempotencyKey,
          source: "Manual",
          book: {
            title,
            authors,
            translators,
            isbn: isbn || null,
            format: fields.format,
            subtitle,
            titleLanguage,
            editionLanguage,
            publisher,
            publicationPlace,
            publicationYear,
            editionNumber,
            editionStatement,
            pageCount,
            seriesTitle,
            seriesNumber,
            heightMillimetres,
            copyMedium: compatibleMedium(fields.format, fields.copyMedium),
            hideFromPublic: fields.hideFromPublic,
            locationId: locationForMedium(
              compatibleMedium(fields.format, fields.copyMedium),
              fields.locationId,
            ),
            ...copyDetailValues(fields, fields.format),
          },
        };
  return submissionFingerprint(next) === submissionFingerprint(draft)
    ? next
    : { ...next, idempotencyKey: createRandomId() };
}

export function isDraftMetadataEdited(
  draft: IntakeDraftV1,
  fields: IntakeReviewFields,
): boolean {
  return (
    fields.title.trim() !== draft.book.title ||
    fields.subtitle.trim() !== (draft.book.subtitle ?? "") ||
    fields.titleLanguage.trim() !== (draft.book.titleLanguage ?? "") ||
    fields.editionLanguage.trim() !== (draft.book.editionLanguage ?? "") ||
    fields.publisher.trim() !== (draft.book.publisher ?? "") ||
    fields.publicationPlace.trim() !== (draft.book.publicationPlace ?? "") ||
    fields.publicationYear.trim() !==
      (draft.book.publicationYear?.toString() ?? "") ||
    fields.editionNumber.trim() !==
      (draft.book.editionNumber?.toString() ?? "") ||
    fields.editionStatement.trim() !== (draft.book.editionStatement ?? "") ||
    fields.pageCount.trim() !== (draft.book.pageCount?.toString() ?? "") ||
    fields.seriesTitle.trim() !== (draft.book.seriesTitle ?? "") ||
    fields.seriesNumber.trim() !== (draft.book.seriesNumber ?? "") ||
    parseHeight(fields.height) !== (draft.book.heightMillimetres ?? null) ||
    fields.authors.trim() !== draft.book.authors.join(", ") ||
    fields.translators.trim() !== (draft.book.translators ?? []).join(", ") ||
    fields.isbn.trim() !== (draft.book.isbn ?? "") ||
    fields.format !== canonicalFormat(draft.book.format)
  );
}

export function toAddRequest(book: IntakeManualBookV1): AddBookRequest {
  return {
    title: book.title,
    subtitle: book.subtitle ?? null,
    titleLanguage: book.titleLanguage ?? null,
    editionLanguage: book.editionLanguage ?? null,
    publisher: book.publisher ?? null,
    publicationPlace: book.publicationPlace ?? null,
    publicationYear: book.publicationYear ?? null,
    editionNumber: book.editionNumber ?? null,
    editionStatement: book.editionStatement ?? null,
    pageCount: book.pageCount ?? null,
    seriesTitle: book.seriesTitle ?? null,
    seriesNumber: book.seriesNumber ?? null,
    heightMillimetres: book.heightMillimetres ?? null,
    authors: book.authors.length === 0 ? null : [...book.authors],
    translators:
      book.translators === undefined || book.translators.length === 0
        ? null
        : [...book.translators],
    isbn: book.isbn,
    format: book.format,
    copyMedium: book.copyMedium,
    hideFromPublic: book.hideFromPublic,
    locationId: book.locationId,
    ...copyDetailValues(copyDetailFields(book), book.format),
  };
}

export function parseAuthors(value: string): string[] {
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
}

export function validManualFields(
  title: string,
  authors: readonly string[],
  isbn: string,
): boolean {
  return validTitle(title) && validAuthors(authors) && validIsbn(isbn);
}

function optionalText(
  value: string,
  maximum: number,
): string | null | undefined {
  const canonical = value.trim();
  if (canonical.length === 0) return null;
  return Array.from(canonical).length <= maximum && !/[\0\r\n]/u.test(canonical)
    ? canonical
    : undefined;
}

function optionalInteger(
  value: string,
  maximum: number,
): number | null | undefined {
  const canonical = value.trim();
  if (canonical.length === 0) return null;
  if (!/^\d+$/u.test(canonical)) return undefined;
  const parsed = Number(canonical);
  return Number.isSafeInteger(parsed) && parsed > 0 && parsed <= maximum
    ? parsed
    : undefined;
}

export function canonicalFormat(
  value: string,
): "Print" | "EBook" | "Audiobook" {
  return value === "EBook" || value === "Audiobook" ? value : "Print";
}

export function defaultMedium(format: string): "Physical" | "Digital" {
  return format === "EBook" ? "Digital" : "Physical";
}

export function mediumOptions(
  format: string,
): readonly ["Physical" | "Digital", ...("Physical" | "Digital")[]] {
  return format === "Audiobook"
    ? ["Physical", "Digital"]
    : [defaultMedium(format)];
}

export function compatibleMedium(
  format: string,
  medium: "Physical" | "Digital",
): "Physical" | "Digital" {
  return mediumOptions(format).includes(medium)
    ? medium
    : defaultMedium(format);
}

export function isDraftReviewEdited(
  draft: IntakeDraftV1,
  fields: IntakeReviewFields,
): boolean {
  return (
    isDraftMetadataEdited(draft, fields) ||
    fields.copyMedium !== draft.book.copyMedium ||
    fields.hideFromPublic !== draft.book.hideFromPublic ||
    locationForMedium(fields.copyMedium, fields.locationId) !==
      draft.book.locationId ||
    JSON.stringify(copyDetailValues(fields, fields.format)) !==
      JSON.stringify(
        copyDetailValues(copyDetailFields(draft.book), draft.book.format),
      )
  );
}

function submissionFingerprint(draft: IntakeDraftV1): string {
  return draft.source === "Manual"
    ? JSON.stringify([draft.source, toAddRequest(draft.book)])
    : JSON.stringify([
        draft.source,
        draft.book.sharedEditionId,
        draft.book.copyMedium,
        draft.book.hideFromPublic,
        draft.book.locationId,
        copyDetailValues(copyDetailFields(draft.book), draft.book.format),
      ]);
}

function validCopyDetails(fields: CopyDetailFields): boolean {
  return (
    optionalText(fields.condition, 120) !== undefined &&
    optionalText(fields.acquisitionSource, 200) !== undefined &&
    Array.from(fields.note).length <= 2_000 &&
    !fields.note.includes("\0")
  );
}

function validTitle(value: string): boolean {
  return (
    value.length > 0 &&
    Array.from(value).length <= 500 &&
    !/[\0\r\n]/u.test(value)
  );
}

function validAuthors(value: readonly string[]): boolean {
  return (
    value.length <= 16 &&
    value.every(
      (item) => Array.from(item).length <= 300 && !/[\0\r\n]/u.test(item),
    )
  );
}

function validIsbn(value: string): boolean {
  return Array.from(value).length <= 32 && !/[\0\r\n]/u.test(value);
}
