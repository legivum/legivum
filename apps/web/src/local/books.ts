import {
  bodyOf,
  json,
  limitOf,
  pageOf,
  problem,
  type Call,
  type Route,
} from "./http";
import { libraryMissing } from "./libraries";
import type { Edition, LocalData, Schemas, StoredBook } from "./localData";
import { placeMissing } from "./places";
import {
  InvalidRequest,
  isId,
  names,
  oneOf,
  optionalDay,
  optionalIsbn,
  optionalLanguage,
  optionalLine,
  optionalNumber,
  optionalText,
  requiredLine,
  revision,
} from "./rules";
import { foldText } from "./searchKey";

const BINDINGS = [
  "Paperback",
  "Hardcover",
  "HardcoverWithJacket",
  "Leather",
  "Spiral",
] as const;

const copyMissing = () => problem(404, "libraries.copy_not_found");
const entryMissing = () => problem(404, "catalog.entry_not_found");

type EditionDetails = Omit<
  Edition,
  "catalogEntryId" | "editionId" | "workId" | "revision"
>;

/** What is known about an edition, checked and written the server's way. */
function editionOf(
  body: Omit<Schemas["UpdateBookMetadataRequest"], "expectedRevision">,
  format: Edition["format"],
): EditionDetails {
  const edition = {
    title: requiredLine(body.title, 500),
    titleLanguage: optionalLanguage(body.titleLanguage),
    originalTitle: optionalLine(body.originalTitle, 500),
    originalTitleLanguage: optionalLanguage(body.originalTitleLanguage),
    subtitle: optionalLine(body.subtitle, 500),
    editionLanguage: optionalLanguage(body.editionLanguage),
    publisher: optionalLine(body.publisher, 300),
    publicationPlace: optionalLine(body.publicationPlace, 200),
    publicationYear: optionalNumber(body.publicationYear, 1, 9999),
    editionNumber: optionalNumber(body.editionNumber, 1, 1_000_000),
    editionStatement: optionalLine(body.editionStatement, 120),
    isbn: optionalIsbn(body.isbn),
    pageCount: optionalNumber(body.pageCount, 1, 10_000_000),
    durationSeconds: optionalNumber(body.durationSeconds, 1, 10_000_000),
    authors: names(body.authors),
    translators: names(body.translators),
    format,
    seriesTitle: optionalLine(body.seriesTitle, 300),
    seriesNumber: optionalLine(body.seriesNumber, 40),
    heightMillimetres: optionalNumber(body.heightMillimetres, 20, 2000),
  };
  if (
    (edition.originalTitle === null &&
      edition.originalTitleLanguage !== null) ||
    (edition.seriesTitle === null && edition.seriesNumber !== null) ||
    (format !== "Audiobook" && edition.durationSeconds !== null)
  )
    throw new InvalidRequest();
  return edition;
}

/** What is known about the copy itself. */
function copyOf(
  body: Omit<Schemas["UpdateCopyRequest"], "expectedRevision">,
  format: string,
) {
  const binding =
    body.binding === null || body.binding === undefined || body.binding === ""
      ? null
      : oneOf(body.binding, BINDINGS);
  if (binding !== null && format !== "Print") throw new InvalidRequest();
  return {
    binding,
    condition: optionalLine(body.condition, 120),
    acquiredOn: optionalDay(body.acquiredOn),
    acquisitionSource: optionalLine(body.acquisitionSource, 200),
    note: optionalText(body.note, 2000),
  };
}

// A leading 0 or 1 puts books without the value last.
const SORT_KEYS: Readonly<Record<string, (edition: Edition) => string>> = {
  Title: () => "",
  // By surname, taken to be the last word of the name.
  Author: ({ authors: [author] }) => {
    if (author === undefined) return "1";
    const name = foldText(author);
    return `0${name.replace(/^.*\s/u, "")} ${name}`;
  },
  Publisher: ({ publisher }) =>
    publisher === null ? "1" : `0${foldText(publisher)}`,
  Year: ({ publicationYear: year }) =>
    year === null
      ? "1"
      : `0${(9999 - Number(year)).toString().padStart(4, "0")}`,
  // 2 before 10, and books without a number after them.
  Series: ({ seriesTitle, seriesNumber }) => {
    if (seriesTitle === null || seriesTitle === undefined) return "1";
    const number = /\d+/u.exec(seriesNumber ?? "")?.[0].slice(0, 9);
    return `0${foldText(seriesTitle)} ${(number ?? "999999999").padStart(9, "0")} ${seriesNumber ?? ""}`;
  },
};

export function bookRoutes(data: LocalData): readonly Route[] {
  const list = (call: Call) => {
    const { path, query } = call;
    const limit = limitOf(call, 20, 50, "libraries.book_limit_invalid");
    const sort = query.get("sort") ?? "Newest";
    const sortKey = SORT_KEYS[sort];
    if (sort !== "Newest" && sortKey === undefined)
      throw new InvalidRequest("libraries.book_sort_invalid");
    const state = (query.get("state") ?? "Active").toLowerCase();
    if (state !== "active" && state !== "archived")
      throw new InvalidRequest("libraries.book_state_invalid");
    if (data.get("library", path.library) === undefined)
      return libraryMissing();
    const page = pageOf({
      call,
      limit,
      invalidCursor: "libraries.book_cursor_invalid",
      // There are no categories without a server, so no book is in one.
      items: query.has("category")
        ? []
        : data
            .booksOf(path.library)
            .filter((book) => book.state.toLowerCase() === state),
      descending: sortKey === undefined,
      keyOf: (book) =>
        sortKey === undefined
          ? [book.createdAt, book.id]
          : [sortKey(book.edition), foldText(book.edition.title), book.id],
    });
    return json({
      items: page.items.map(item),
      nextCursor: page.nextCursor,
    } satisfies Schemas["BookListResponse"]);
  };

  const item = (book: StoredBook): Schemas["BookListItemResponse"] => {
    const { edition } = book;
    const cover = data.coverOf(book);
    const spine = cover?.spine ?? null;
    const plain =
      cover === undefined ||
      (cover.design === null && cover.front === null && spine === null);
    return {
      id: book.id,
      catalogEntryId: edition.catalogEntryId,
      workId: edition.workId,
      title: edition.title,
      subtitle: edition.subtitle,
      isbn: edition.isbn,
      format: edition.format,
      medium: book.medium,
      scope: "Library",
      sharedEditionId: null,
      authors: edition.authors,
      translators: edition.translators,
      state: book.state,
      hideFromPublic: book.hideFromPublic,
      canEditMetadata: true,
      revision: book.revision,
      createdAt: book.createdAt,
      pageCount: edition.pageCount,
      durationSeconds: edition.durationSeconds,
      coverDesign: cover?.design ?? null,
      publicationYear: edition.publicationYear,
      spineAspect:
        spine === null
          ? null
          : Math.round((spine.width / spine.height) * 1000) / 1000,
      hasCover: (cover?.front ?? null) !== null,
      coverRevision: plain ? null : cover.revision,
      heightMillimetres: edition.heightMillimetres ?? null,
    };
  };

  const add = async (call: Call) => {
    const libraryId = call.path.library ?? "";
    const body = await bodyOf<Schemas["AddBookRequest"]>(call);
    const format = oneOf(body.format, ["Print", "EBook", "Audiobook"]);
    const medium = oneOf(body.copyMedium, ["Physical", "Digital"]);
    if (
      (format === "Print" && medium !== "Physical") ||
      (format === "EBook" && medium !== "Digital")
    )
      throw new InvalidRequest();
    const edition = editionOf(body, format);
    const copy = {
      medium,
      hideFromPublic: body.hideFromPublic,
      locationId: body.locationId ?? null,
      ...copyOf(body, format),
    };
    if (data.get("library", libraryId) === undefined) return libraryMissing();
    if (copy.locationId !== null && medium !== "Physical")
      return problem(400, "libraries.location_medium_conflict");
    const answer = (book: StoredBook, status: number) =>
      json(
        {
          id: book.id,
          libraryId,
          catalogEntryId: book.edition.catalogEntryId,
          format: book.edition.format,
          medium: book.medium,
          state: book.state,
          hideFromPublic: book.hideFromPublic,
          createdAt: book.createdAt,
        } satisfies Omit<Schemas["BookCopyResponse"], "state"> & {
          readonly state: string;
        },
        status,
      );
    const replay = data.replay(call, { libraryId, edition, copy });
    if (!replay.same) return problem(409, "libraries.idempotency_conflict");
    const known = data.get("book", replay.result);
    if (known !== undefined) return answer(known, 200);
    if (
      copy.locationId !== null &&
      data.get("location", copy.locationId)?.libraryId !== libraryId
    )
      return placeMissing();
    const time = data.time();
    const book: StoredBook = {
      id: data.newId(),
      libraryId,
      ...copy,
      state: "Active",
      archivedAt: null,
      revision: 1,
      createdAt: time,
      updatedAt: time,
      edition: {
        catalogEntryId: data.newId(),
        editionId: data.newId(),
        workId: data.newId(),
        revision: 1,
        ...edition,
      },
    };
    await data.save([data.put("book", book), replay.done(book.id)]);
    return answer(book, 201);
  };

  const copyAnswer = (book: StoredBook) => {
    const { edition } = book;
    const place = data.get("location", book.locationId);
    return json({
      id: book.id,
      libraryId: book.libraryId,
      medium: book.medium,
      state: book.state,
      binding: book.binding,
      condition: book.condition,
      acquiredOn: book.acquiredOn,
      acquisitionSource: book.acquisitionSource,
      note: book.note,
      hideFromPublic: book.hideFromPublic,
      revision: book.revision,
      createdAt: book.createdAt,
      updatedAt: book.updatedAt,
      catalogEntryId: edition.catalogEntryId,
      title: edition.title,
      subtitle: edition.subtitle,
      isbn: edition.isbn,
      format: edition.format,
      location:
        place === undefined
          ? null
          : {
              id: place.id,
              name: place.name,
              type: place.type,
              depth: place.depth,
            },
      canEdit: true,
      authors: edition.authors,
      translators: edition.translators,
      coverDesign: data.coverOf(book)?.design ?? null,
      edition,
    } satisfies Schemas["CopyDetailResponse"]);
  };

  const bookOfCopy = ({ path }: Call) => {
    const book = data.get("book", path.copy);
    return book?.libraryId === path.library ? book : undefined;
  };

  const copy = (call: Call) => {
    const book = bookOfCopy(call);
    return book === undefined ? copyMissing() : copyAnswer(book);
  };

  const changedMeanwhile = () =>
    problem(409, "libraries.copy_revision_conflict");
  const wrongState = () => problem(409, "libraries.copy_state_conflict");

  const changeCopy = async (call: Call) => {
    const body = await bodyOf<Schemas["UpdateCopyRequest"]>(call);
    const expected = revision(body.expectedRevision);
    const locationId = body.locationId ?? null;
    if (locationId !== null && !isId(locationId)) throw new InvalidRequest();
    const book = bookOfCopy(call);
    if (book === undefined) return copyMissing();
    if (book.revision !== expected) return changedMeanwhile();
    if (
      locationId !== null &&
      data.get("location", locationId)?.libraryId !== book.libraryId
    )
      return placeMissing();
    const details = {
      locationId,
      ...copyOf(
        { ...body, binding: body.binding ?? book.binding },
        book.edition.format,
      ),
      hideFromPublic: body.hideFromPublic ?? book.hideFromPublic,
    };
    if (book.state !== "Active") return wrongState();
    if (locationId !== null && book.medium !== "Physical")
      throw new InvalidRequest();
    const changed = { ...book, ...details };
    if (JSON.stringify(changed) === JSON.stringify(book))
      return copyAnswer(book);
    return keep(changed);
  };

  const keep = async (changed: StoredBook) => {
    const book = {
      ...changed,
      revision: changed.revision + 1,
      updatedAt: data.time(changed.updatedAt),
    };
    await data.save([data.put("book", book)]);
    return copyAnswer(book);
  };

  const changeState = async (call: Call, state: StoredBook["state"]) => {
    const body = await bodyOf<Schemas["CopyLifecycleRequest"]>(call);
    const expected = revision(body.expectedRevision);
    const book = bookOfCopy(call);
    if (book === undefined) return copyMissing();
    if (book.revision !== expected) return changedMeanwhile();
    if (book.state === state) return wrongState();
    return keep({
      ...book,
      state,
      archivedAt: state === "Archived" ? data.time(book.updatedAt) : null,
    });
  };

  const edition = (call: Call) => {
    const book = data.bookOfEntry(call);
    return book === undefined
      ? entryMissing()
      : json(book.edition satisfies Schemas["BookMetadataResponse"]);
  };

  const changeEdition = async (call: Call) => {
    const body = await bodyOf<Schemas["UpdateBookMetadataRequest"]>(call);
    const expected = revision(body.expectedRevision);
    const book = data.bookOfEntry(call);
    if (book === undefined) return entryMissing();
    const details = editionOf(body, book.edition.format);
    if (book.edition.revision !== expected)
      return problem(409, "catalog.metadata_revision_conflict");
    const changed = {
      ...book.edition,
      ...details,
      revision: book.edition.revision + 1,
    };
    await data.save([data.put("book", { ...book, edition: changed })]);
    return json(changed satisfies Schemas["BookMetadataResponse"]);
  };

  const books = "/libraries/:library/books";
  const entry = "/libraries/:library/catalog-entries/:entry";
  const one = "/libraries/:library/copies/:copy";
  const invalidBook = "libraries.book_invalid";
  const invalidCopy = "libraries.copy_invalid";
  return [
    { method: "GET", path: books, answer: list },
    { method: "POST", path: books, invalid: invalidBook, answer: add },
    { method: "GET", path: entry, answer: edition },
    { method: "PUT", path: entry, invalid: invalidBook, answer: changeEdition },
    { method: "GET", path: one, answer: copy },
    { method: "PUT", path: one, invalid: invalidCopy, answer: changeCopy },
    {
      method: "POST",
      path: `${one}/archive`,
      invalid: invalidCopy,
      answer: (call) => changeState(call, "Archived"),
    },
    {
      method: "POST",
      path: `${one}/restore`,
      invalid: invalidCopy,
      answer: (call) => changeState(call, "Active"),
    },
  ];
}
