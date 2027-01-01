import { createUuidV7 } from "../offline/uuidV7";
import type { components } from "../shared/api/generated/schema";
import type { Call } from "./http";
import type { LocalChange, LocalCollection, LocalStore } from "./localStore";
import type { Operation } from "./operationKinds";
import type { StoredMove, StoredSent } from "./move/moveRecords";
import { InvalidRequest, isId } from "./rules";

export type Schemas = components["schemas"];

export interface LocalProfile {
  readonly id: string;
  readonly createdAt: string;
  /** How many books there were when the last backup file was saved. */
  readonly backup?: { readonly savedAt: string; readonly bookCount: number };
  /** The books are at a server now; these are the old copy. */
  readonly moved?: {
    readonly at: string;
    /** From then on the app asks whether the old copy may go. */
    readonly keepUntil: string;
    readonly instanceOrigin: string;
  };
}

export interface StoredLibrary {
  readonly id: string;
  readonly name: string;
  readonly description: string | null;
  readonly isVisibleOnProfile: boolean;
  readonly createdAt: string;
}

export type Edition = Omit<Schemas["BookMetadataResponse"], "revision"> & {
  readonly revision: number;
};

/** One copy together with its edition: alone on a phone they never part. */
export interface StoredBook {
  readonly id: string;
  readonly libraryId: string;
  readonly medium: "Physical" | "Digital";
  readonly state: "Active" | "Archived";
  readonly archivedAt: string | null;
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

export interface StoredLocation {
  readonly id: string;
  readonly libraryId: string;
  readonly parentLocationId: string | null;
  readonly name: string;
  readonly type: string | null;
  readonly description: string | null;
  readonly depth: number;
  readonly sortOrder: number;
  readonly createdAt: string;
}

export interface StoredPicture {
  readonly name: string;
  readonly width: number;
  readonly height: number;
}

export interface StoredCover {
  /** The catalogue entry it belongs to. */
  readonly id: string;
  readonly revision: number;
  readonly design: string | null;
  readonly front: StoredPicture | null;
  readonly spine: StoredPicture | null;
}

/** A request that was carried out, so that sending it again adds nothing. */
export interface StoredRequest {
  readonly id: string;
  readonly content: string;
  readonly result: string;
}

export interface StoredProgress {
  readonly id: string;
  readonly ordinal: number;
  readonly unit: Schemas["ReadingProgressResponse"]["unit"];
  readonly value: number;
  readonly occurredAt: string;
  readonly recordedAt: string;
}

export interface StoredAttempt {
  readonly id: string;
  /** `null` when a server decides it and has not been asked yet. */
  readonly editionId: string | null;
  readonly copyId: string | null;
  readonly status: "Reading" | "Paused" | "Completed" | "Abandoned";
  readonly startedOn: string | null;
  readonly finishedOn: string | null;
  readonly finishedYear: number | null;
  readonly trashedAt: string | null;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
  /** In the order it was recorded. */
  readonly progress: readonly StoredProgress[];
}

/** Everything about reading one work. */
export interface StoredReading {
  readonly id: string;
  readonly workId: string;
  readonly title: string;
  readonly createdAt: string;
  readonly updatedAt: string;
  readonly attempts: readonly StoredAttempt[];
}

/** What a phone with a server knows of a work whose books the server keeps. */
export interface StoredWork {
  readonly id: string;
  readonly title: string;
  readonly book: Schemas["ReadingBookResponse"] | null;
}

/** A reading as a list showed it, of which nothing more was ever fetched. */
export interface StoredRow {
  readonly id: string;
  readonly item: Schemas["ReadingListItemResponse"];
}

/** When everything was last fetched from the server. */
export interface StoredSync {
  readonly id: string;
  readonly syncedAt: string;
}

/** What a change says, in a form that can be shown beside another one. */
export interface Said {
  readonly unit: StoredProgress["unit"] | "Stars" | "Books" | "Words";
  readonly value: number | string;
}

/** A change on its way to the server; see docs/one-layer.md. */
export interface StoredChange {
  readonly id: string;
  readonly operation: Operation;
  /** The records it is about; a later change to one of them waits for it. */
  readonly about: readonly string[];
  readonly title: string | null;
  readonly method: "POST" | "PUT" | "DELETE";
  readonly path: string;
  readonly body: Readonly<Record<string, unknown>> | null;
  readonly createdAt: string;
  /** `held`: waits for its timer to end, as another one runs at the server. */
  readonly state: "waiting" | "held" | "conflict";
  readonly attempts: number;
  readonly nextAttemptAt: string;
  readonly refusal: string | null;
  /** How far the phone's clock was ahead when it was made, if that was known. */
  readonly ahead?: number;
  /** Its times are as the server has to take them. */
  readonly isMoved?: boolean;
  /** What the server had when it refused this one. */
  readonly placeThere?: Said;
  /** The changed records before and after; `null` for one that did not exist. */
  readonly before: readonly LocalChange[];
  readonly after: readonly LocalChange[];
}

/** Time spent reading; the one without an end is the timer that runs. */
export interface StoredSession {
  readonly id: string;
  readonly readingId: string | null;
  readonly startedAt: string;
  readonly endedAt: string | null;
  readonly timeZoneId: string;
  readonly utcOffsetMinutes: number;
  readonly note: string | null;
  readonly source: Schemas["ReadingSessionResponse"]["source"];
  readonly timesKnown: boolean;
  readonly trashedAt: string | null;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
  /** By how much its start was written too early, by a clock that was behind. */
  readonly lag?: number;
}

/** A quote, the reader's own words, or both. */
export interface StoredNote {
  readonly id: string;
  readonly workId: string;
  /** Names the book once it is gone. */
  readonly title: string;
  readonly quote: string | null;
  readonly text: string | null;
  readonly page: number | null;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
}

/** What somebody wants to read in a year. */
export interface StoredGoal {
  readonly id: string;
  readonly year: number;
  /** `null`, and no revision, when a server only told what was read. */
  readonly target: number | null;
  readonly revision: number | null;
  /** The finished readings a server counted; a phone alone counts its own. */
  readonly counted?: number;
  readonly createdAt: string;
  readonly updatedAt: string;
}

export interface StoredRating {
  /** The work it is about. */
  readonly id: string;
  readonly quarterStars: number;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
}

/** The list of books to read; there is one. */
export interface StoredList {
  readonly id: string;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
}

export interface StoredWanted {
  readonly id: string;
  readonly workId: string | null;
  readonly title: string;
  readonly author: string | null;
  readonly note: string | null;
  readonly position: number;
  readonly declinedWorkIds: readonly string[];
  readonly takenOffAt: string | null;
  readonly finishedAttemptId: string | null;
  readonly revision: number;
  readonly createdAt: string;
  readonly updatedAt: string;
  /** What a server said about its book; a phone alone looks at its own. */
  readonly book?: Schemas["ToReadEntryResponse"]["book"];
  readonly match?: Schemas["ToReadEntryResponse"]["match"];
}

export interface Stored {
  profile: LocalProfile;
  library: StoredLibrary;
  book: StoredBook;
  location: StoredLocation;
  cover: StoredCover;
  request: StoredRequest;
  reading: StoredReading;
  rating: StoredRating;
  list: StoredList;
  wanted: StoredWanted;
  session: StoredSession;
  note: StoredNote;
  goal: StoredGoal;
  move: StoredMove;
  sent: StoredSent;
  work: StoredWork;
  row: StoredRow;
  sync: StoredSync;
  change: StoredChange;
}

/** What the areas share: the records in memory, and how they are changed. */
export class LocalData {
  readonly store: LocalStore;
  /** Adds to what a change saves, in the same commit. */
  alsoSave: (changes: readonly LocalChange[]) => readonly LocalChange[] = (
    changes,
  ) => changes;
  readonly #now: () => Date;
  readonly #serverDays: boolean;
  #lastTime = 0;
  #together: Map<string, LocalChange> | null = null;
  readonly #records: { [K in LocalCollection]: Map<string, Stored[K]> } = {
    profile: new Map(),
    library: new Map(),
    book: new Map(),
    location: new Map(),
    cover: new Map(),
    request: new Map(),
    reading: new Map(),
    rating: new Map(),
    list: new Map(),
    wanted: new Map(),
    session: new Map(),
    note: new Map(),
    goal: new Map(),
    move: new Map(),
    sent: new Map(),
    work: new Map(),
    row: new Map(),
    sync: new Map(),
    change: new Map(),
  };

  constructor(store: LocalStore, now: () => Date, serverDays = false) {
    this.store = store;
    this.#now = now;
    this.#serverDays = serverDays;
  }

  async load(): Promise<void> {
    const loaded = await this.store.load();
    for (const records of Object.values(this.#records)) records.clear();
    for (const { collection, id, body } of loaded)
      (this.#records[collection] as Map<string, unknown>).set(
        id,
        JSON.parse(body),
      );
  }

  get<K extends LocalCollection>(
    collection: K,
    id: string | null | undefined,
  ): Stored[K] | undefined {
    return this.#records[collection].get(id ?? "");
  }

  all<K extends LocalCollection>(collection: K): Stored[K][] {
    return [...this.#records[collection].values()];
  }

  /**
   * Now, and never the same twice, so that what was done later also sorts
   * later. With `after`, no earlier than a record somebody already changed:
   * the clock of a phone can be set back.
   */
  time(after?: string): string {
    this.#lastTime = Math.max(
      this.#now().getTime(),
      this.#lastTime + 1,
      after === undefined ? 0 : Date.parse(after),
    );
    return new Date(this.#lastTime).toISOString();
  }

  /** Now, for looking only: whatever is recorded takes its `time`. */
  now = (): Date => this.#now();

  /** Ids made later also sort later, as those of the server do. */
  newId = () => createUuidV7(Date.parse(this.time()));

  /** What the book of a reading is called today. */
  readingTitle(readingId: string): string | null {
    const reading = this.get("reading", readingId);
    return reading === undefined
      ? null
      : (this.workOf(reading.workId)?.title ?? reading.title);
  }

  /**
   * The day on the phone's own calendar. With a server no later than the day it
   * counts in, or it would refuse a book finished shortly after midnight.
   */
  today(): string {
    const now = this.#now();
    const day = this.#localDay(now);
    const worldDay = now.toISOString().slice(0, 10);
    return this.#serverDays && worldDay < day ? worldDay : day;
  }

  #localDay(now: Date): string {
    const two = (number: number) => number.toString().padStart(2, "0");
    return `${now.getFullYear().toString().padStart(4, "0")}-${two(now.getMonth() + 1)}-${two(now.getDate())}`;
  }

  put<K extends LocalCollection>(collection: K, value: Stored[K]): LocalChange {
    return { collection, id: value.id, body: JSON.stringify(value) };
  }

  /** The disk first: what the app shows is never more than what is kept. */
  async save(changed: readonly LocalChange[]): Promise<void> {
    const changes = this.alsoSave(changed);
    if (this.#together === null) await this.store.commit(changes);
    else
      for (const change of changes)
        this.#together.set(`${change.collection} ${change.id}`, change);
    for (const { collection, id, body } of changes) {
      const records = this.#records[collection] as Map<string, unknown>;
      if (body === null) records.delete(id);
      else records.set(id, JSON.parse(body));
    }
  }

  /** Everything `work` saves reaches the disk in one commit, or not at all. */
  async together(work: () => Promise<void>): Promise<void> {
    const changes = (this.#together = new Map<string, LocalChange>());
    try {
      await work();
      this.#together = null;
      await this.store.commit([...changes.values()]);
    } catch (error) {
      this.#together = null;
      await this.load();
      throw error;
    }
  }

  /** What became of a request with this key, if it was carried out before. */
  replay(
    call: Call,
    content: unknown,
  ): {
    readonly result: string | undefined;
    readonly same: boolean;
    readonly done: (result: string) => LocalChange;
  } {
    const id = call.request.headers.get("Idempotency-Key");
    if (!isId(id)) throw new InvalidRequest();
    const text = JSON.stringify(content);
    const known = this.get("request", id);
    return {
      result: known?.result,
      same: known === undefined || known.content === text,
      done: (result) => this.put("request", { id, content: text, result }),
    };
  }

  booksOf(libraryId: string | undefined): StoredBook[] {
    return this.all("book").filter((book) => book.libraryId === libraryId);
  }

  bookOfEntry({ path }: Call): StoredBook | undefined {
    return this.booksOf(path.library).find(
      (book) => book.edition.catalogEntryId === path.entry,
    );
  }

  bookOfWork(workId: string): StoredBook | undefined {
    return this.all("book").find((book) => book.edition.workId === workId);
  }

  /** What a reading shows of its book, wherever the book is kept. */
  workOf(workId: string): Omit<StoredWork, "id"> | undefined {
    const book = this.bookOfWork(workId);
    return book === undefined
      ? this.get("work", workId)
      : {
          title: book.edition.title,
          book: {
            libraryId: book.libraryId,
            copyId: book.id,
            catalogEntryId: book.edition.catalogEntryId,
            coverDesign: this.coverOf(book)?.design ?? null,
          },
        };
  }

  /** `undefined` when the phone knows nothing of the work. */
  titleOfWork = (workId: string): string | undefined =>
    this.workOf(workId)?.title ??
    this.all("reading").find((reading) => reading.workId === workId)?.title;

  goalOf = (year: number): StoredGoal | undefined =>
    this.all("goal").find((goal) => goal.year === year);

  /** The book somebody starts to read. */
  targetOf(catalogEntryId: string):
    | {
        readonly workId: string;
        readonly editionId: string | null;
        readonly title: string;
        readonly copyId: string;
      }
    | undefined {
    const book = this.all("book").find(
      ({ edition }) => edition.catalogEntryId === catalogEntryId,
    );
    if (book !== undefined) return { ...book.edition, copyId: book.id };
    const work = this.all("work").find(
      (known) => known.book?.catalogEntryId === catalogEntryId,
    );
    return work?.book == null
      ? undefined
      : {
          workId: work.id,
          editionId: null,
          title: work.title,
          copyId: work.book.copyId,
        };
  }

  coverOf(book: StoredBook): StoredCover | undefined {
    return this.get("cover", book.edition.catalogEntryId);
  }
}
