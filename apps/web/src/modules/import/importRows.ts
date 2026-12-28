import type { components } from "../../shared/api/generated/schema";
import type { ListedBook } from "./bookList";

export type ImportRow = components["schemas"]["ImportBookRow"];
export type ImportOutcome = components["schemas"]["ImportRowResponse"];

/** What the reader answers once for the whole list. */
export interface ListAnswers {
  readonly readBooksAreHere: boolean;
  readonly takeOtherContributors: boolean;
  /** Shelves that become categories, which every member of the library sees. */
  readonly shelves: ReadonlySet<string>;
}

export type Placing = "here" | "elsewhere" | "skip";

/** What the reader changed about one book. */
export interface BookChange {
  readonly placing?: Placing;
  readonly title?: string;
  readonly author?: string;
  readonly isbn?: string;
  /** Whether the book found in the library is this one. */
  readonly answer?: "same" | "another";
}

/** As many categories as the server lets one book have. */
const MOST_CATEGORIES = 10;
const MOST_AUTHORS = 16;

export function placingOf(
  book: ListedBook,
  answers: ListAnswers,
  change: BookChange | undefined,
): Placing {
  if (change?.placing !== undefined) return change.placing;
  if (book.isOwned) return "here";
  return book.status !== "ToRead" && answers.readBooksAreHere
    ? "here"
    : "elsewhere";
}

/** The row to send, or null for a book the reader leaves out. */
export function toRow(
  book: ListedBook,
  answers: ListAnswers,
  change: BookChange | undefined,
  found: ImportOutcome | undefined,
): ImportRow | null {
  const placing = placingOf(book, answers, change);
  if (placing === "skip") return null;
  const author = change?.author?.trim();
  const authors =
    author === undefined ? book.authors : author === "" ? [] : [author];
  return {
    sourceId: book.sourceId,
    book: {
      title: change?.title?.trim() ?? book.title,
      titleLanguage: null,
      originalTitle: null,
      originalTitleLanguage: null,
      subtitle: null,
      editionLanguage: null,
      publisher: book.publisher,
      publicationPlace: null,
      publicationYear: book.publicationYear,
      editionNumber: null,
      editionStatement: null,
      isbn: change?.isbn === undefined ? book.isbn : typedIsbn(change.isbn),
      pageCount: book.pageCount,
      durationSeconds: null,
      authors: answers.takeOtherContributors
        ? [...new Set([...authors, ...book.otherContributors])].slice(
            0,
            MOST_AUTHORS,
          )
        : [...authors],
      translators: null,
      format: book.format,
      copyMedium: book.copyMedium,
      hideFromPublic: false,
      locationId: null,
      binding: book.binding,
      condition: null,
      acquiredOn: null,
      acquisitionSource: null,
      note: null,
      seriesTitle: book.seriesTitle,
      seriesNumber: book.seriesNumber,
      heightMillimetres: null,
    },
    place:
      placing === "here"
        ? "Shelf"
        : book.status === "ToRead"
          ? "None"
          : "Archive",
    status: book.status,
    finishedOn: book.finishedOn,
    finishedYear: book.finishedYear,
    stars: book.stars,
    notes: [...book.notes],
    categories: book.shelves
      .filter((shelf) => answers.shelves.has(shelf))
      .slice(0, MOST_CATEGORIES),
    sameAsCatalogEntryId:
      change?.answer === "same" ? (found?.match?.catalogEntryId ?? null) : null,
    isAnotherBook: change?.answer === "another",
  };
}

const typedIsbn = (text: string) => (text.trim() === "" ? null : text.trim());

/**
 * Lists show what came last first, so the oldest goes in first. Books to read
 * keep the order of their shelf.
 */
export function inImportOrder(
  books: readonly ListedBook[],
): readonly ListedBook[] {
  const rank = { Finished: 1, Abandoned: 1, Reading: 2, ToRead: 3 };
  const finished = (book: ListedBook) =>
    book.finishedOn ?? `${String(book.finishedYear ?? "0000")}-00-00`;
  return [...books].sort(
    (left, right) =>
      (left.status === null ? 0 : rank[left.status]) -
        (right.status === null ? 0 : rank[right.status]) ||
      finished(left).localeCompare(finished(right)) ||
      (left.toReadPosition ?? Infinity) - (right.toReadPosition ?? Infinity) ||
      left.line - right.line,
  );
}

/** Requests stay small also when the notes are long. */
export function inParts(
  rows: readonly ImportRow[],
  mostRows: number,
  mostLetters = 500_000,
): readonly (readonly ImportRow[])[] {
  const parts: ImportRow[][] = [];
  let letters = 0;
  for (const row of rows) {
    const size = (row.notes ?? []).reduce((sum, note) => sum + note.length, 0);
    const last = parts.at(-1);
    if (
      last === undefined ||
      last.length >= mostRows ||
      letters + size > mostLetters
    ) {
      parts.push([row]);
      letters = size;
    } else {
      last.push(row);
      letters += size;
    }
  }
  return parts;
}

export type RowGroup = "new" | "here" | "unsure" | "left";

export function groupOf(
  placing: Placing,
  found: ImportOutcome | undefined,
): RowGroup {
  if (placing === "skip" || found === undefined || found.status === "Invalid")
    return "left";
  if (found.status === "Doubtful") return "unsure";
  return found.status === "Existing" ? "here" : "new";
}
