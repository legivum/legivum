import { canonicalizeIsbn } from "../isbnLookupApi";

export type OcrConfidence = "high" | "medium" | "low";

export type OcrTextPage = Readonly<{
  text: string;
  confidence: number;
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
  pageCount: OcrFieldSuggestion<number> | null;
}>;

type Candidate<T> = Readonly<{
  value: T;
  score: number;
  photoIndex: number;
}>;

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
  const pageCounts: Candidate<number>[] = [];

  pages.forEach((page, photoIndex) => {
    const confidence = normalizedConfidence(page.confidence);
    const lines = normalizedLines(page.text);
    let foundLabelledTitle = false;

    for (const line of lines) {
      const title = labelledTitle.exec(line)?.[1];
      if (title !== undefined) {
        titles.push({
          value: title.trim(),
          score: confidence * 0.95,
          photoIndex,
        });
        foundLabelledTitle = true;
      }

      const author = labelledAuthor.exec(line)?.[1];
      if (author !== undefined) {
        authors.push({
          value: splitContributors(author),
          score: confidence * 0.95,
          photoIndex,
        });
      }

      const translator = labelledTranslator.exec(line)?.[1];
      if (translator !== undefined) {
        translators.push({
          value: splitContributors(translator),
          score: confidence * 0.95,
          photoIndex,
        });
      }

      if (publisherMarker.test(line) && line.length <= 300) {
        publishers.push({ value: line, score: confidence * 0.8, photoIndex });
      }

      for (const isbn of validIsbns(line)) {
        isbns.push({ value: isbn, score: confidence, photoIndex });
      }

      const year = extractYear(line);
      if (year !== null) {
        years.push({
          value: year.value,
          score: confidence * year.weight,
          photoIndex,
        });
      }

      const pageCount = extractPageCount(line);
      if (pageCount !== null) {
        pageCounts.push({
          value: pageCount,
          score: confidence * 0.9,
          photoIndex,
        });
      }
    }

    if (!foundLabelledTitle && photoIndex === 0) {
      const inferred = lines.find(isLikelyTitleLine);
      if (inferred !== undefined) {
        titles.push({ value: inferred, score: confidence * 0.55, photoIndex });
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

function isLikelyTitleLine(line: string): boolean {
  return (
    line.length >= 2 &&
    line.length <= 160 &&
    !publisherMarker.test(line) &&
    labelledAuthor.exec(line) === null &&
    labelledTranslator.exec(line) === null &&
    validIsbns(line).length === 0 &&
    extractPageCount(line) === null &&
    !/^\d+$/u.test(line)
  );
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
