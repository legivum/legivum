import type { IntakeDraftV1 } from "../../../offline";
import {
  locationForMedium,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import { canonicalizeIsbn } from "../isbnLookupApi";
import { parseAuthors } from "../intakeDrafts";
import type { OcrBookSuggestions } from "./bookMetadataExtraction";

export type OcrDraftFields = Readonly<{
  title: string;
  authors: string;
  translators: string;
  isbn: string;
  publisher: string;
  publicationYear: string;
  editionNumber: string;
  editionStatement: string;
  pageCount: string;
}>;

export function fieldsFromOcrSuggestions(
  suggestions: OcrBookSuggestions,
): OcrDraftFields {
  return {
    title: suggestions.title?.value ?? "",
    authors: suggestions.authors?.value.join(", ") ?? "",
    translators: suggestions.translators?.value.join(", ") ?? "",
    isbn: suggestions.isbn?.value ?? "",
    publisher: suggestions.publisher?.value ?? "",
    publicationYear: numberText(suggestions.publicationYear?.value),
    editionNumber: numberText(suggestions.editionNumber?.value),
    editionStatement: suggestions.editionStatement?.value ?? "",
    pageCount: numberText(suggestions.pageCount?.value),
  };
}

export function createOcrDraft(
  libraryId: string,
  defaults: IntakeSessionDefaults,
  fields: OcrDraftFields,
): IntakeDraftV1 | null {
  const title = singleLine(fields.title, 500);
  const authors = parseAuthors(fields.authors);
  const translators = parseAuthors(fields.translators);
  const rawIsbn = fields.isbn.trim();
  const isbn = rawIsbn.length === 0 ? null : canonicalizeIsbn(rawIsbn);
  const publisher = optionalSingleLine(fields.publisher, 300);
  const publicationYear = optionalInteger(fields.publicationYear, 9_999);
  const editionNumber = optionalInteger(fields.editionNumber, 1_000_000);
  const editionStatement = optionalSingleLine(fields.editionStatement, 120);
  const pageCount = optionalInteger(fields.pageCount, 10_000_000);
  if (
    title === null ||
    authors.length > 16 ||
    translators.length > 16 ||
    (rawIsbn.length > 0 && isbn === null) ||
    publisher === undefined ||
    publicationYear === undefined ||
    editionNumber === undefined ||
    editionStatement === undefined ||
    pageCount === undefined
  ) {
    return null;
  }

  const now = Date.now();
  return {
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
      title,
      authors,
      translators,
      isbn,
      format: "Print",
      publisher: publisher ?? null,
      publicationYear: publicationYear ?? null,
      editionNumber: editionNumber ?? null,
      editionStatement: editionStatement ?? null,
      pageCount: pageCount ?? null,
      copyMedium: defaults.copyMedium,
      hideFromPublic: defaults.hideFromPublic,
      locationId: locationForMedium(defaults.copyMedium, defaults.locationId),
    },
  };
}

function singleLine(value: string, maximum: number): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 &&
    Array.from(trimmed).length <= maximum &&
    !/[\r\n\0]/u.test(trimmed)
    ? trimmed
    : null;
}

function optionalSingleLine(
  value: string,
  maximum: number,
): string | null | undefined {
  if (value.trim().length === 0) return null;
  return singleLine(value, maximum) ?? undefined;
}

function optionalInteger(
  value: string,
  maximum: number,
): number | null | undefined {
  if (value.trim().length === 0) return null;
  if (!/^\d+$/u.test(value.trim())) return undefined;
  const parsed = Number(value);
  return Number.isSafeInteger(parsed) && parsed > 0 && parsed <= maximum
    ? parsed
    : undefined;
}

function numberText(value: number | undefined): string {
  return value === undefined ? "" : String(value);
}
