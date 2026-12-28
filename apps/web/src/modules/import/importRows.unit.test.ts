import { expect, it } from "vitest";

import type { ListedBook } from "./bookList";
import {
  groupOf,
  inImportOrder,
  inParts,
  placingOf,
  toRow,
  type ImportOutcome,
  type ListAnswers,
} from "./importRows";

const book = (change: Partial<ListedBook> = {}): ListedBook => ({
  sourceId: "1",
  line: 2,
  title: "Kitap",
  authors: ["Yazar"],
  otherContributors: ["Çevirmen"],
  isbn: "9789753638029",
  publisher: null,
  publicationYear: null,
  pageCount: null,
  seriesTitle: null,
  seriesNumber: null,
  format: "Print",
  copyMedium: "Physical",
  binding: null,
  status: "Finished",
  isOwned: false,
  finishedOn: null,
  finishedYear: null,
  stars: null,
  starsInFile: null,
  notes: [],
  shelves: ["roman", "ödünç"],
  toReadPosition: null,
  leftOut: [],
  ...change,
});
const answers: ListAnswers = {
  readBooksAreHere: true,
  takeOtherContributors: false,
  shelves: new Set(["roman"]),
};
const found = (change: Partial<ImportOutcome>): ImportOutcome => ({
  sourceId: "1",
  status: "New",
  adds: [],
  match: null,
  problem: null,
  ...change,
});

it("places a book by the answer, the file and the reader's change", () => {
  const away = { ...answers, readBooksAreHere: false };
  const toRead = book({ status: "ToRead" });
  expect(placingOf(book(), answers, undefined)).toBe("here");
  expect(placingOf(book(), away, undefined)).toBe("elsewhere");
  expect(placingOf(toRead, answers, undefined)).toBe("elsewhere");
  expect(placingOf(book({ isOwned: true }), away, undefined)).toBe("here");
  expect(placingOf(toRead, away, { placing: "here" })).toBe("here");

  const place = (item: ListedBook, given: ListAnswers) =>
    toRow(item, given, undefined, undefined)?.place;
  expect(place(book(), answers)).toBe("Shelf");
  expect(place(book(), away)).toBe("Archive");
  expect(place(toRead, answers)).toBe("None");
  expect(toRow(book(), answers, { placing: "skip" }, undefined)).toBeNull();
});

it("sends only chosen shelves, and other names only when asked", () => {
  const row = toRow(book(), answers, undefined, undefined);
  expect(row?.categories).toEqual(["roman"]);
  expect(row?.book.authors).toEqual(["Yazar"]);
  expect(
    toRow(
      book(),
      { ...answers, takeOtherContributors: true },
      undefined,
      undefined,
    )?.book.authors,
  ).toEqual(["Yazar", "Çevirmen"]);
});

it("sends corrections and the answer about the book that was shown", () => {
  const catalogEntryId = "0198ba45-4b40-7d87-b299-5099e34e0001";
  const doubtful = found({
    status: "Doubtful",
    match: {
      catalogEntryId,
      libraryId: catalogEntryId,
      libraryName: "Ev",
      copyId: catalogEntryId,
      title: "Kitap",
      authors: [],
      isbn: null,
      wasImported: false,
    },
  });
  const same = toRow(
    book(),
    answers,
    { title: " Yeni ad ", author: "", isbn: " ", answer: "same" },
    doubtful,
  );
  expect(same?.book).toMatchObject({
    title: "Yeni ad",
    authors: [],
    isbn: null,
  });
  expect(same).toMatchObject({
    sameAsCatalogEntryId: catalogEntryId,
    isAnotherBook: false,
  });
  expect(toRow(book(), answers, { answer: "another" }, doubtful)).toMatchObject(
    { sameAsCatalogEntryId: null, isAnotherBook: true },
  );
});

it("adds the latest reading last and keeps the order of books to read", () => {
  const ids = inImportOrder([
    book({ sourceId: "second", status: "ToRead", toReadPosition: 2 }),
    book({ sourceId: "new", finishedOn: "2024-01-01" }),
    book({ sourceId: "first", status: "ToRead", toReadPosition: 1 }),
    book({ sourceId: "undated" }),
    book({ sourceId: "year", finishedYear: 2020 }),
    book({ sourceId: "old", finishedOn: "2019-01-01" }),
    book({ sourceId: "open", status: "Reading" }),
  ]).map(({ sourceId }) => sourceId);
  expect(ids).toEqual([
    "undated",
    "old",
    "year",
    "new",
    "open",
    "first",
    "second",
  ]);
});

it("keeps requests small by rows and by text", () => {
  const row = (letters: number) => {
    const made = toRow(
      book({ notes: ["x".repeat(letters)] }),
      answers,
      undefined,
      undefined,
    );
    if (made === null) throw new Error("no row");
    return made;
  };
  const sizes = (parts: ReturnType<typeof inParts>) =>
    parts.map((part) => part.length);
  expect(sizes(inParts([row(1), row(1), row(1)], 2))).toEqual([2, 1]);
  expect(sizes(inParts([row(60), row(60), row(200), row(1)], 9, 100))).toEqual([
    1, 1, 1, 1,
  ]);
  expect(inParts([], 9)).toEqual([]);
});

it("sorts books into groups", () => {
  expect(groupOf("here", found({}))).toBe("new");
  expect(groupOf("here", found({ status: "Existing" }))).toBe("here");
  expect(groupOf("here", found({ status: "Doubtful" }))).toBe("unsure");
  expect(groupOf("here", found({ status: "Invalid" }))).toBe("left");
  expect(groupOf("skip", found({}))).toBe("left");
});
