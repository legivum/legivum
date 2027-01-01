import { compare, json, limitOf, pageOf, type Call, type Route } from "./http";
import type { LocalData, Schemas, StoredBook } from "./localData";
import { InvalidRequest, isId, optionalIsbn } from "./rules";
import { foldQuery, foldText } from "./searchKey";

const STATUSES = ["NotStarted", "Reading", "Paused", "Completed", "Abandoned"];
const MAXIMUM_SUGGESTIONS = 8;

/** What was typed, trimmed; nothing at all shows every book. */
function typed(value: string | null, optional: boolean, invalid: string) {
  const text = value?.trim() ?? "";
  const length = Array.from(text).length;
  if (
    (length === 0 && !optional) ||
    length === 1 ||
    length > 100 ||
    /[\r\n\0]/u.test(text)
  )
    throw new InvalidRequest(invalid);
  return text;
}

// "Kemal, Yaşar" is how catalogues write a name, so punctuation around a word
// is dropped. A query of nothing else is searched as it is.
function wordsOf(text: string): string[] {
  const parts = foldQuery(text).split(/\s+/u).filter(Boolean);
  const trimmed = parts
    .map((word) => word.replaceAll(/^\p{P}+|\p{P}+$/gu, ""))
    .filter(Boolean);
  return trimmed.length === 0 ? parts : trimmed;
}

function asIsbn(text: string): string | null {
  try {
    return optionalIsbn(text);
  } catch {
    return null;
  }
}

export function searchRoutes(data: LocalData): readonly Route[] {
  const readingOf = (book: StoredBook) => {
    const reading = data
      .all("reading")
      .find(({ workId }) => workId === book.edition.workId);
    const kept = reading?.attempts.filter(
      ({ trashedAt }) => trashedAt === null,
    );
    const [latest] = [...(kept ?? [])].sort(
      (a, b) => compare(b.createdAt, a.createdAt) || compare(b.id, a.id),
    );
    return {
      readingId: reading?.id ?? null,
      readingStatus: latest?.status ?? null,
      hasCompleted: kept?.some(({ status }) => status === "Completed") ?? false,
    };
  };

  const books = (call: Call) => {
    const { query } = call;
    const text = typed(query.get("query"), true, "search.query_invalid");
    const libraryId = query.get("libraryId");
    const locationId = query.get("locationId");
    const state = (query.get("state") ?? "Active").toLowerCase();
    const sort = (query.get("sort") ?? "newest").toLowerCase();
    const wanted = query.get("readingStatus")?.toLowerCase().split(",");
    const known = STATUSES.map((status) => status.toLowerCase());
    if (
      (libraryId !== null && !isId(libraryId)) ||
      (locationId !== null && !isId(locationId))
    )
      throw new InvalidRequest("http.status_400");
    if (
      !["active", "archived"].includes(state) ||
      !["newest", "title"].includes(sort) ||
      (wanted !== undefined &&
        (!wanted.every((status) => known.includes(status)) ||
          new Set(wanted).size !== wanted.length))
    )
      throw new InvalidRequest("search.filter_invalid");
    const limit = limitOf(call, 20, 50, "search.limit_invalid");
    const isbn = asIsbn(text);
    const words = wordsOf(text);
    const found = data.all("book").flatMap((book) => {
      const { edition } = book;
      if (
        book.state.toLowerCase() !== state ||
        (libraryId !== null && book.libraryId !== libraryId) ||
        (locationId !== null && book.locationId !== locationId)
      )
        return [];
      if (isbn !== null) {
        if (edition.isbn !== isbn) return [];
      } else if (words.length > 0) {
        // Each word may stand in a title or a name of its own.
        const places = [
          edition.title,
          edition.originalTitle ?? "",
          ...edition.authors,
          ...edition.translators,
        ].map(foldText);
        if (
          !words.every((word) => places.some((place) => place.includes(word)))
        )
          return [];
      }
      const reading = readingOf(book);
      const status = (reading.readingStatus ?? "NotStarted").toLowerCase();
      return wanted === undefined || wanted.includes(status)
        ? [{ book, reading }]
        : [];
    });
    const page = pageOf({
      call,
      limit,
      invalidCursor: "search.cursor_invalid",
      items: found,
      descending: sort === "newest",
      keyOf: ({ book }) =>
        sort === "newest"
          ? [book.createdAt, book.id]
          : [foldText(book.edition.title), book.id],
    });
    return json({
      items: page.items.map(({ book, reading }) => {
        const { edition } = book;
        return {
          copyId: book.id,
          catalogEntryId: edition.catalogEntryId,
          editionId: edition.editionId,
          workId: edition.workId,
          title: edition.title,
          subtitle: edition.subtitle,
          isbn: edition.isbn,
          format: edition.format,
          medium: book.medium,
          copyState: book.state,
          hideFromPublic: book.hideFromPublic,
          libraryId: book.libraryId,
          libraryName: data.get("library", book.libraryId)?.name ?? "",
          locationId: book.locationId,
          locationName: data.get("location", book.locationId)?.name ?? null,
          authors: edition.authors,
          translators: edition.translators,
          ...reading,
          createdAt: book.createdAt,
          coverDesign: data.coverOf(book)?.design ?? null,
        };
      }),
      nextCursor: page.nextCursor,
      // Counted once, for the first page; later pages keep it.
      totalCount: query.has("cursor") ? null : found.length,
    } satisfies Schemas["BookSearchResponse"]);
  };

  const suggestions = ({ query }: Call) => {
    const invalid = "search.metadata_suggestion_invalid";
    const text = foldQuery(typed(query.get("query"), false, invalid));
    const kind = query.get("kind")?.toLowerCase();
    const namesOf = ({ edition }: StoredBook): readonly (string | null)[] =>
      kind === "authors"
        ? edition.authors
        : kind === "translators"
          ? edition.translators
          : [edition.publisher];
    if (!["authors", "translators", "publishers"].includes(kind ?? ""))
      throw new InvalidRequest(invalid);
    const names = new Set(
      data
        .all("book")
        .filter(({ state }) => state === "Active")
        .flatMap(namesOf)
        .filter((name) => name !== null && foldText(name).startsWith(text)),
    ) as ReadonlySet<string>;
    return json({
      items: [...names]
        .sort((a, b) => compare(foldText(a), foldText(b)) || compare(a, b))
        .slice(0, MAXIMUM_SUGGESTIONS),
    } satisfies Schemas["MetadataSuggestionResponse"]);
  };

  return [
    { method: "GET", path: "/search/books", answer: books },
    {
      method: "GET",
      path: "/search/metadata-suggestions",
      answer: suggestions,
    },
  ];
}
