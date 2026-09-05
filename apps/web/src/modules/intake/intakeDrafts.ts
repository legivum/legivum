import type { IntakeDraftV1, IntakeManualBookV1 } from "../../offline";
import type { AddBookRequest } from "../libraries";

export interface IntakeReviewFields {
  readonly title: string;
  readonly authors: string;
  readonly isbn: string;
  readonly format: "Print" | "EBook" | "Audiobook";
  readonly copyMedium: "Physical" | "Digital";
  readonly hideFromPublic: boolean;
}

export function createReviewedDraft(
  draft: IntakeDraftV1,
  fields: IntakeReviewFields,
): IntakeDraftV1 | null {
  const title = fields.title.trim();
  const authors = parseAuthors(fields.authors);
  const isbn = fields.isbn.trim();
  if (!validTitle(title) || !validAuthors(authors) || !validIsbn(isbn)) {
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
          },
        }
      : {
          ...common,
          idempotencyKey: draft.idempotencyKey,
          source: "Manual",
          book: {
            title,
            authors,
            isbn: isbn || null,
            format: fields.format,
            copyMedium: compatibleMedium(fields.format, fields.copyMedium),
            hideFromPublic: fields.hideFromPublic,
          },
        };
  return submissionFingerprint(next) === submissionFingerprint(draft)
    ? next
    : { ...next, idempotencyKey: crypto.randomUUID() };
}

export function isDraftMetadataEdited(
  draft: IntakeDraftV1,
  fields: IntakeReviewFields,
): boolean {
  return (
    fields.title.trim() !== draft.book.title ||
    fields.authors.trim() !== draft.book.authors.join(", ") ||
    fields.isbn.trim() !== (draft.book.isbn ?? "") ||
    fields.format !== canonicalFormat(draft.book.format)
  );
}

export function toAddRequest(book: IntakeManualBookV1): AddBookRequest {
  return {
    title: book.title,
    authors: book.authors.length === 0 ? null : [...book.authors],
    isbn: book.isbn,
    format: book.format,
    copyMedium: book.copyMedium,
    hideFromPublic: book.hideFromPublic,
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

function compatibleMedium(
  format: string,
  medium: "Physical" | "Digital",
): "Physical" | "Digital" {
  return mediumOptions(format).includes(medium)
    ? medium
    : defaultMedium(format);
}

function submissionFingerprint(draft: IntakeDraftV1): string {
  return draft.source === "Manual"
    ? JSON.stringify([draft.source, toAddRequest(draft.book)])
    : JSON.stringify([
        draft.source,
        draft.book.sharedEditionId,
        draft.book.copyMedium,
        draft.book.hideFromPublic,
      ]);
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
