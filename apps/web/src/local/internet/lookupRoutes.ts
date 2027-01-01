import { json, problem, type Route } from "../http";
import type { Schemas } from "../localData";
import { canonicalIsbn } from "./bookSource";
import type { createBookLookup } from "./bookLookup";
import { readLookupChoice } from "./lookupChoice";

const MAXIMUM_TEXT = 400;

export type BookLookup = ReturnType<typeof createBookLookup>;

/** Loaded with the first lookup, and then kept with its short memory. */
export function loadOnce(): () => Promise<BookLookup> {
  let loaded: Promise<BookLookup> | undefined;
  return () =>
    (loaded ??= import("./bookLookup").then(({ createBookLookup: create }) =>
      create(),
    ));
}

/**
 * The operations of the kind `internet`: the phone asks an outside catalogue
 * instead of a server, once its owner agreed. Without that nothing is found.
 */
export function lookupRoutes(
  open: () => Promise<BookLookup> = loadOnce(),
): readonly Route[] {
  return [
    {
      method: "GET",
      path: "/intake/isbn/:isbn",
      answer: async ({ path, request }) => {
        const isbn = canonicalIsbn(path.isbn);
        if (isbn === null) return problem(400, "intake.isbn_invalid");
        return json(
          readLookupChoice() === "on"
            ? await (await open()).byIsbn(isbn, request.signal)
            : ({
                status: "NotFound",
                candidate: null,
              } satisfies Schemas["IsbnIntakeLookupResponse"]),
        );
      },
    },
    {
      method: "GET",
      path: "/intake/books",
      answer: async ({ query, request }) => {
        const text = query.get("text") ?? "";
        if (text.trim() === "" || text.length > MAXIMUM_TEXT)
          return problem(400, "intake.text_invalid");
        return json(
          readLookupChoice() === "on"
            ? await (await open()).byWords(text, request.signal)
            : ({
                status: "NotFound",
                candidates: [],
              } satisfies Schemas["BookTextSearchResponse"]),
        );
      },
    },
  ];
}
