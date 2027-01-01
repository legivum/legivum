import type { BookCandidate } from "./bookSource";
import { isbnKey } from "./bookSource";
import {
  comparedWords,
  coverage,
  distinctBy,
  fold,
  similar,
  words,
} from "./bookText";

// How the server's BookTextSearchService ranks what was found.
export const MINIMUM_TITLE_COVERAGE = 0.6;
const MINIMUM_AUTHOR_COVERAGE = 0.8;

/** Best match first; equal matches keep their order. */
export function orderByMatch(
  seen: readonly string[],
  candidates: readonly BookCandidate[],
): readonly BookCandidate[] {
  const matches = candidates.map((candidate) => matchOf(seen, candidate));
  // Only the author may be legible, or typed: then any of their books.
  const titleSeen = matches.some(({ isPlausible }) => isPlausible);
  return matches
    .filter(({ isPlausible, isByAuthor }) =>
      titleSeen ? isPlausible : isByAuthor,
    )
    .sort(
      (a, b) =>
        b.score - a.score ||
        b.printingScore - a.printingScore ||
        b.titleWords - a.titleWords,
    )
    .map(({ candidate }) => candidate);
}

function matchOf(seen: readonly string[], candidate: BookCandidate) {
  const title = coverage(seen, candidate.title);
  const authors = candidate.authors.slice(0, 2);
  const author = coverage(seen, authors.join(" "));
  return {
    candidate,
    isPlausible: title >= MINIMUM_TITLE_COVERAGE,
    isByAuthor:
      author >= MINIMUM_AUTHOR_COVERAGE ||
      authors.some((name) => isSurnameSeen(seen, name)),
    score: round(title * 2 + author, 1),
    // Covers name these too, which tells printings of one book apart.
    printingScore: round(
      coverage(seen, candidate.translators[0] ?? "") * 1.5 +
        coverage(seen, candidate.publisher ?? ""),
      2,
    ),
    titleWords: comparedWords(candidate.title).filter((word) =>
      seen.some((input) => similar(input, word)),
    ).length,
  };
}

// Covers set the surname larger, and readers type it alone.
function isSurnameSeen(seen: readonly string[], name: string): boolean {
  const surname = words(name).at(-1) ?? "";
  return surname.length >= 4 && seen.includes(fold(surname));
}

/** As .NET rounds: a half goes to the even neighbour. */
function round(value: number, digits: number): number {
  const scaled = value * 10 ** digits;
  const below = Math.floor(scaled);
  const half = scaled - below === 0.5;
  return (half && below % 2 === 0 ? below : Math.round(scaled)) / 10 ** digits;
}

/**
 * One number may cover many printings. A record that names its printing makes
 * one with the same number that does not superfluous.
 */
export function withoutRepeats(
  candidates: readonly BookCandidate[],
): readonly BookCandidate[] {
  const keyOf = ({ isbn }: BookCandidate) =>
    isbn === null ? null : isbnKey(isbn);
  const betterKnown = new Set(
    candidates.filter((book) => printing(book) !== "").map(keyOf),
  );
  return distinctBy(
    candidates.filter(
      (book) =>
        book.isbn === null ||
        printing(book) !== "" ||
        !betterKnown.has(keyOf(book)),
    ),
    (book) =>
      book.isbn === null
        ? [
            fold(book.title),
            fold(book.authors.join(" ")),
            fold(book.publisher ?? ""),
            book.publicationYear,
            printing(book),
          ].join("\n")
        : [isbnKey(book.isbn), printing(book) || book.publicationYear].join(
            "\n",
          ),
  );
}

const printing = ({ editionNumber, editionStatement }: BookCandidate) =>
  editionNumber?.toString() ?? fold(editionStatement ?? "");
