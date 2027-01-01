import { CapacitorHttp } from "@capacitor/core";

import type { Ask, SourceAnswer } from "./bookSource";

// What Open Library asks of programs (docs/book-sources.md): say who asks, one
// question a second, and do not ask the same again.
const ORIGIN = "https://openlibrary.org";
const HEADERS = {
  Accept: "application/json",
  "User-Agent": "Legivum/1.0 (Android; +https://github.com/legivum/legivum)",
};
const PAUSE_MS = 1_000;
const KEPT_MS = 10 * 60_000;
const MAXIMUM_KEPT = 30;
const PATIENCE_MS = 12_000;

/** Sends one question; replaced in tests, which never ask the real service. */
export type Send = (url: string) => Promise<SourceAnswer>;

// The phone asks, not the web view: only so can the question name the app.
const sendNatively: Send = async (url) => {
  const { status, headers, data } = (await CapacitorHttp.get({
    url,
    headers: HEADERS,
    responseType: "text",
    disableRedirects: true,
    connectTimeout: PATIENCE_MS,
    readTimeout: PATIENCE_MS,
  })) as {
    status: number;
    headers: Readonly<Record<string, string>>;
    data: unknown;
  };
  const location = Object.entries(headers).find(
    ([name]) => name.toLowerCase() === "location",
  );
  return {
    status,
    location: location?.[1] ?? null,
    // JSON arrives already read.
    body: typeof data === "string" ? data : JSON.stringify(data),
  };
};

export function createAsk(
  send: Send = sendNatively,
  pause: number = PAUSE_MS,
): Ask {
  const kept = new Map<
    string,
    { readonly at: number; readonly answer: Promise<SourceAnswer> }
  >();
  let next = 0;

  const turn = async (signal: AbortSignal) => {
    const now = Date.now();
    const mine = Math.max(next, now);
    next = mine + pause;
    if (mine === now) return;
    try {
      await ending(
        new Promise((resolve) => setTimeout(resolve, mine - now)),
        signal,
      );
    } catch (error) {
      // Nobody waits behind this one: the turn was not used.
      if (next === mine + pause) next = mine;
      throw error;
    }
  };

  return async (path, signal) => {
    signal.throwIfAborted();
    for (const [known, { at }] of kept)
      if (Date.now() - at > KEPT_MS) kept.delete(known);
    const known = kept.get(path);
    if (known !== undefined) return ending(known.answer, signal);

    await turn(signal);
    const answer = send(ORIGIN + path);
    kept.set(path, { at: Date.now(), answer });
    const forget = () => {
      if (kept.get(path)?.answer === answer) kept.delete(path);
    };
    answer.then(({ status }) => {
      if (status === 429 || status >= 500 || status === 403) forget();
    }, forget);
    for (const oldest of kept.keys())
      if (kept.size > MAXIMUM_KEPT) kept.delete(oldest);
    return ending(answer, signal);
  };
}

/** Waits no longer than the signal; what was sent cannot be taken back. */
function ending<T>(work: Promise<T>, signal: AbortSignal): Promise<T> {
  return new Promise((resolve, reject) => {
    const stop = () => {
      reject(signal.reason as Error);
    };
    if (signal.aborted) stop();
    signal.addEventListener("abort", stop, { once: true });
    work.then(resolve, reject).finally(() => {
      signal.removeEventListener("abort", stop);
    });
  });
}
