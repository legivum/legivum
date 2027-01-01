import {
  restoreBackup,
  writeBackup,
  type CheckedBackup,
  type Progress,
  type WrittenBackup,
} from "./backup/backup";
import type { BackupFile } from "./backup/backupFile";
import { bookRoutes } from "./books";
import { coverRoutes } from "./covers";
import { finishedIn, goalRoutes } from "./goals";
import { match, problem, type Route } from "./http";
import { lookupRoutes, type BookLookup } from "./internet/lookupRoutes";
import { libraryRoutes } from "./libraries";
import { LocalData, type LocalProfile } from "./localData";
import type { LocalStore } from "./localStore";
import { noteRoutes } from "./notes";
import { routesWithoutContent } from "./notOnPhone";
import { placeRoutes } from "./places";
import { readingRoutes } from "./reading";
import { InvalidRequest } from "./rules";
import { searchRoutes } from "./searching";
import { sessionRoutes } from "./sessions";
import { createToRead } from "./toRead";

const ROOT = "/api/v1";

/**
 * Answers the requests of the app from what is on the phone, with the answers
 * the server would give. The screens do not know the difference.
 */
export class LocalBackend {
  readonly #data: LocalData;
  /** While the books are copied to a server they can only be looked at. */
  #held = false;
  readonly #routes: readonly Route[];
  // One change after the other: each sees what the one before it left.
  #last: Promise<unknown> = Promise.resolve();

  private constructor(data: LocalData, lookup?: () => Promise<BookLookup>) {
    this.#data = data;
    const toRead = createToRead(data);
    this.#routes = [
      ...libraryRoutes(data),
      ...bookRoutes(data),
      ...placeRoutes(data),
      ...coverRoutes(data),
      ...readingRoutes(data, toRead.onFinished),
      ...sessionRoutes(data),
      ...noteRoutes(data),
      ...goalRoutes(data, (year) =>
        data
          .all("reading")
          .reduce((count, reading) => count + finishedIn(year, reading), 0),
      ),
      ...toRead.routes,
      ...searchRoutes(data),
      ...routesWithoutContent(data),
      ...lookupRoutes(lookup),
    ];
  }

  static async open(
    store: LocalStore,
    now: () => Date = () => new Date(),
    lookup?: () => Promise<BookLookup>,
  ): Promise<LocalBackend> {
    const data = new LocalData(store, now);
    await data.load();
    return new LocalBackend(data, lookup);
  }

  /** The records themselves, for what is done to all of them. */
  get data(): LocalData {
    return this.#data;
  }

  get isHeld(): boolean {
    return this.#held;
  }

  /** Refuses changes from now on; resolves when those under way are kept. */
  hold(): Promise<void> {
    this.#held = true;
    return this.#inTurn(() => undefined);
  }

  release(): void {
    this.#held = false;
  }

  get profile(): LocalProfile | null {
    return this.#data.all("profile")[0] ?? null;
  }

  /** The first start on this phone. */
  async begin(): Promise<LocalProfile> {
    const known = this.profile;
    if (known !== null) {
      if (known.moved === undefined) return known;
      // Back to the old copy, after the server was given up.
      const { id, createdAt, backup } = known;
      const again = {
        id,
        createdAt,
        ...(backup === undefined ? {} : { backup }),
      };
      await this.#data.save([this.#data.put("profile", again)]);
      return again;
    }
    const profile = { id: this.#data.newId(), createdAt: this.#data.time() };
    await this.#data.save([this.#data.put("profile", profile)]);
    return profile;
  }

  /** Nothing was made yet, so the choice of this phone can be taken back. */
  get isEmpty(): boolean {
    return this.#data.all("library").length === 0;
  }

  /** Back to the first question, while there is nothing to lose. */
  leave(): Promise<void> {
    return this.#inTurn(async () => {
      if (!this.isEmpty) throw new Error("There are books on this phone.");
      await this.#data.save(
        this.#data
          .all("profile")
          .map(({ id }) => ({ collection: "profile", id, body: null })),
      );
    });
  }

  /** When the app asks again whether the old copy may go. */
  keepCopyUntil(keepUntil: string): Promise<void> {
    return this.#inTurn(async () => {
      const { profile } = this;
      if (profile?.moved === undefined) return;
      const moved = { ...profile.moved, keepUntil };
      await this.#data.save([this.#data.put("profile", { ...profile, moved })]);
    });
  }

  /** What was last changed here, for asking whether a backup is a new one. */
  get changedAt(): string {
    return (
      [
        "book",
        "reading",
        "session",
        "rating",
        "note",
        "wanted",
        "goal",
      ] as const
    )
      .flatMap((collection) => this.#data.all(collection))
      .reduce(
        (last, { updatedAt }) => (updatedAt > last ? updatedAt : last),
        "",
      );
  }

  /** Takes everything off this phone, pictures last. */
  forget(): Promise<void> {
    return this.#inTurn(async () => {
      const pictures = this.#data
        .all("cover")
        .flatMap(({ front, spine }) => [front, spine])
        .flatMap((picture) => (picture === null ? [] : [picture.name]));
      await this.#data.store.replaceAll([]);
      await this.#data.load();
      for (const name of pictures)
        await this.#data.store.deletePicture(name).catch(() => undefined);
    });
  }

  get counts(): { readonly libraries: number; readonly books: number } {
    return {
      libraries: this.#data.all("library").length,
      books: this.#data.all("book").length,
    };
  }

  /** Books that no backup file has yet. */
  get booksSinceBackup(): number {
    const savedAt = this.profile?.backup?.savedAt ?? "";
    return this.#data.all("book").filter((book) => book.createdAt > savedAt)
      .length;
  }

  /**
   * Saves everything into one file the reader finds a place for; `null` when
   * they chose none. Nothing changes while it is written.
   */
  backUp(
    file: BackupFile,
    nameOf: (savedAt: Date) => string,
    onProgress?: Progress,
  ): Promise<WrittenBackup | null> {
    return this.#inTurn(async () => {
      // Never before what is in it, even if the clock was set back.
      const savedAt = this.#data.time(this.changedAt || undefined);
      try {
        const written = await writeBackup(
          this.#data.store,
          file,
          savedAt,
          onProgress,
        );
        if (!(await file.save(nameOf(new Date(savedAt))))) return null;
        const { profile } = this;
        if (profile !== null)
          await this.#data.save([
            this.#data.put("profile", {
              ...profile,
              backup: { savedAt, bookCount: written.books },
            }),
          ]);
        return written;
      } finally {
        await file.discard().catch(() => undefined);
      }
    });
  }

  /** Puts a checked backup in the place of everything on this phone. */
  restore(backup: CheckedBackup, onProgress?: Progress): Promise<void> {
    return this.#inTurn(async () => {
      // What was copied could then neither go on nor be taken back.
      if (this.#data.all("move").length > 0)
        throw new Error("The books are being copied to a server.");
      const { savedAt, books } = backup.summary;
      // The file is itself a backup of what it brings.
      const records = backup.records.map((record) =>
        record.collection === "profile"
          ? {
              ...record,
              body: JSON.stringify({
                ...(JSON.parse(record.body) as LocalProfile),
                backup: { savedAt, bookCount: books },
              }),
            }
          : record,
      );
      await restoreBackup(this.#data.store, { ...backup, records }, onProgress);
      await this.#data.load();
    });
  }

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    const request = new Request(input, init);
    request.signal.throwIfAborted();
    const url = new URL(request.url);
    for (const route of this.#routes) {
      if (route.method !== request.method) continue;
      const path = match(ROOT + route.path, url.pathname);
      if (path === null) continue;
      const answer = async () => {
        try {
          return await route.answer({
            path,
            query: url.searchParams,
            request,
          });
        } catch (error) {
          if (error instanceof InvalidRequest)
            return problem(400, error.code ?? route.invalid ?? "invalid");
          throw error;
        }
      };
      if (request.method === "GET") return answer();
      return this.#held ? problem(409, "phone.held") : this.#inTurn(answer);
    }
    console.warn(`No local answer: ${request.method} ${url.pathname}`);
    return problem(501, "not_on_this_phone");
  };

  #inTurn<T>(work: () => T | Promise<T>): Promise<T> {
    const result = this.#last.then(work);
    this.#last = result.catch(() => undefined);
    return result;
  }
}
