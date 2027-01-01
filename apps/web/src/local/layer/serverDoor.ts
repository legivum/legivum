import type { ServerLayer } from "./serverLayer";

/** How long a change waits for the phone's records to open. */
const OPENING = 3_000;

/** What the layer has to do with; nothing else waits for it. */
const KEPT =
  /^\/api\/v1\/(?:readings|reading-(?:attempts|sessions|notes|goals|states)|works\/[^/]+\/reading-notes|work-ratings|to-read|sync\/operations)(?:\/|$)/u;
/** A question of the kind above is answered sooner when there is a connection. */
const SILENCE = 8_000;

const isKept = (url: string) => KEPT.test(new URL(url).pathname);

/**
 * The way from the screens to the server. The layer stands in it once the
 * phone's records are open; until then questions go straight through, so that
 * nobody waits for them while there is a connection.
 */
export class ServerDoor {
  #remote: typeof globalThis.fetch = () =>
    Promise.reject(new TypeError("There is no server yet."));
  #layer: ServerLayer | null = null;
  #opening: Promise<ServerLayer | null> = Promise.resolve(null);
  #answerLater: ((layer: ServerLayer | null) => void) | null = null;
  /** What went through before the layer stood here; it learns that later. */
  #early: (readonly [string, Response])[] = [];

  #isAnswering = true;
  readonly #listeners = new Set<() => void>();

  /** Whether the server answered the last time it was asked. */
  get isAnswering(): boolean {
    return this.#isAnswering;
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    this.#listeners.add(listener);
    return () => this.#listeners.delete(listener);
  };

  /** The device lost its network, or a request told how things are. */
  heard(isAnswering: boolean): void {
    if (this.#isAnswering === isAnswering) return;
    this.#isAnswering = isAnswering;
    for (const listener of this.#listeners) listener();
  }

  /** Asks the server for nothing but a sign that it is there. */
  async look(origin: string): Promise<void> {
    await this.#remote(new Request(`${origin}/api/v1`)).catch(() => undefined);
  }

  get remote(): typeof globalThis.fetch {
    return this.#remote;
  }

  leadTo(remote: typeof globalThis.fetch): void {
    // Screens render meanwhile, so nobody is told; they read it anyway.
    this.#isAnswering = true;
    this.#remote = async (input, init) => {
      const request = new Request(input, init);
      const silence =
        request.method === "GET" && isKept(request.url)
          ? setTimeout(() => {
              this.heard(false);
            }, SILENCE)
          : undefined;
      try {
        const response = await remote(request);
        this.heard(!isAway(response));
        return response;
      } catch (error) {
        if (error instanceof TypeError) this.heard(false);
        throw error;
      } finally {
        clearTimeout(silence);
      }
    };
  }

  /**
   * The saved data of an account is being opened, and the layer with it. Who
   * asks meanwhile and hears nothing from the server waits for the layer.
   */
  expectSoon(): void {
    if (this.#answerLater !== null) return;
    this.#opening = new Promise((resolve) => {
      this.#answerLater = resolve;
    });
  }

  /** The layer closes; another one may be on its way already. */
  leave(layer: ServerLayer): void {
    if (this.#layer !== layer) return;
    this.#layer = null;
    if (this.#answerLater === null) this.#opening = Promise.resolve(null);
  }

  /** The layer that stands here from now on; `null` when there is none. */
  place(layer: ServerLayer | null): void {
    this.#layer = layer;
    this.#answerLater?.(layer);
    this.#answerLater = null;
    this.#opening = Promise.resolve(layer);
    const early = this.#early;
    this.#early = [];
    for (const [url, response] of early) void layer?.learn(url, response);
    // Those answers did not know what waits here; the screens ask once more.
    if (early.length > 0 && layer !== null && layer.waiting.length > 0)
      layer.askAgain();
  }

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    const request = new Request(input, init);
    if (!isKept(request.url)) return this.#remote(request);
    if (this.#layer !== null) return this.#layer.fetch(request);
    if (request.method !== "GET") {
      const layer = await this.#opened();
      return layer === null ? this.#remote(request) : layer.fetch(request);
    }
    const again = request.clone();
    try {
      const response = await this.#remote(request);
      // The layer came meanwhile, and knows something the server does not.
      const layer = this.#placed();
      if (layer !== null && layer.waiting.length > 0)
        return await layer.fetch(again);
      if (response.ok) this.#remember(request.url, response.clone());
      return response;
    } catch (error) {
      if (!(error instanceof TypeError)) throw error;
      const layer = await this.#opened();
      if (layer === null) throw error;
      return layer.fetch(again);
    }
  };

  #placed(): ServerLayer | null {
    return this.#layer;
  }

  /** The layer may have been placed while the answer was on its way. */
  #remember(url: string, response: Response) {
    if (this.#layer !== null) void this.#layer.learn(url, response);
    else if (this.#early.length < 20) this.#early.push([url, response]);
  }

  #opened(): Promise<ServerLayer | null> {
    return Promise.race([
      this.#opening,
      new Promise<null>((resolve) => {
        setTimeout(() => {
          resolve(null);
        }, OPENING);
      }),
    ]);
  }
}

/** Something in front of the server, such as a tunnel, says it is away. */
const isAway = ({ status, headers }: Response) =>
  status >= 502 && headers.get("Content-Type")?.includes("json") !== true;
