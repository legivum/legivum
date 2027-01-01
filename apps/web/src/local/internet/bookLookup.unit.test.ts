import { readFileSync } from "node:fs";

import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { match } from "../http";
import { createAsk } from "./askOpenLibrary";
import { createBookLookup } from "./bookLookup";
import * as choice from "./lookupChoice";
import { lookupRoutes } from "./lookupRoutes";

interface Recorded {
  readonly status: number;
  readonly location?: string;
  readonly body: unknown;
  /** So many blanks after it, for an answer that is too long. */
  readonly blanks?: number;
}
type Answers = Readonly<Record<string, Recorded>>;
interface Case {
  readonly name: string;
  readonly ask: string;
  readonly answers?: Answers;
  readonly expected: {
    readonly status: number;
    readonly code?: string;
    readonly body?: unknown;
    readonly asked: readonly string[];
  };
}

// The same answers of Open Library go through the server's code in
// tests/Legivum.Intake.UnitTests/PhoneLookupTests.cs, which wrote `expected`.
const { answers, cases } = JSON.parse(
  readFileSync(
    new URL("../test/openLibraryCases.json", import.meta.url),
    "utf8",
  ),
) as { readonly answers: Answers; readonly cases: readonly Case[] };

const allowed = vi.spyOn(choice, "readLookupChoice");
beforeEach(() => {
  allowed.mockReturnValue("on");
});
afterEach(() => {
  vi.useRealTimers();
});

const sender = (known: Answers, asked: string[]) => (url: string) => {
  const path = url.replace("https://openlibrary.org", "");
  asked.push(path);
  const answer = known[path];
  if (answer === undefined)
    throw new Error(`No recorded answer: ${decodeURIComponent(path)}`);
  const { status, location = null, body, blanks = 0 } = answer;
  return status === 0
    ? Promise.reject(new Error("No connection."))
    : Promise.resolve({
        status,
        location,
        body:
          (typeof body === "string" ? body : JSON.stringify(body)) +
          " ".repeat(blanks),
      });
};

async function answer(ask: string, known: Answers, asked: string[]) {
  const lookup = createBookLookup(createAsk(sender(known, asked), 0));
  const url = new URL(ask, "https://localhost");
  for (const route of lookupRoutes(() => Promise.resolve(lookup))) {
    const path = match(route.path, url.pathname);
    if (path !== null)
      return route.answer({
        path,
        query: url.searchParams,
        request: new Request(url),
      });
  }
  throw new Error(`No route: ${ask}`);
}

it.each(cases)(
  "answers as the server: $name",
  async ({ ask, answers: own, expected }) => {
    const asked: string[] = [];
    const response = await answer(ask, own ?? answers, asked);
    const body = (await response.json()) as { readonly code?: string };
    expect(
      response.ok
        ? { status: response.status, body, asked }
        : { status: response.status, code: body.code, asked },
    ).toEqual(expected);
  },
);

it.each(["undecided", "off"] as const)(
  "asks nobody while lookups are %s",
  async (now) => {
    allowed.mockReturnValue(now);
    const asked: string[] = [];
    const isbn = await answer("/intake/isbn/9780140449136", answers, asked);
    const words = await answer("/intake/books?text=kar", answers, asked);
    expect(await isbn.json()).toEqual({ status: "NotFound", candidate: null });
    expect(await words.json()).toEqual({ status: "NotFound", candidates: [] });
    expect(asked).toEqual([]);
  },
);

it("asks one question a second, and none twice within ten minutes", async () => {
  vi.useFakeTimers();
  const sent: string[] = [];
  const good = { status: 200, location: null, body: "{}" };
  const ask = createAsk((url) => {
    sent.push(url);
    return Promise.resolve(good);
  });
  const { signal } = new AbortController();
  const both = Promise.all([ask("/a", signal), ask("/b", signal)]);
  await vi.advanceTimersByTimeAsync(900);
  expect(sent).toEqual(["https://openlibrary.org/a"]);
  await vi.advanceTimersByTimeAsync(200);
  await both;
  expect(sent).toHaveLength(2);
  await ask("/a", signal);
  expect(sent).toHaveLength(2);
  await vi.advanceTimersByTimeAsync(10 * 60_000);
  await ask("/a", signal);
  expect(sent).toHaveLength(3);
});

it("does not send what nobody waits for any more, nor keep a failure", async () => {
  vi.useFakeTimers();
  let status = 503;
  const sent: string[] = [];
  const ask = createAsk((url) => {
    sent.push(url);
    return Promise.resolve({ status, location: null, body: "" });
  });
  const { signal } = new AbortController();
  await ask("/a", signal);
  const left = new AbortController();
  const gone = ask("/b", left.signal);
  left.abort();
  await expect(gone).rejects.toThrow();
  status = 200;
  const again = ask("/a", signal);
  await vi.advanceTimersByTimeAsync(1_000);
  expect((await again).status).toBe(200);
  expect(sent.map((url) => url.slice(-1))).toEqual(["a", "a"]);
});

it("gives up after its time, and says that the source was silent", async () => {
  vi.useFakeTimers({ toFake: ["setTimeout", "Date"] });
  vi.spyOn(AbortSignal, "timeout").mockImplementation((time) => {
    const controller = new AbortController();
    setTimeout(() => {
      controller.abort(new Error("Too late."));
    }, time);
    return controller.signal;
  });
  const lookup = createBookLookup(
    createAsk(() => new Promise(() => undefined)),
  );
  const { signal } = new AbortController();
  const words = lookup.byWords("kar", signal);
  await vi.advanceTimersByTimeAsync(10_000);
  expect((await words).status).toBe("Unavailable");
  const isbn = lookup.byIsbn("9780140449136", signal);
  await vi.advanceTimersByTimeAsync(15_000);
  expect((await isbn).status).toBe("Unavailable");
});
