import { bookRoutes } from "./books";
import { coverRoutes } from "./covers";
import { match, problem, type Route } from "./http";
import { libraryRoutes } from "./libraries";
import { LocalData, type LocalProfile } from "./localData";
import type { LocalStore } from "./localStore";
import { routesWithoutContent } from "./notOnPhone";
import { placeRoutes } from "./places";
import { readingRoutes } from "./reading";
import { InvalidRequest } from "./rules";
import { searchRoutes } from "./searching";
import { createToRead } from "./toRead";

const ROOT = "/api/v1";

/**
 * Answers the requests of the app from what is on the phone, with the answers
 * the server would give. The screens do not know the difference.
 */
export class LocalBackend {
  readonly #data: LocalData;
  readonly #routes: readonly Route[];
  // One change after the other: each sees what the one before it left.
  #last: Promise<unknown> = Promise.resolve();

  private constructor(data: LocalData) {
    this.#data = data;
    const toRead = createToRead(data);
    this.#routes = [
      ...libraryRoutes(data),
      ...bookRoutes(data),
      ...placeRoutes(data),
      ...coverRoutes(data),
      ...readingRoutes(data, toRead.onFinished),
      ...toRead.routes,
      ...searchRoutes(data),
      ...routesWithoutContent(data),
    ];
  }

  static async open(
    store: LocalStore,
    now: () => Date = () => new Date(),
  ): Promise<LocalBackend> {
    const data = new LocalData(store, now);
    await data.load();
    return new LocalBackend(data);
  }

  get profile(): LocalProfile | null {
    return this.#data.all("profile")[0] ?? null;
  }

  /** The first start on this phone. */
  async begin(): Promise<LocalProfile> {
    const known = this.profile;
    if (known !== null) return known;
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
      return request.method === "GET" ? answer() : this.#inTurn(answer);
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
