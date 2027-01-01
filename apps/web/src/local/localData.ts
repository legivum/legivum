import { createUuidV7 } from "../offline/uuidV7";
import type { components } from "../shared/api/generated/schema";
import type { Call } from "./http";
import type { LocalChange, LocalCollection, LocalStore } from "./localStore";
import { InvalidRequest, isId } from "./rules";

export type Schemas = components["schemas"];

export interface LocalProfile {
  readonly id: string;
  readonly createdAt: string;
  /** How many books there were when the last backup file was saved. */
  readonly backup?: { readonly savedAt: string; readonly bookCount: number };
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
  readonly editionId: string;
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
}

/** What the areas share: the records in memory, and how they are changed. */
export class LocalData {
  readonly store: LocalStore;
  readonly #now: () => Date;
  #lastTime = 0;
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
  };

  constructor(store: LocalStore, now: () => Date) {
    this.store = store;
    this.#now = now;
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

  /** Ids made later also sort later, as those of the server do. */
  newId = () => createUuidV7(Date.parse(this.time()));

  /** The day on the phone's own calendar. */
  today(): string {
    const now = this.#now();
    const two = (number: number) => number.toString().padStart(2, "0");
    return `${now.getFullYear().toString().padStart(4, "0")}-${two(now.getMonth() + 1)}-${two(now.getDate())}`;
  }

  put<K extends LocalCollection>(collection: K, value: Stored[K]): LocalChange {
    return { collection, id: value.id, body: JSON.stringify(value) };
  }

  /** The disk first: what the app shows is never more than what is kept. */
  async save(changes: readonly LocalChange[]): Promise<void> {
    await this.store.commit(changes);
    for (const { collection, id, body } of changes) {
      const records = this.#records[collection] as Map<string, unknown>;
      if (body === null) records.delete(id);
      else records.set(id, JSON.parse(body));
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

  coverOf(book: StoredBook): StoredCover | undefined {
    return this.get("cover", book.edition.catalogEntryId);
  }
}
