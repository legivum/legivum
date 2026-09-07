import { canonicalizeIsbn } from "../isbnLookupApi";
import type { PhotoRole } from "./photoRoles";

export type OcrConfidence = "high" | "medium" | "low";

export type OcrTextPage = Readonly<{
  text: string;
  confidence: number;
  // Optional guided role. When omitted the page is scored role-neutrally, which
  // preserves the earlier (M3-OCR-001/002) extraction behaviour exactly.
  role?: PhotoRole;
}>;

export type OcrFieldSuggestion<T> = Readonly<{
  value: T;
  confidence: OcrConfidence;
  photoIndexes: readonly number[];
  alternatives: readonly T[];
}>;

export type OcrBookSuggestions = Readonly<{
  title: OcrFieldSuggestion<string> | null;
  authors: OcrFieldSuggestion<readonly string[]> | null;
  translators: OcrFieldSuggestion<readonly string[]> | null;
  isbn: OcrFieldSuggestion<string> | null;
  publisher: OcrFieldSuggestion<string> | null;
  publicationYear: OcrFieldSuggestion<number> | null;
  editionNumber: OcrFieldSuggestion<number> | null;
  editionStatement: OcrFieldSuggestion<string> | null;
  pageCount: OcrFieldSuggestion<number> | null;
}>;

type Candidate<T> = Readonly<{
  value: T;
  score: number;
  photoIndex: number;
}>;

type RoleField =
  | "title"
  | "authors"
  | "translators"
  | "isbn"
  | "publisher"
  | "publicationYear"
  | "editionNumber"
  | "editionStatement"
  | "pageCount";

// Role-aware multipliers applied on top of the base per-field confidence score.
// A page without a role always scores at 1 for every field, so a role-less page
// set behaves exactly as it did before roles existed. Weights only bias which
// page a value is preferred from and how confident it looks; they never
// fabricate a value or relax the conservative marker/range rules below.
const ROLE_WEIGHTS: Readonly<
  Record<PhotoRole, Readonly<Record<RoleField, number>>>
> = {
  "front-cover": {
    title: 1,
    authors: 1,
    translators: 0.6,
    isbn: 0.6,
    publisher: 0.5,
    publicationYear: 0.4,
    editionNumber: 0.5,
    editionStatement: 0.5,
    pageCount: 0.3,
  },
  "title-page": {
    title: 1,
    authors: 1,
    translators: 0.9,
    isbn: 0.7,
    publisher: 0.8,
    publicationYear: 0.7,
    editionNumber: 0.85,
    editionStatement: 0.85,
    pageCount: 0.6,
  },
  imprint: {
    title: 0.5,
    authors: 0.6,
    translators: 1,
    isbn: 0.9,
    publisher: 1,
    publicationYear: 1,
    editionNumber: 1,
    editionStatement: 1,
    pageCount: 1,
  },
  "back-cover": {
    title: 0.2,
    authors: 0.2,
    translators: 0.3,
    isbn: 1,
    publisher: 0.5,
    publicationYear: 0.5,
    editionNumber: 0.4,
    editionStatement: 0.4,
    pageCount: 0.5,
  },
  other: {
    title: 0.6,
    authors: 0.6,
    translators: 0.6,
    isbn: 0.7,
    publisher: 0.6,
    publicationYear: 0.6,
    editionNumber: 0.6,
    editionStatement: 0.6,
    pageCount: 0.6,
  },
};

function roleWeight(role: PhotoRole | undefined, field: RoleField): number {
  return role === undefined ? 1 : ROLE_WEIGHTS[role][field];
}

const labelledTitle = /^(?:başlık|kitap adı|eser adı|title)\s*[:-]\s*(.+)$/iu;
const labelledAuthor = /^(?:yazar|yazan|author|written by)\s*[:-]\s*(.+)$/iu;
const labelledTranslator =
  /^(?:çeviren|çeviri|tercüme|translator|translated by)\s*[:-]\s*(.+)$/iu;
const publisherMarker =
  /(?:yayınları|yayıncılık|yayınevi|publishing|publisher|press)/iu;

export function extractBookMetadata(
  pages: readonly OcrTextPage[],
): OcrBookSuggestions {
  const titles: Candidate<string>[] = [];
  const authors: Candidate<readonly string[]>[] = [];
  const translators: Candidate<readonly string[]>[] = [];
  const isbns: Candidate<string>[] = [];
  const publishers: Candidate<string>[] = [];
  const years: Candidate<number>[] = [];
  const editionNumbers: Candidate<number>[] = [];
  const editionStatements: Candidate<string>[] = [];
  const pageCounts: Candidate<number>[] = [];

  const hasRoles = pages.some((page) => page.role !== undefined);

  pages.forEach((page, photoIndex) => {
    const confidence = normalizedConfidence(page.confidence);
    const lines = normalizedLines(page.text);
    const role = page.role;
    let foundLabelledTitle = false;

    for (const line of lines) {
      const title = labelledTitle.exec(line)?.[1];
      if (title !== undefined) {
        titles.push({
          value: title.trim(),
          score: confidence * 0.95 * roleWeight(role, "title"),
          photoIndex,
        });
        foundLabelledTitle = true;
      }

      const author = labelledAuthor.exec(line)?.[1];
      if (author !== undefined) {
        authors.push({
          value: splitContributors(author),
          score: confidence * 0.95 * roleWeight(role, "authors"),
          photoIndex,
        });
      }

      const translator = labelledTranslator.exec(line)?.[1];
      if (translator !== undefined) {
        translators.push({
          value: splitContributors(translator),
          score: confidence * 0.95 * roleWeight(role, "translators"),
          photoIndex,
        });
      }

      if (publisherMarker.test(line) && line.length <= 300) {
        publishers.push({
          value: line,
          score: confidence * 0.8 * roleWeight(role, "publisher"),
          photoIndex,
        });
      }

      for (const isbn of validIsbns(line)) {
        isbns.push({
          value: isbn,
          score: confidence * roleWeight(role, "isbn"),
          photoIndex,
        });
      }

      const year = extractYear(line);
      if (year !== null) {
        years.push({
          value: year.value,
          score: confidence * year.weight * roleWeight(role, "publicationYear"),
          photoIndex,
        });
      }

      const pageCount = extractPageCount(line);
      if (pageCount !== null) {
        pageCounts.push({
          value: pageCount,
          score: confidence * 0.9 * roleWeight(role, "pageCount"),
          photoIndex,
        });
      }

      const edition = extractEdition(line);
      if (edition !== null) {
        editionNumbers.push({
          value: edition.number,
          score: confidence * 0.9 * roleWeight(role, "editionNumber"),
          photoIndex,
        });
        editionStatements.push({
          value: edition.statement,
          score: confidence * 0.85 * roleWeight(role, "editionStatement"),
          photoIndex,
        });
      }
    }

    // Unlabelled title inference is only trusted on the pages that actually show
    // the title. With guided roles that means the front cover or title page;
    // without roles it falls back to the first photo, preserving legacy
    // behaviour. This keeps back-cover promotional prose from being guessed as a
    // title.
    const inferTitleHere = hasRoles
      ? role === "front-cover" || role === "title-page"
      : photoIndex === 0;
    if (!foundLabelledTitle && inferTitleHere) {
      const inferred = lines.find(isLikelyTitleLine);
      if (inferred !== undefined) {
        titles.push({
          value: inferred,
          score: confidence * 0.55 * roleWeight(role, "title"),
          photoIndex,
        });
      }
    }
  });

  return {
    title: suggestion(titles, sameText),
    authors: suggestion(authors, sameContributors),
    translators: suggestion(translators, sameContributors),
    isbn: suggestion(isbns, sameText),
    publisher: suggestion(publishers, sameText),
    publicationYear: suggestion(years, (left, right) => left === right),
    editionNumber: suggestion(editionNumbers, (left, right) => left === right),
    editionStatement: suggestion(editionStatements, sameText),
    pageCount: suggestion(pageCounts, (left, right) => left === right),
  };
}

function suggestion<T>(
  candidates: readonly Candidate<T>[],
  equals: (left: T, right: T) => boolean,
): OcrFieldSuggestion<T> | null {
  const valid = candidates.filter((candidate) => !emptyValue(candidate.value));
  if (valid.length === 0) return null;
  const sorted = [...valid].sort(
    (left, right) =>
      right.score - left.score || left.photoIndex - right.photoIndex,
  );
  const selected = sorted[0];
  if (selected === undefined) return null;
  const matching = sorted.filter((candidate) =>
    equals(candidate.value, selected.value),
  );
  const alternatives = sorted
    .filter((candidate) => !equals(candidate.value, selected.value))
    .filter(
      (candidate, index, all) =>
        all.findIndex((other) => equals(other.value, candidate.value)) ===
        index,
    )
    .map((candidate) => candidate.value);

  return {
    value: selected.value,
    confidence: confidenceBand(selected.score, alternatives.length > 0),
    photoIndexes: [
      ...new Set(matching.map((candidate) => candidate.photoIndex)),
    ],
    alternatives,
  };
}

function normalizedLines(text: string): readonly string[] {
  return text
    .normalize("NFC")
    .split(/\r?\n/u)
    .map((line) => line.replace(/\s+/gu, " ").trim())
    .filter((line) => line.length > 0 && line.length <= 500);
}

function splitContributors(value: string): readonly string[] {
  return value
    .split(/[,;]|\s+(?:ve|and|&)\s+/iu)
    .map((part) => part.trim())
    .filter((part) => part.length > 0)
    .slice(0, 16);
}

function validIsbns(line: string): readonly string[] {
  const values =
    line.match(/(?:97[89][\d\s-]{9,20}|\d[\d\s-]{8,15}[\dXx])/gu) ?? [];
  const canonical = values
    .map((value) => canonicalizeIsbn(value))
    .filter((value): value is string => value !== null);
  return [...new Set(canonical)];
}

function extractYear(line: string): { value: number; weight: number } | null {
  const matches = [...line.matchAll(/\b(1[5-9]\d{2}|20\d{2})\b/gu)];
  const currentYear = new Date().getUTCFullYear() + 1;
  const match = matches.find(
    (candidate) => Number(candidate[1]) <= currentYear,
  );
  if (match?.[1] === undefined) return null;
  const labelled = /(?:basım|baskı|yayın|copyright|edition|published|©)/iu.test(
    line,
  );
  return { value: Number(match[1]), weight: labelled ? 0.95 : 0.55 };
}

function extractPageCount(line: string): number | null {
  const match = /\b(\d{1,5})\s*(?:sayfa|pages?|s\.|p\.)\b/iu.exec(line);
  if (match?.[1] === undefined) return null;
  const value = Number(match[1]);
  return value > 0 ? value : null;
}

const TURKISH_ORDINAL_WORDS: Readonly<Record<string, number>> = {
  birinci: 1,
  ikinci: 2,
  üçüncü: 3,
  dördüncü: 4,
  beşinci: 5,
  altıncı: 6,
  yedinci: 7,
  sekizinci: 8,
  dokuzuncu: 9,
  onuncu: 10,
};

const ENGLISH_ORDINAL_WORDS: Readonly<Record<string, number>> = {
  first: 1,
  second: 2,
  third: 3,
  fourth: 4,
  fifth: 5,
  sixth: 6,
  seventh: 7,
  eighth: 8,
  ninth: 9,
  tenth: 10,
};

// Conservative extraction only: an edition number is proposed solely when an
// ordinal is directly bound to an explicit edition marker, and never above this
// plausible ceiling. A publication year is handled separately by extractYear.
const EDITION_NUMBER_MAX = 1000;
const EDITION_STATEMENT_MAX = 120;

// Ordinal bound to an explicit Turkish edition marker (baskı/basım):
//   "1. Basım", "3. Baskı", "2'nci Baskı", "Birinci baskı", "İkinci basım",
// optionally prefixed by a bounded revision descriptor. Matched on a
// tr-locale lowercased copy so the original casing survives in the statement.
const turkishEdition = new RegExp(
  "(?:(?:gözden geçirilmiş(?: ve genişletilmiş)?|genişletilmiş|güncellenmiş|" +
    "düzeltilmiş|yenilenmiş|revize(?: edilmiş)?) )?" +
    "(?:(\\d{1,4}) ?(?:\\.|['’]?(?:nci|ncı|ncu|ncü|inci|ıncı|uncu|üncü))|" +
    "(birinci|ikinci|üçüncü|dördüncü|beşinci|altıncı|yedinci|sekizinci|" +
    "dokuzuncu|onuncu))" +
    " (baskı|basım)",
  "u",
);

// Ordinal bound to the English "edition" marker, with an optional bounded
// revision descriptor before or after the ordinal:
//   "First edition", "2nd edition", "Third revised edition",
//   "Revised third edition".
const englishEdition = new RegExp(
  "(?:(?:revised|expanded|updated|enlarged|new) )?" +
    "(?:(\\d{1,4})(?:st|nd|rd|th)|" +
    "(first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth))" +
    "(?: (?:revised|expanded|updated|enlarged|new))? edition",
  "u",
);

function extractEdition(
  line: string,
): { number: number; statement: string } | null {
  const lower = line.toLocaleLowerCase("tr");
  return (
    buildEdition(line, turkishEdition.exec(lower), TURKISH_ORDINAL_WORDS) ??
    buildEdition(line, englishEdition.exec(lower), ENGLISH_ORDINAL_WORDS)
  );
}

function buildEdition(
  line: string,
  match: RegExpExecArray | null,
  words: Readonly<Record<string, number>>,
): { number: number; statement: string } | null {
  if (match === null) return null;
  const numeric = match[1];
  const word = match[2];
  const number =
    numeric !== undefined
      ? Number(numeric)
      : word !== undefined
        ? words[word]
        : undefined;
  if (
    number === undefined ||
    !Number.isInteger(number) ||
    number < 1 ||
    number > EDITION_NUMBER_MAX
  ) {
    return null;
  }
  const statement = line
    .slice(match.index, match.index + match[0].length)
    .trim();
  if (
    statement.length === 0 ||
    Array.from(statement).length > EDITION_STATEMENT_MAX ||
    /[\r\n\0]/u.test(statement)
  ) {
    return null;
  }
  return { number, statement };
}

function isLikelyTitleLine(line: string): boolean {
  return (
    line.length >= 2 &&
    line.length <= 160 &&
    !publisherMarker.test(line) &&
    labelledAuthor.exec(line) === null &&
    labelledTranslator.exec(line) === null &&
    validIsbns(line).length === 0 &&
    extractPageCount(line) === null &&
    !/^\d+$/u.test(line) &&
    !looksLikeProse(line)
  );
}

// A blurb line (typical of back covers or flap copy) should never be guessed as
// a title. Real titles are short and rarely a full sentence, so reject lines
// that are long-winded or clearly sentence-shaped.
function looksLikeProse(line: string): boolean {
  const words = line.split(/\s+/u).filter((word) => word.length > 0);
  if (words.length > 12) return true;
  // An internal sentence break: terminal punctuation followed by more text.
  if (/[.!?][)"'”»]?\s+\S/u.test(line)) return true;
  // A trailing sentence terminator on an already wordy line.
  if (/[.!?]$/u.test(line) && words.length > 6) return true;
  return false;
}

function normalizedConfidence(value: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.min(1, Math.max(0, value / 100));
}

function confidenceBand(score: number, conflicting: boolean): OcrConfidence {
  if (!conflicting && score >= 0.82) return "high";
  if (score >= 0.52) return "medium";
  return "low";
}

function emptyValue(value: unknown): boolean {
  return typeof value === "string"
    ? value.trim().length === 0
    : Array.isArray(value) && value.length === 0;
}

function sameText(left: string, right: string): boolean {
  return left.localeCompare(right, undefined, { sensitivity: "accent" }) === 0;
}

function sameContributors(
  left: readonly string[],
  right: readonly string[],
): boolean {
  return (
    left.length === right.length &&
    left.every((value, index) => sameText(value, right[index] ?? ""))
  );
}
