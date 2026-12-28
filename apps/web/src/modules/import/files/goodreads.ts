import type {
  BookList,
  ListedBook,
  ReadingStatus,
  UnreadableRow,
} from "../bookList";
import { readCsv, type CsvRow } from "./csvReader";
import { canonicalIsbn } from "./isbn";

// The columns are found by name: Goodreads has added and dropped some over the
// years, and nothing promises their order.
const needed = ["Book Id", "Title", "Author", "Exclusive Shelf"] as const;

const statuses = new Map<string, ReadingStatus>([
  ["read", "Finished"],
  ["currently-reading", "Reading"],
  ["to-read", "ToRead"],
  ["did-not-finish", "Abandoned"],
]);

/** What Goodreads writes when nobody has said who the author is. */
const NO_AUTHOR = "Unknown Author";

/** The longest note Legivum keeps in one piece. */
const LONGEST_NOTE = 10_000;
/** What the server accepts, so that a long value does not lose the book. */
const longest = { title: 500, name: 300, sourceId: 100, seriesNumber: 40 };
const MOST_AUTHORS = 16;

/** Null when this is not the file Goodreads exports. */
export function readGoodreads(text: string): BookList | null {
  const { rows, isCutOff } = readCsv(text);
  const [header, ...entries] = rows;
  if (header === undefined) return null;
  const columns = new Map(
    header.cells.map((name, index) => [name.trim().toLowerCase(), index]),
  );
  if (needed.some((name) => !columns.has(name.toLowerCase()))) return null;

  const books = new Map<string, ListedBook>();
  const unreadable: UnreadableRow[] = [];
  for (const row of entries) {
    const cell = (name: string) =>
      row.cells[columns.get(name.toLowerCase()) ?? -1]?.trim() ?? "";
    const refuse = (reason: UnreadableRow["reason"]) =>
      unreadable.push({ line: row.line, text: excerpt(row), reason });
    const sourceId = cell("Book Id");
    if (isCutOff && row === entries.at(-1)) refuse("cut-off");
    else if (cell("Title") === "") refuse("no-title");
    else if (sourceId === "" || sourceId.length > longest.sourceId)
      refuse("no-id");
    else if (books.has(sourceId)) refuse("repeated");
    else books.set(sourceId, readBook(sourceId, row.line, cell));
  }
  return { source: "goodreads", books: [...books.values()], unreadable };
}

function readBook(
  sourceId: string,
  line: number,
  cell: (name: string) => string,
): ListedBook {
  const { title, seriesTitle, seriesNumber } = splitSeries(
    oneLine(cell("Title")),
  );
  const isbn = canonicalIsbn(cell("ISBN13")) ?? canonicalIsbn(cell("ISBN"));
  const hasIsbn = /\d/u.test(cell("ISBN13") + cell("ISBN"));
  const shelf = cell("Exclusive Shelf");
  const status = statuses.get(shelf) ?? null;
  const read = readDate(cell("Date Read"));
  const hasEnded = status === "Finished" || status === "Abandoned";
  const rating = readStars(cell("My Rating"));
  const [author = ""] = names(cell("Author"), "\n");
  return {
    sourceId,
    line,
    title: shorten(title, longest.title),
    authors: author === "" ? [] : [author],
    otherContributors: names(cell("Additional Authors"), ",")
      .filter((name) => name !== author)
      .slice(0, MOST_AUTHORS - 1),
    isbn,
    publisher: shorten(oneLine(cell("Publisher")), longest.name) || null,
    publicationYear: wholeNumber(cell("Year Published"), 9_999),
    pageCount: wholeNumber(cell("Number of Pages"), 10_000_000),
    seriesTitle,
    seriesNumber,
    ...readBinding(cell("Binding")),
    status,
    isOwned: Number(cell("Owned Copies")) > 0,
    // The date is about the end of a reading, whatever else the file holds.
    finishedOn: hasEnded ? read.day : null,
    finishedYear: hasEnded ? read.year : null,
    stars: rating.stars,
    starsInFile: rating.rounded,
    notes: [cell("My Review"), cell("Private Notes")]
      .map(plainText)
      .flatMap(inPieces),
    shelves: [
      ...new Set(
        [shelf, ...cell("Bookshelves").split(",")]
          .map((name) => name.trim())
          .filter((name) => name !== "" && !statuses.has(name)),
      ),
    ],
    toReadPosition: positionOn("to-read", cell("Bookshelves with positions")),
    leftOut: [
      ...(hasIsbn && isbn === null ? (["isbn"] as const) : []),
      ...(hasEnded && read.isUnclear ? (["date"] as const) : []),
      ...(rating.isUnclear ? (["stars"] as const) : []),
    ],
  };
}

// "Gideon the Ninth (The Locked Tomb #1)", in older files "(…, #1)". Without a
// number it may be anything, so it stays in the title.
function splitSeries(text: string) {
  const match =
    /^(?<title>.+?)\s*\((?<series>[^()]*?),?\s*#(?<number>[^()#;]+?)(?:;[^()]*)?\)$/u.exec(
      text,
    );
  const { title, series, number } = match?.groups ?? {};
  if (
    title === undefined ||
    series === undefined ||
    number === undefined ||
    series.trim() === "" ||
    number.length > longest.seriesNumber
  )
    return { title: text, seriesTitle: null, seriesNumber: null };
  return {
    title,
    seriesTitle: shorten(series.trim(), longest.name),
    seriesNumber: number.trim(),
  };
}

type Edition = Pick<ListedBook, "format" | "copyMedium" | "binding">;

function readBinding(text: string): Edition {
  const name = text.toLowerCase();
  const print = (binding: ListedBook["binding"]): Edition => ({
    format: "Print",
    copyMedium: "Physical",
    binding,
  });
  if (/audio|audible|mp3/u.test(name))
    return {
      format: "Audiobook",
      copyMedium: /\bcds?\b|cassette/u.test(name) ? "Physical" : "Digital",
      binding: null,
    };
  if (/kindle|ebook|e-book|nook/u.test(name))
    return { format: "EBook", copyMedium: "Digital", binding: null };
  if (name.includes("hardcover")) return print("Hardcover");
  if (name.includes("paperback")) return print("Paperback");
  if (name.includes("leather")) return print("Leather");
  if (name.includes("spiral")) return print("Spiral");
  return print(null);
}

// Goodreads has quarter stars, Legivum halves: a quarter goes up to the next
// half. A book without a rating has 0.
function readStars(text: string): {
  readonly stars: number | null;
  readonly rounded: number | null;
  readonly isUnclear: boolean;
} {
  // A Turkish spreadsheet writes 3,5.
  const given = Number(text.replace(",", "."));
  if (given === 0) return { stars: null, rounded: null, isUnclear: false };
  if (!(given > 0 && given <= 5))
    return { stars: null, rounded: null, isUnclear: true };
  const stars = Math.max(Math.round(given * 2) / 2, 0.5);
  return { stars, rounded: stars === given ? null : given, isUnclear: false };
}

function names(text: string, separator: string): readonly string[] {
  return text
    .split(separator)
    .map((name) => shorten(oneLine(name), longest.name))
    .filter((name) => name !== "" && name !== NO_AUTHOR);
}

// Goodreads writes 2024/05/17; a spreadsheet may have made it 17.05.2024. An
// order that could be read in two ways, such as 5/7/2024, is not guessed.
function readDate(text: string): {
  readonly day: string | null;
  readonly year: number | null;
  readonly isUnclear: boolean;
} {
  const none = { day: null, year: null, isUnclear: text !== "" };
  const yearOnly = /^(\d{4})(?:[/-]\d{1,2})?$/u.exec(text);
  if (yearOnly !== null) {
    const year = Number(yearOnly[1]);
    return year >= 1900 && year <= new Date().getFullYear()
      ? { day: null, year, isUnclear: false }
      : none;
  }
  const parts =
    /^(?<year>\d{4})[/-](?<month>\d{1,2})[/-](?<day>\d{1,2})$/u.exec(text) ??
    /^(?<day>\d{1,2})\.(?<month>\d{1,2})\.(?<year>\d{4})$/u.exec(text);
  const { year = "", month = "", day = "" } = parts?.groups ?? {};
  const iso = `${year}-${month.padStart(2, "0")}-${day.padStart(2, "0")}`;
  const time = Date.parse(`${iso}T00:00:00Z`);
  // 31 February would quietly become a day in March.
  return Number.isNaN(time) ||
    new Date(time).toISOString().slice(0, 10) !== iso ||
    time > Date.now()
    ? none
    : // Goodreads writes this day when the reader gave only the year.
      iso.endsWith("-01-01")
      ? { day: null, year: Number(year), isUnclear: false }
      : { day: iso, year: null, isUnclear: false };
}

function positionOn(shelf: string, text: string): number | null {
  for (const entry of text.split(",")) {
    const match = /^(.*)\(#(\d+)\)$/u.exec(entry.trim());
    if (match?.[1]?.trim() === shelf) return Number(match[2]);
  }
  return null;
}

/** Reviews hold HTML. The parsed page is never shown and runs nothing. */
function plainText(html: string): string {
  if (!/[<&]/u.test(html)) return html;
  const page = new DOMParser().parseFromString(
    html
      .replaceAll(/<br\s*\/?>/giu, "\n")
      .replaceAll(/<\/(?:p|div|blockquote|li)>/giu, "\n"),
    "text/html",
  );
  return page.body.textContent.trim();
}

function inPieces(text: string): string[] {
  const letters = Array.from(text);
  const pieces: string[] = [];
  while (letters.length > LONGEST_NOTE) {
    const space = letters.lastIndexOf(" ", LONGEST_NOTE - 1);
    pieces.push(
      letters
        .splice(0, space > LONGEST_NOTE / 2 ? space : LONGEST_NOTE)
        .join("")
        .trim(),
    );
  }
  pieces.push(letters.join("").trim());
  return pieces.filter((piece) => piece !== "");
}

function wholeNumber(text: string, most: number): number | null {
  const value = Number(text);
  return text !== "" && Number.isInteger(value) && value > 0 && value <= most
    ? value
    : null;
}

const oneLine = (text: string) => text.replaceAll(/\s+/gu, " ").trim();

const shorten = (text: string, most: number) =>
  Array.from(text).slice(0, most).join("").trim();

const excerpt = (row: CsvRow) =>
  shorten(
    oneLine(row.cells.filter((cell) => /[\p{L}\p{N}]/u.test(cell)).join(", ")),
    80,
  );
