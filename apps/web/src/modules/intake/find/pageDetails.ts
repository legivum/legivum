import { canonicalizeIsbn, sameIsbn } from "../isbnLookupApi";
import type { BookCandidate } from "./bookSearchApi";

/** What the page with the printing details says about the copy in hand. */
export interface PageDetails {
  readonly isbn: string | null;
  readonly translators: readonly string[];
  readonly publisher: string | null;
  readonly publicationPlace: string | null;
  readonly publicationYear: number | null;
  readonly editionNumber: number | null;
  readonly editionStatement: string | null;
  readonly pageCount: number | null;
}

export interface PageText {
  readonly text: string;
}

const printing =
  /(?:^|[^\p{L}\p{N}])(\d{1,4}|[IVXLC]{1,8})\s*(?:\.|st|nd|rd|th)\s*(baskı|basım|baski|basim|edition|printing)/iu;
const printedYear = /\b(1[5-9]\d{2}|20\d{2})\b/u;
const translator =
  /(?:[çc]ev[iı]ren(?:ler)?|t[üu]rk[çc]es[iı]|translated by|translators?)\s*[:;]\s*(.+)$/iu;
const publisherName =
  /[^|:/]*(?:yay[ıi]nlar[ıi]|yay[ıi]nev[iı]|yay[ıi]nc[ıi]l[ıi]k|k[iı]tabev[iı])/iu;
const rights = /©|\(c\)|copyright/iu;
const namedPlace = /(?:bas[ıi]m|bask[ıi]|yay[ıi]n)\s+yer[iı]\s*[:;]\s*(.+)$/iu;
// Printers, publishers and authors stand beside dates too, so there only a
// known city is taken for the place.
const cities = new Map(
  [
    "İstanbul Ankara İzmir Bursa Eskişehir Konya Antalya Adana Trabzon Kayseri",
    "Diyarbakır Gaziantep Erzurum Samsun Kocaeli Sakarya Mersin Denizli Edirne",
    "Lefkoşa London Oxford Cambridge Paris Berlin",
  ]
    .join(" ")
    .split(" ")
    .concat("New York")
    .map((city) => [folded(city), city]),
);
const months =
  /(?<!\p{L})(?:ocak|[şs]ubat|mart|n[iİ]san|may[ıI]s|haz[iİ]ran|temmuz|a[ğg]ustos|eyl[üu]l|ek[iİ]m|kas[ıI]m|aral[ıI]k|january|february|march|april|may|june|july|august|september|october|november|december)(?!\p{L})/giu;
const legalForm =
  /\s+(?:t[iı]caret|sanay[iı]|yapım|san\.|t[iı]c\.|a\.?\s?ş|ltd|şt[iı])[\s.].*$/iu;

export function readPageDetails(page: PageText): PageDetails {
  const lines = page.text
    .normalize("NFC")
    .split(/\r?\n/u)
    .map((line) => line.trim())
    .filter((line) => line !== "");
  const latest = latestPrinting(lines);
  return {
    isbn: isbnIn(lines),
    translators: translatorsIn(lines),
    publisher: publisherIn(lines),
    publicationPlace: placeIn(lines),
    publicationYear: latest?.year ?? copyrightYearIn(lines),
    editionNumber: latest?.number ?? null,
    editionStatement: latest?.statement ?? null,
    pageCount: pageCountIn(lines),
  };
}

// The page lists earlier printings too ("1. baskı: 1996 … 155. baskı: 2021");
// the copy in hand is the last of them, and its year stands beside it.
function latestPrinting(lines: readonly string[]) {
  let latest: {
    number: number;
    statement: string;
    year: number | null;
  } | null = null;
  for (const line of lines) {
    const match = printing.exec(line);
    if (match?.[1] === undefined) continue;
    const number = numberFrom(match[1]);
    if (number < 1 || (latest !== null && number <= latest.number)) continue;
    const year = printedYear.exec(line.slice(match.index + match[0].length));
    latest = {
      number,
      statement: `${String(number)}. baskı`,
      year: year === null ? null : Number(year[1]),
    };
  }
  return latest;
}

const romanValues: Readonly<Record<string, number>> = {
  I: 1,
  V: 5,
  X: 10,
  L: 50,
  C: 100,
};

function numberFrom(text: string): number {
  if (/^\d+$/u.test(text)) return Number(text);
  const values = Array.from(
    text.toUpperCase(),
    (letter) => romanValues[letter],
  );
  return values.reduce<number>((total, value = 0, index) => {
    const next = values[index + 1] ?? 0;
    return total + (value < next ? -value : value);
  }, 0);
}

function translatorsIn(lines: readonly string[]): readonly string[] {
  for (const line of lines) {
    const names = translator.exec(line)?.[1];
    if (names !== undefined)
      return names
        .split(/,|\s+(?:ve|and|&)\s+/iu)
        .map((name) => name.trim())
        .filter((name) => name !== "")
        .slice(0, 16);
  }
  return [];
}

function publisherIn(lines: readonly string[]): string | null {
  for (const line of lines) {
    const name = publisherName
      .exec(line.replace(/^[^\p{L}]*(?:©|\(c\))?[^\p{L}]*/iu, ""))?.[0]
      ?.replace(legalForm, "")
      .trim();
    if (name !== undefined && name.length > 3 && name.length <= 120)
      return name;
  }
  return null;
}

// Named outright, or beside a date: "155. basım: Ocak 2021, İstanbul".
function placeIn(lines: readonly string[]): string | null {
  for (const line of lines) {
    const place = asPlace(namedPlace.exec(line)?.[1] ?? "");
    if (place !== null) return place;
  }
  let dated: string | null = null;
  // The last printing listed is the copy in hand.
  for (const line of [...lines].reverse()) {
    if (rights.test(line)) continue;
    const match = printing.exec(line);
    const text =
      match === null ? line : line.slice(match.index + match[0].length);
    const year = printedYear.exec(text);
    if (year === null) continue;
    const rest = text.replace(year[0], "").replace(months, "");
    const city = cities.get(folded(rest));
    if (city === undefined) continue;
    if (match !== null) return city;
    dated ??= city;
  }
  return dated;
}

// Letters only, without the marks a reader or a typesetter may leave out.
function folded(text: string): string {
  return text
    .normalize("NFD")
    .replace(/[^\p{L}\s]/gu, "")
    .toLowerCase()
    .replaceAll("ı", "i")
    .replace(/[^\p{L}\s]/gu, "")
    .replace(/\s+/gu, " ")
    .trim();
}

function asPlace(text: string): string | null {
  const place = text.replace(/^[^\p{L}]+|[^\p{L}]+$/gu, "");
  if (
    !/^\p{Lu}\p{L}{2,}(?:[ /-]\p{Lu}\p{L}{2,})?$/u.test(place) ||
    publisherName.test(place)
  )
    return null;
  // Some pages are set in capitals throughout.
  return place === place.toLocaleUpperCase("tr")
    ? place.replace(/(?<=\p{L})\p{L}+/gu, (rest) =>
        rest.toLocaleLowerCase("tr"),
      )
    : place;
}

function isbnIn(lines: readonly string[]): string | null {
  for (const line of lines)
    for (const digits of line.match(/\d[\d\s-]{8,16}[\dXx]/gu) ?? []) {
      const isbn = canonicalizeIsbn(digits);
      if (isbn !== null) return isbn;
    }
  return null;
}

// Without a printing, the latest copyright is the closest thing to its year.
function copyrightYearIn(lines: readonly string[]): number | null {
  const years = lines
    .filter((line) => /©|copyright|bas[ıi]m|bask[ıi]/iu.test(line))
    .map((line) => Number(printedYear.exec(line)?.[1] ?? 0));
  return Math.max(0, ...years) || null;
}

function pageCountIn(lines: readonly string[]): number | null {
  for (const line of lines) {
    const count = Number(
      /\b(\d{2,4})\s*(?:sayfa|s\.|pages?|pp?\.)/iu.exec(line)?.[1],
    );
    if (count > 0) return count;
  }
  return null;
}

/** Several pages may be photographed; a later one adds what is missing. */
export function combinePageDetails(
  earlier: PageDetails | null,
  later: PageDetails,
): PageDetails {
  if (earlier === null) return later;
  return {
    isbn: later.isbn ?? earlier.isbn,
    translators:
      later.translators.length > 0 ? later.translators : earlier.translators,
    publisher: earlier.publisher ?? later.publisher,
    publicationPlace: later.publicationPlace ?? earlier.publicationPlace,
    publicationYear: later.publicationYear ?? earlier.publicationYear,
    editionNumber: later.editionNumber ?? earlier.editionNumber,
    editionStatement: later.editionStatement ?? earlier.editionStatement,
    pageCount: later.pageCount ?? earlier.pageCount,
  };
}

export function isEmpty(details: PageDetails): boolean {
  return Object.values(details).every(
    (value) => value === null || (Array.isArray(value) && value.length === 0),
  );
}

/**
 * Describes the copy in hand: its own page decides the printing, and fills in
 * what the catalogue left out.
 */
export function withPageDetails(
  candidate: BookCandidate,
  details: PageDetails | null,
): BookCandidate {
  // A shared edition belongs to everyone and is used as it is.
  if (details === null || candidate.sharedEditionId !== null) return candidate;
  const printingKnown = details.editionNumber !== null;
  return {
    ...candidate,
    isbn: candidate.isbn ?? details.isbn,
    translators:
      candidate.translators.length > 0
        ? candidate.translators
        : [...details.translators],
    publisher: candidate.publisher ?? details.publisher,
    publicationPlace: candidate.publicationPlace ?? details.publicationPlace,
    publicationYear:
      (printingKnown ? details.publicationYear : null) ??
      candidate.publicationYear ??
      details.publicationYear,
    editionNumber: details.editionNumber ?? candidate.editionNumber,
    editionStatement: printingKnown
      ? details.editionStatement
      : (candidate.editionStatement ?? details.editionStatement),
    pageCount: candidate.pageCount ?? details.pageCount,
  };
}

/**
 * The number scanned from the copy in hand is its own. A record under another
 * number describes another printing, so it only lends its details.
 */
export function withBarcode(
  candidate: BookCandidate,
  barcode: string | null,
): BookCandidate {
  if (barcode === null || sameIsbn(candidate.isbn, barcode)) return candidate;
  return { ...candidate, isbn: barcode, sharedEditionId: null };
}

/** A book no catalogue knows, described by its own pages. */
export function bookFromPage(
  title: string,
  details: PageDetails | null,
): BookCandidate {
  return withPageDetails(
    {
      isbn: null,
      title,
      subtitle: null,
      editionLanguage: null,
      publisher: null,
      publicationPlace: null,
      publicationYear: null,
      pageCount: null,
      editionNumber: null,
      editionStatement: null,
      authors: [],
      translators: [],
      format: "Print",
      sharedEditionId: null,
      provider: "",
      sourceUrl: null,
    },
    details,
  );
}
