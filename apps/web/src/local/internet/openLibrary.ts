import { anySignal } from "../../shared/platform/anySignal";
import {
  canonicalIsbn,
  type Ask,
  type BookCandidate,
  type BookSource,
  type EditionRecord,
  type SourceAnswer,
} from "./bookSource";
import {
  comparedWords,
  coverage,
  fold,
  searchWords,
  similar,
} from "./bookText";
import { MINIMUM_TITLE_COVERAGE } from "./bookMatch";

// The server's OpenLibraryIsbnMetadataProvider: the same questions, and the
// same reading of the answers. test/openLibraryCases.json keeps them equal.
const MAXIMUM_BOOK_BYTES = 64 * 1024;
const MAXIMUM_SEARCH_BYTES = 128 * 1024;
const LOOKUP_TIME_MS = 15_000;
// Somebody is standing with a book in hand.
const SEARCH_TIME_MS = 10_000;
const MAXIMUM_WORDS_OF_ONE_BOOK = 6;
const SEARCH_FIELDS =
  "key,title,author_name,editions,editions.key,editions.title,editions.subtitle,editions.isbn," +
  "editions.publisher,editions.publish_date,editions.language";
const ISBN_FIELDS =
  "title,subtitle,author_name,publisher,first_publish_year," +
  "number_of_pages_median,isbn,language";

const bookUrl = (isbn: string) => `https://openlibrary.org/isbn/${isbn}`;

export function openLibrary(ask: Ask): BookSource {
  /** `null` when it failed, or did not answer in time. */
  const within = async <T>(
    time: number,
    signal: AbortSignal,
    work: (limited: AbortSignal) => Promise<T>,
  ): Promise<T | null> => {
    try {
      return await work(anySignal([signal, AbortSignal.timeout(time)]));
    } catch {
      signal.throwIfAborted();
      return null;
    }
  };

  const search = async (query: string, signal: AbortSignal) => {
    const answer = await ask(
      `/search.json?q=${escape(query)}&fields=${SEARCH_FIELDS}&lang=tr&limit=10`,
      signal,
    );
    if (!isSuccess(answer)) throw new Error("No usable answer.");
    return documentsOf(answer, textMatch)
      .slice(0, 10)
      .flatMap((document) => candidateOf(document) ?? []);
  };

  const searchIsbn = async (isbn: string, signal: AbortSignal) => {
    const answer = await ask(
      `/search.json?isbn=${escape(isbn)}&fields=${ISBN_FIELDS}&limit=10`,
      signal,
    );
    if (answer.status === 404) return "not-found";
    if (!isSuccess(answer)) return "unavailable";
    const document = documentsOf(answer, isbnMatch)
      .slice(0, 10)
      .find((found) => hasIsbn(found?.isbns ?? null, isbn));
    if (document === undefined || document === null) return "not-found";
    const title = clean(document.title, 500);
    return title === null
      ? "unavailable"
      : ({
          title,
          subtitle: clean(document.subtitle, 500),
          authors: cleanAll(document.authors),
          publisher: clean(document.publishers?.[0], 300),
          publicationPlace: null,
          publicationYear: between(document.firstYear, 9999),
          pageCount: between(document.pages, 10_000_000),
          language: clean(document.languages?.[0], 30),
        } satisfies EditionRecord);
  };

  const editionOf = async (isbn: string, signal: AbortSignal) => {
    let answer = await ask(`/isbn/${escape(isbn)}.json`, signal);
    if (answer.status === 404) return searchIsbn(isbn, signal);
    if (answer.status === 302) {
      const path = editionPath(answer.location);
      if (path === null) return "unavailable";
      answer = await ask(path, signal);
    }
    if (!isSuccess(answer)) return "unavailable";
    const edition = editionBook(parse(answer, MAXIMUM_BOOK_BYTES));
    if (
      edition === null ||
      !hasIsbn([...(edition.isbn13 ?? []), ...(edition.isbn10 ?? [])], isbn)
    )
      return searchIsbn(isbn, signal);
    const title = clean(edition.title, 500);
    if (title === null) return "unavailable";
    // This record often has only the keys of its authors; the search knows
    // their names. Without it the edition is still worth having.
    const names = await searchIsbn(isbn, signal);
    const found = typeof names === "string" ? null : names;
    return {
      title,
      subtitle: clean(edition.subtitle, 500) ?? found?.subtitle ?? null,
      authors: found?.authors ?? [],
      publisher: clean(edition.publishers?.[0], 300),
      publicationPlace: clean(edition.places?.[0], 200),
      publicationYear: yearIn(edition.published),
      pageCount: between(edition.pages, 10_000_000),
      language: found?.language ?? null,
    } satisfies EditionRecord;
  };

  const lookUp = async (isbn: string, signal: AbortSignal) => {
    const answer = await ask(
      `/api/books?bibkeys=${escape(`ISBN:${isbn}`)}&jscmd=data&format=json`,
      signal,
    );
    if (answer.status === 404) return editionOf(isbn, signal);
    if (!isSuccess(answer)) return "unavailable";
    const books = object(parse(answer, MAXIMUM_BOOK_BYTES));
    const known = Object.fromEntries(
      Object.entries(books ?? {}).map(([key, book]) => [key, dataBook(book)]),
    );
    const key = `ISBN:${isbn}`;
    if (!(key in known)) return editionOf(isbn, signal);
    const book = known[key] ?? null;
    const title = clean(book?.title, 500);
    return book === null || title === null
      ? "unavailable"
      : ({
          title,
          subtitle: clean(book.subtitle, 500),
          authors: cleanAll(book.authors),
          publisher: clean(book.publishers?.[0], 300),
          publicationPlace: clean(book.places?.[0], 200),
          publicationYear: yearIn(book.published),
          pageCount: between(book.pages, 10_000_000),
          language: null,
        } satisfies EditionRecord);
  };

  return {
    name: "OpenLibrary",

    byIsbn: async (isbn, signal) => {
      const found = await within(LOOKUP_TIME_MS, signal, (limited) =>
        lookUp(isbn, limited),
      );
      return found === null || typeof found === "string"
        ? (found ?? "unavailable")
        : { record: found, url: bookUrl(isbn) };
    },

    // Any of the words may match; Open Library puts the best matches first and
    // picks the edition closest to the query, preferring Turkish ones.
    byWords: async (words, signal) => {
      // Letters and digits only, so no word can act as query syntax.
      const folded = words.map(fold);
      const limited = anySignal([signal, AbortSignal.timeout(SEARCH_TIME_MS)]);
      const attempt = async (query: string) => {
        try {
          return await search(query, limited);
        } catch {
          signal.throwIfAborted();
          return null;
        }
      };
      const likely = await attempt(likelyBooks(folded));
      // Failing already: another question would only take longer.
      if (likely === null) return "unavailable";
      if (
        folded.length === 1 ||
        likely.some((candidate) => isTitleSeen(folded, candidate))
      )
        return likely;
      const author = authorSeen(folded, likely);
      if (author !== undefined) return (await attempt(author)) ?? likely;
      // Perhaps a misread title without its author.
      return (await attempt(folded.join(" OR "))) ?? "unavailable";
    },
  };
}

// Asking for any of the words makes Open Library rank every book that holds one
// of them, and with common English words it gives up before it is done. A book
// with one word in its title and one in its author's name is far rarer, and
// still found when the other words were misread.
function likelyBooks(words: readonly string[]): string {
  const all = words.join(" AND ");
  if (words.length === 1) return all;
  const any = words.join(" OR ");
  const titleAndAuthor = `alternative_title:(${any}) AND author_name:(${any})`;
  // Finds a title typed without its author. Long cover text always holds words
  // that belong to no book, so there it would only cost time.
  return words.length <= MAXIMUM_WORDS_OF_ONE_BOOK
    ? `(${titleAndAuthor}) OR (${all})`
    : titleAndAuthor;
}

// A book named after its author says only that the author was legible.
function isTitleSeen(
  words: readonly string[],
  candidate: BookCandidate,
): boolean {
  const title = searchWords(candidate.title);
  const author = comparedWords(candidate.authors.join(" "));
  return (
    coverage(words, title.join(" ")) >= MINIMUM_TITLE_COVERAGE &&
    title.some((word) => !author.includes(fold(word)))
  );
}

// When every word belongs to one author's name, asks for that author's books
// with the name spelled as Open Library spells it.
function authorSeen(
  words: readonly string[],
  candidates: readonly BookCandidate[],
): string | undefined {
  const name = candidates
    .flatMap(({ authors }) => authors)
    .map((author) => searchWords(author).map(fold))
    .find((parts) =>
      words.every((word) => parts.some((part) => similar(word, part))),
    );
  return name === undefined ? undefined : `author_name:(${name.join(" AND ")})`;
}

function candidateOf(
  document: ReturnType<typeof textMatch>,
): BookCandidate | null {
  if (document === null) return null;
  const edition = document.editions?.[0] ?? null;
  const title = clean(edition?.title, 500) ?? clean(document.title, 500);
  if (title === null) return null;
  const isbns = (edition?.isbns ?? []).flatMap(
    (value) => canonicalIsbn(value) ?? [],
  );
  const isbn = isbns.find(({ length }) => length === 13) ?? isbns[0] ?? null;
  return {
    isbn,
    title: title.replace(/[. ]+$/u, ""),
    subtitle: clean(edition?.subtitle, 500),
    editionLanguage: clean(edition?.languages?.[0], 30),
    publisher: clean(edition?.publishers?.[0], 300),
    publicationPlace: null,
    publicationYear: yearIn(edition?.published?.[0]),
    pageCount: null,
    editionNumber: null,
    editionStatement: null,
    authors: cleanAll(document.authors),
    translators: [],
    format: "Print",
    sharedEditionId: null,
    provider: "OpenLibrary",
    sourceUrl: isbn === null ? null : bookUrl(isbn),
    seriesTitle: null,
    seriesNumber: null,
    heightMillimetres: null,
  };
}

/** The one place a number may lead to, and only there. */
function editionPath(location: string | null): string | null {
  if (location === null || !URL.canParse(location)) return null;
  const url = new URL(location);
  return url.origin === "https://openlibrary.org" &&
    url.username === "" &&
    url.password === "" &&
    url.search === "" &&
    url.hash === "" &&
    /^\/books\/OL[0-9]+M\.json$/u.test(url.pathname)
    ? url.pathname
    : null;
}

const hasIsbn = (
  values: readonly (string | null)[] | null,
  isbn: string,
): boolean => (values ?? []).some((value) => canonicalIsbn(value) === isbn);

const isSuccess = ({ status }: SourceAnswer) => status >= 200 && status <= 299;

const escape = (text: string) =>
  encodeURIComponent(text).replaceAll(
    /[!'()*]/gu,
    (sign) => `%${sign.charCodeAt(0).toString(16).toUpperCase()}`,
  );

// Reading what came. A value of another kind than agreed means that the service
// changed: the whole answer is refused, as on the server.

function parse({ body }: SourceAnswer, maximumBytes: number): unknown {
  if (new TextEncoder().encode(body).length > maximumBytes)
    throw new Error("The answer is too long.");
  return JSON.parse(body) as unknown;
}

const refuse = (): never => {
  throw new Error("The answer has another shape.");
};

const object = (value: unknown): Readonly<Record<string, unknown>> | null =>
  value === null || value === undefined
    ? null
    : typeof value === "object" && !Array.isArray(value)
      ? (value as Readonly<Record<string, unknown>>)
      : refuse();

const line = (value: unknown): string | null =>
  value === null || value === undefined
    ? null
    : typeof value === "string"
      ? value
      : refuse();

const whole = (value: unknown): number | null =>
  value === null || value === undefined
    ? null
    : typeof value === "number" && (value | 0) === value
      ? value
      : refuse();

const list = <T>(
  value: unknown,
  item: (value: unknown) => T,
): readonly T[] | null =>
  value === null || value === undefined
    ? null
    : Array.isArray(value)
      ? value.map(item)
      : refuse();

const lines = (value: unknown) => list(value, line);
const named = (value: unknown) =>
  list(value, (item) => line(object(item)?.name));

/** Reads the parts of an object at once, so that a wrong one is noticed. */
const shape =
  <T>(read: (from: Readonly<Record<string, unknown>>) => T) =>
  (value: unknown): T | null => {
    const from = object(value);
    return from === null ? null : read(from);
  };

const dataBook = shape((from) => ({
  title: line(from.title),
  subtitle: line(from.subtitle),
  authors: named(from.authors),
  publishers: named(from.publishers),
  places: named(from.publish_places),
  published: line(from.publish_date),
  pages: whole(from.number_of_pages),
}));

const editionBook = shape((from) => ({
  title: line(from.title),
  subtitle: line(from.subtitle),
  publishers: lines(from.publishers),
  places: lines(from.publish_places),
  published: line(from.publish_date),
  pages: whole(from.number_of_pages),
  isbn13: lines(from.isbn_13),
  isbn10: lines(from.isbn_10),
}));

const isbnMatch = shape((from) => ({
  title: line(from.title),
  subtitle: line(from.subtitle),
  authors: lines(from.author_name),
  publishers: lines(from.publisher),
  firstYear: whole(from.first_publish_year),
  pages: whole(from.number_of_pages_median),
  isbns: lines(from.isbn),
  languages: lines(from.language),
}));

const textMatch = shape((from) => ({
  title: line(from.title),
  authors: lines(from.author_name),
  editions: list(
    object(from.editions)?.docs,
    shape((edition) => ({
      title: line(edition.title),
      subtitle: line(edition.subtitle),
      isbns: lines(edition.isbn),
      publishers: lines(edition.publisher),
      published: lines(edition.publish_date),
      languages: lines(edition.language),
    })),
  ),
}));

const documentsOf = <T>(
  answer: SourceAnswer,
  read: (value: unknown) => T,
): readonly T[] =>
  list(object(parse(answer, MAXIMUM_SEARCH_BYTES))?.docs, read) ?? [];

const between = (value: number | null, maximum: number) =>
  value !== null && value >= 1 && value <= maximum ? value : null;

/** The last four digits in a row that can be a year. */
function yearIn(value: string | null | undefined): number | null {
  for (let index = (value?.length ?? 0) - 4; index >= 0; index -= 1) {
    const part = value?.slice(index, index + 4) ?? "";
    if (/^[0-9]{4}$/u.test(part) && part !== "0000") return Number(part);
  }
  return null;
}

function clean(
  value: string | null | undefined,
  maximum: number,
): string | null {
  // What .NET trims; a browser counts a few signs differently.
  const text = value?.replaceAll(
    /^[\t-\r\u0085\p{Z}]+|[\t-\r\u0085\p{Z}]+$/gu,
    "",
  );
  return text === undefined ||
    text === "" ||
    text.length > maximum ||
    /[\r\n\0]/u.test(text)
    ? null
    : text;
}

const cleanAll = (values: readonly (string | null)[] | null) =>
  (values ?? []).slice(0, 16).flatMap((value) => clean(value, 300) ?? []);
