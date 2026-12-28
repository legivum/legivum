/**
 * What a book list says, whatever file it came in. A reader of one file format
 * makes this; everything after it (questions, comparing, adding) knows nothing
 * about the format.
 */
export interface BookList {
  /** Names where the IDs of the books come from. The server keeps them apart. */
  readonly source: string;
  readonly books: readonly ListedBook[];
  readonly unreadable: readonly UnreadableRow[];
}

export interface ListedBook {
  /** The book's ID in its source; it makes a second import harmless. */
  readonly sourceId: string;
  /** Where the entry starts in the file. */
  readonly line: number;
  readonly title: string;
  readonly authors: readonly string[];
  /** People the file names without saying whether they wrote or translated it. */
  readonly otherContributors: readonly string[];
  readonly isbn: string | null;
  readonly publisher: string | null;
  readonly publicationYear: number | null;
  readonly pageCount: number | null;
  readonly seriesTitle: string | null;
  readonly seriesNumber: string | null;
  readonly format: "Print" | "EBook" | "Audiobook";
  readonly copyMedium: "Physical" | "Digital";
  readonly binding: "Paperback" | "Hardcover" | "Leather" | "Spiral" | null;
  readonly status: ReadingStatus | null;
  /** True when the file says so; many readers never fill it in. */
  readonly isOwned: boolean;
  /** YYYY-MM-DD. */
  readonly finishedOn: string | null;
  /** When the file gives no more than the year. */
  readonly finishedYear: number | null;
  /** Half a star to five, in halves as Legivum keeps them. */
  readonly stars: number | null;
  /** What the file says when it had to be rounded. */
  readonly starsInFile: number | null;
  readonly notes: readonly string[];
  /** The reader's own shelves or tags, without the reading status. */
  readonly shelves: readonly string[];
  /** The place on the shelf of books to read, first is 1. */
  readonly toReadPosition: number | null;
  /** Values that were left out because they could not be understood. */
  readonly leftOut: readonly ("isbn" | "date" | "stars")[];
}

export type ReadingStatus = "ToRead" | "Reading" | "Finished" | "Abandoned";

export interface UnreadableRow {
  readonly line: number;
  /** Enough of the row to find it again. */
  readonly text: string;
  readonly reason: "no-title" | "no-id" | "repeated" | "cut-off";
}
