import { createUuidV7 } from "../offline/uuidV7";
import type { components } from "../shared/api/generated/schema";
import type { LocalChange, LocalCollection, LocalStore } from "./localStore";
import { encodePicture } from "./picture";
import {
  InvalidRequest,
  names,
  oneOf,
  optionalIsbn,
  optionalLine,
  optionalNumber,
  optionalText,
  requiredLine,
} from "./rules";

type Schemas = components["schemas"];

export interface LocalProfile {
  readonly id: string;
  readonly createdAt: string;
}

interface StoredLibrary {
  readonly id: string;
  readonly name: string;
  readonly description: string | null;
  readonly isVisibleOnProfile: boolean;
  readonly createdAt: string;
}

type Edition = Omit<Schemas["BookMetadataResponse"], "revision"> & {
  readonly revision: number;
};

/** One copy together with its edition: alone on a phone they never part. */
interface StoredBook {
  readonly id: string;
  readonly libraryId: string;
  readonly medium: "Physical" | "Digital";
  readonly state: "Active" | "Archived";
  readonly hideFromPublic: boolean;
  readonly locationId: string | null;
  readonly binding: string | null;
  readonly condition: string | null;
  readonly acquiredOn: string | null;
  readonly acquisitionSource: string | null;
  readonly note: string | null;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
  readonly edition: Edition;
}

interface StoredPicture {
  readonly name: string;
  readonly width: number;
  readonly height: number;
}

interface StoredCover {
  readonly id: string;
  readonly revision: number;
  readonly design: string | null;
  readonly front: StoredPicture | null;
  readonly spine: StoredPicture | null;
}

/** A request that was carried out, so that sending it again adds nothing. */
interface StoredRequest {
  readonly id: string;
  readonly content: string;
  readonly result: string;
}

interface Stored {
  profile: LocalProfile;
  library: StoredLibrary;
  book: StoredBook;
  location: Schemas["LocationResponse"] & { readonly id: string };
  cover: StoredCover;
  request: StoredRequest;
}

interface Call {
  readonly path: Readonly<Record<string, string>>;
  readonly query: URLSearchParams;
  readonly request: Request;
}

type Handler = (call: Call) => Response | Promise<Response>;

const json = (body: unknown, status = 200) => Response.json(body, { status });
const problem = (status: number, code: string) =>
  new Response(JSON.stringify({ status, code }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });
const notFound = () => problem(404, "not_found");
const conflict = () => problem(409, "conflict");

/**
 * Answers the requests of the app from what is on the phone, with the answers
 * the server would give. The screens do not know the difference.
 */
export class LocalBackend {
  readonly #store: LocalStore;
  readonly #now: () => Date;
  readonly #data: { [K in LocalCollection]: Map<string, Stored[K]> } = {
    profile: new Map(),
    library: new Map(),
    book: new Map(),
    location: new Map(),
    cover: new Map(),
    request: new Map(),
  };
  // One change after the other: each sees what the one before it left.
  #last: Promise<unknown> = Promise.resolve();

  private constructor(store: LocalStore, now: () => Date) {
    this.#store = store;
    this.#now = now;
  }

  static async open(
    store: LocalStore,
    now: () => Date = () => new Date(),
  ): Promise<LocalBackend> {
    const backend = new LocalBackend(store, now);
    for (const { collection, id, body } of await store.load())
      (backend.#data[collection] as Map<string, unknown>).set(
        id,
        JSON.parse(body),
      );
    return backend;
  }

  get profile(): LocalProfile | null {
    return [...this.#data.profile.values()][0] ?? null;
  }

  /** The first start on this phone. */
  async begin(): Promise<LocalProfile> {
    const known = this.profile;
    if (known !== null) return known;
    const profile = { id: createUuidV7(), createdAt: this.#time() };
    await this.#save([this.#put("profile", profile)]);
    return profile;
  }

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    const request = new Request(input, init);
    request.signal.throwIfAborted();
    const url = new URL(request.url);
    for (const [method, pattern, handler] of this.#routes) {
      if (method !== request.method) continue;
      const path = match(pattern, url.pathname);
      if (path === null) continue;
      const answer = () => handler({ path, query: url.searchParams, request });
      try {
        return await (method === "GET" ? answer() : this.#inTurn(answer));
      } catch (error) {
        if (error instanceof InvalidRequest) return problem(400, "invalid");
        throw error;
      }
    }
    // Not part of the trial yet.
    console.warn(`No local answer: ${request.method} ${url.pathname}`);
    return problem(501, "not_on_this_device");
  };

  readonly #routes: readonly (readonly [string, string, Handler])[] = [
    ["GET", "/api/v1/libraries", () => this.#libraries()],
    ["POST", "/api/v1/libraries", (call) => this.#createLibrary(call)],
    ["GET", "/api/v1/libraries/:library", (call) => this.#library(call)],
    ["GET", "/api/v1/libraries/:library/books", (call) => this.#books(call)],
    ["POST", "/api/v1/libraries/:library/books", (call) => this.#addBook(call)],
    [
      "GET",
      "/api/v1/libraries/:library/locations",
      (call) => this.#locations(call),
    ],
    [
      "GET",
      "/api/v1/libraries/:library/copies/:copy",
      (call) => this.#copy(call),
    ],
    [
      "GET",
      "/api/v1/libraries/:library/catalog-entries/:entry",
      (call) => this.#metadata(call),
    ],
    [
      "GET",
      "/api/v1/libraries/:library/catalog-entries/:entry/cover",
      (call) => this.#cover(call),
    ],
    ...(["front", "spine"] as const).flatMap(
      (side): (readonly [string, string, Handler])[] => {
        const path =
          "/api/v1/libraries/:library/catalog-entries/:entry/cover" +
          (side === "spine" ? "/spine" : "");
        return [
          ["PUT", path, (call) => this.#changeCover(call, side)],
          ["DELETE", path, (call) => this.#changeCover(call, side)],
          ["GET", `${path}/content`, (call) => this.#picture(call, side)],
        ];
      },
    ),
    [
      "GET",
      "/api/v1/libraries/:library/categories",
      (call) =>
        this.#data.library.has(call.path.library ?? "")
          ? json({ items: [] })
          : notFound(),
    ],
    [
      "GET",
      "/api/v1/libraries/:library/catalog-entries/:entry/categories",
      () => json({ items: [] }),
    ],
    [
      "GET",
      "/api/v1/works/:work/reading-notes",
      () => json({ items: [] } satisfies Schemas["BookNotesResponse"]),
    ],
    [
      "GET",
      "/api/v1/readings",
      () =>
        json({
          items: [],
          nextCursor: null,
        } satisfies Schemas["ReadingListResponse"]),
    ],
    [
      "GET",
      "/api/v1/reading-sessions",
      () =>
        json({
          active: null,
          items: [],
          nextCursor: null,
        } satisfies Schemas["ReadingSessionListResponse"]),
    ],
    [
      "GET",
      "/api/v1/reading-states",
      ({ query }) =>
        json({
          items: (query.get("workIds") ?? "")
            .split(",")
            .filter(Boolean)
            .map((workId) => ({
              workId,
              readingId: null,
              currentStatus: null,
              hasCompleted: false,
              rating: null,
            })),
        } satisfies Schemas["ReadingStateListResponse"]),
    ],
    ["GET", "/api/v1/search/metadata-suggestions", () => json({ items: [] })],
    [
      "GET",
      "/api/v1/to-read",
      () =>
        json({
          revision: 0,
          items: [],
        } satisfies Schemas["ToReadListResponse"]),
    ],
    [
      "GET",
      "/api/v1/to-read/works",
      () =>
        json({
          works: [],
          recentlyFinished: [],
        } satisfies Schemas["ToReadWorksResponse"]),
    ],
  ];

  #time = () => this.#now().toISOString();

  #inTurn<T>(work: () => T | Promise<T>): Promise<T> {
    const result = this.#last.then(work);
    this.#last = result.catch(() => undefined);
    return result;
  }

  #put<K extends LocalCollection>(
    collection: K,
    value: Stored[K],
  ): LocalChange {
    return { collection, id: value.id, body: JSON.stringify(value) };
  }

  /** The disk first: what the app shows is never more than what is kept. */
  async #save(changes: readonly LocalChange[]): Promise<void> {
    await this.#store.commit(changes);
    for (const { collection, id, body } of changes) {
      const records = this.#data[collection] as Map<string, unknown>;
      if (body === null) records.delete(id);
      else records.set(id, JSON.parse(body));
    }
  }

  #replay(
    call: Call,
    content: string,
  ): { readonly id: string; readonly result?: string; readonly same: boolean } {
    const id = call.request.headers.get("Idempotency-Key");
    if (id === null) throw new InvalidRequest();
    const known = this.#data.request.get(id);
    return known === undefined
      ? { id, same: true }
      : { id, result: known.result, same: known.content === content };
  }

  #libraries(): Response {
    const items = newestFirst([...this.#data.library.values()]).map((library) =>
      this.#libraryItem(library),
    );
    return json({
      items,
      nextCursor: null,
    } satisfies Schemas["LibraryListResponse"]);
  }

  #libraryItem(library: StoredLibrary): Schemas["LibraryListItemResponse"] {
    return {
      ...library,
      role: "Owner",
      joinedAt: library.createdAt,
      activeBookCount: this.#booksOf(library.id).filter(
        (book) => book.state === "Active",
      ).length,
    };
  }

  #library({ path }: Call): Response {
    const library = this.#data.library.get(path.library ?? "");
    return library === undefined
      ? notFound()
      : json(this.#libraryItem(library));
  }

  async #createLibrary(call: Call): Promise<Response> {
    const body = (await call.request.json()) as Schemas["CreateLibraryRequest"];
    const content = {
      name: requiredLine(body.name, 120),
      description: optionalText(body.description, 2000),
      isVisibleOnProfile: body.isVisibleOnProfile,
    };
    const answer = (library: StoredLibrary, status: number) =>
      json(
        { ...library, role: "Owner" } satisfies Schemas["LibraryResponse"],
        status,
      );
    const replay = this.#replay(call, JSON.stringify(content));
    if (!replay.same) return conflict();
    const known = this.#data.library.get(replay.result ?? "");
    if (known !== undefined) return answer(known, 200);
    const library = {
      id: createUuidV7(),
      ...content,
      createdAt: this.#time(),
    };
    await this.#save([
      this.#put("library", library),
      this.#put("request", {
        id: replay.id,
        content: JSON.stringify(content),
        result: library.id,
      }),
    ]);
    return answer(library, 201);
  }

  #booksOf(libraryId: string): StoredBook[] {
    return [...this.#data.book.values()].filter(
      (book) => book.libraryId === libraryId,
    );
  }

  #books({ path, query }: Call): Response {
    const libraryId = path.library ?? "";
    if (!this.#data.library.has(libraryId)) return notFound();
    const state = query.get("state") ?? "Active";
    const sort = query.get("sort") ?? "Newest";
    const limit = Number(query.get("limit") ?? 50);
    const books = newestFirst(
      this.#booksOf(libraryId).filter((book) => book.state === state),
    );
    const collator = new Intl.Collator("tr", { numeric: true });
    if (sort === "Title")
      books.sort((a, b) => collator.compare(a.edition.title, b.edition.title));
    if (sort === "Author")
      books.sort((a, b) =>
        collator.compare(
          a.edition.authors[0] ?? "",
          b.edition.authors[0] ?? "",
        ),
      );
    const cursor = query.get("cursor");
    const start =
      cursor === null ? 0 : books.findIndex((book) => book.id === cursor) + 1;
    if (cursor !== null && start === 0) throw new InvalidRequest();
    const page = books.slice(start, start + limit);
    return json({
      items: page.map((book) => this.#bookItem(book)),
      nextCursor:
        start + limit < books.length ? (page.at(-1)?.id ?? null) : null,
    } satisfies Schemas["BookListResponse"]);
  }

  #bookItem(book: StoredBook): Schemas["BookListItemResponse"] {
    const { edition } = book;
    const cover = this.#data.cover.get(edition.catalogEntryId);
    const spine = cover?.spine ?? null;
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
      coverRevision: cover?.revision ?? null,
      heightMillimetres: edition.heightMillimetres ?? null,
    };
  }

  async #addBook(call: Call): Promise<Response> {
    const libraryId = call.path.library ?? "";
    const body = (await call.request.json()) as Schemas["AddBookRequest"];
    const format = oneOf(body.format, ["Print", "EBook", "Audiobook"]);
    const medium = oneOf(body.copyMedium, ["Physical", "Digital"]);
    const binding =
      body.binding === null || body.binding === undefined
        ? null
        : oneOf(body.binding, ["Paperback", "Hardcover"]);
    if (
      (format === "Print" && medium !== "Physical") ||
      (format === "EBook" && medium !== "Digital") ||
      (binding !== null && format !== "Print")
    )
      throw new InvalidRequest();
    const edition = {
      title: requiredLine(body.title, 500),
      titleLanguage: optionalLine(body.titleLanguage, 35),
      originalTitle: optionalLine(body.originalTitle, 500),
      originalTitleLanguage: optionalLine(body.originalTitleLanguage, 35),
      subtitle: optionalLine(body.subtitle, 500),
      editionLanguage: optionalLine(body.editionLanguage, 35),
      publisher: optionalLine(body.publisher, 300),
      publicationPlace: optionalLine(body.publicationPlace, 200),
      publicationYear: optionalNumber(body.publicationYear, 1, 9999),
      editionNumber: optionalNumber(body.editionNumber, 1, 2_147_483_647),
      editionStatement: optionalLine(body.editionStatement, 200),
      isbn: optionalIsbn(body.isbn),
      pageCount: optionalNumber(body.pageCount, 1, 2_147_483_647),
      durationSeconds: optionalNumber(body.durationSeconds, 1, 2_147_483_647),
      authors: names(body.authors),
      translators: names(body.translators),
      format,
      seriesTitle: optionalLine(body.seriesTitle, 300),
      seriesNumber: optionalLine(body.seriesNumber, 40),
      heightMillimetres: optionalNumber(body.heightMillimetres, 1, 2000),
    };
    const copy = {
      medium,
      hideFromPublic: body.hideFromPublic,
      locationId: body.locationId ?? null,
      binding,
      condition: optionalLine(body.condition, 120),
      acquiredOn: body.acquiredOn ?? null,
      acquisitionSource: optionalLine(body.acquisitionSource, 200),
      note: optionalText(body.note, 2000),
    };
    if (
      !this.#data.library.has(libraryId) ||
      (copy.locationId !== null && !this.#data.location.has(copy.locationId))
    )
      return notFound();
    const answer = (book: StoredBook, status: number) =>
      json(
        {
          id: book.id,
          libraryId,
          catalogEntryId: book.edition.catalogEntryId,
          format: book.edition.format,
          medium: book.medium,
          state: "Active",
          hideFromPublic: book.hideFromPublic,
          createdAt: book.createdAt,
        } satisfies Schemas["BookCopyResponse"],
        status,
      );
    const content = JSON.stringify({ libraryId, edition, copy });
    const replay = this.#replay(call, content);
    if (!replay.same) return conflict();
    const known = this.#data.book.get(replay.result ?? "");
    if (known !== undefined) return answer(known, 200);
    const time = this.#time();
    const book: StoredBook = {
      id: createUuidV7(),
      libraryId,
      ...copy,
      state: "Active",
      revision: 1,
      createdAt: time,
      updatedAt: time,
      edition: {
        catalogEntryId: createUuidV7(),
        editionId: createUuidV7(),
        workId: createUuidV7(),
        revision: 1,
        ...edition,
      },
    };
    await this.#save([
      this.#put("book", book),
      this.#put("request", { id: replay.id, content, result: book.id }),
    ]);
    return answer(book, 201);
  }

  #locations({ path }: Call): Response {
    const libraryId = path.library ?? "";
    return this.#data.library.has(libraryId)
      ? json({
          items: [...this.#data.location.values()].filter(
            (location) => location.libraryId === libraryId,
          ),
          isTruncated: false,
        } satisfies Schemas["LocationListResponse"])
      : notFound();
  }

  #copy({ path }: Call): Response {
    const book = this.#data.book.get(path.copy ?? "");
    if (book === undefined || book.libraryId !== path.library)
      return notFound();
    const { edition, locationId, ...copy } = book;
    const place = this.#data.location.get(locationId ?? "");
    return json({
      ...copy,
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
      coverDesign: this.#data.cover.get(edition.catalogEntryId)?.design ?? null,
      edition,
    } satisfies Schemas["CopyDetailResponse"]);
  }

  #bookOfEntry({ path }: Call): StoredBook | undefined {
    return this.#booksOf(path.library ?? "").find(
      (book) => book.edition.catalogEntryId === path.entry,
    );
  }

  #metadata(call: Call): Response {
    const book = this.#bookOfEntry(call);
    return book === undefined
      ? notFound()
      : json(book.edition satisfies Schemas["BookMetadataResponse"]);
  }

  #cover(call: Call): Response {
    const book = this.#bookOfEntry(call);
    if (book === undefined) return notFound();
    const cover = this.#data.cover.get(book.edition.catalogEntryId);
    return json({
      revision: cover?.revision ?? 0,
      present: (cover?.front ?? null) !== null,
      canEdit: true,
      width: cover?.front?.width ?? null,
      height: cover?.front?.height ?? null,
      design: cover?.design ?? null,
      spinePresent: (cover?.spine ?? null) !== null,
    } satisfies Schemas["BookCoverResponse"]);
  }

  async #changeCover(call: Call, side: "front" | "spine"): Promise<Response> {
    const book = this.#bookOfEntry(call);
    if (book === undefined) return notFound();
    const id = book.edition.catalogEntryId;
    const expected = Number(call.query.get("expectedRevision"));
    const replay = this.#replay(
      call,
      JSON.stringify([id, side, call.request.method, expected]),
    );
    if (!replay.same) return conflict();
    if (replay.result !== undefined) return json(JSON.parse(replay.result));
    const before = this.#data.cover.get(id) ?? {
      id,
      revision: 0,
      design: null,
      front: null,
      spine: null,
    };
    if (before.revision !== expected) return conflict();
    let picture: StoredPicture | null = null;
    if (call.request.method === "PUT") {
      const encoded = await encodePicture(await call.request.blob());
      if (encoded === null) return problem(422, "invalid_picture");
      picture = {
        name: createUuidV7(),
        width: encoded.width,
        height: encoded.height,
      };
      // Before the record that names it, so a name never leads nowhere.
      await this.#store.writePicture(picture.name, encoded.blob);
    }
    const cover = {
      ...before,
      revision: before.revision + 1,
      [side]: picture,
    } satisfies StoredCover;
    const result = {
      revision: cover.revision,
      present: cover.front !== null,
      design: cover.design,
      spinePresent: cover.spine !== null,
    } satisfies Schemas["BookCoverMutationResponse"];
    await this.#save([
      this.#put("cover", cover),
      this.#put("request", {
        id: replay.id,
        content: JSON.stringify([id, side, call.request.method, expected]),
        result: JSON.stringify(result),
      }),
    ]);
    const old = before[side];
    if (old !== null)
      await this.#store.deletePicture(old.name).catch(() => undefined);
    return json(result);
  }

  async #picture(call: Call, side: "front" | "spine"): Promise<Response> {
    const book = this.#bookOfEntry(call);
    const picture = this.#data.cover.get(book?.edition.catalogEntryId ?? "")?.[
      side
    ];
    const blob =
      picture === undefined || picture === null
        ? null
        : await this.#store.readPicture(picture.name);
    return blob === null
      ? notFound()
      : new Response(blob, { headers: { "Content-Type": "image/jpeg" } });
  }
}

const newestFirst = <T extends { createdAt: string; id: string }>(
  items: T[],
): T[] =>
  items.sort(
    (a, b) =>
      b.createdAt.localeCompare(a.createdAt) || b.id.localeCompare(a.id),
  );

function match(pattern: string, path: string): Record<string, string> | null {
  const expected = pattern.split("/");
  const actual = path.split("/");
  if (expected.length !== actual.length) return null;
  const values: Record<string, string> = {};
  for (const [index, part] of expected.entries()) {
    const value = decodeURIComponent(actual[index] ?? "");
    if (part.startsWith(":")) values[part.slice(1)] = value;
    else if (part !== value) return null;
  }
  return values;
}
