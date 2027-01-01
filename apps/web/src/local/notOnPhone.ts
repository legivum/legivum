import { json, type Route } from "./http";
import { libraryMissing } from "./libraries";
import type { LocalData, Schemas } from "./localData";

/**
 * What only a server keeps so far. The screens that ask for it in passing get
 * an empty answer; the screens that are about it are not shown.
 */
export function routesWithoutContent(data: LocalData): readonly Route[] {
  return [
    {
      method: "GET",
      path: "/libraries/:library/categories",
      answer: ({ path }) =>
        data.get("library", path.library) === undefined
          ? libraryMissing()
          : json({ items: [] }),
    },
    {
      method: "GET",
      path: "/libraries/:library/catalog-entries/:entry/categories",
      answer: () => json({ items: [] }),
    },
    // No catalogue can be asked; the reader describes the book instead.
    {
      method: "GET",
      path: "/intake/isbn/:isbn",
      answer: () =>
        json({
          status: "NotFound",
          candidate: null,
        } satisfies Schemas["IsbnIntakeLookupResponse"]),
    },
    {
      method: "GET",
      path: "/works/:work/reading-notes",
      answer: () => json({ items: [] } satisfies Schemas["BookNotesResponse"]),
    },
    {
      method: "GET",
      path: "/reading-sessions",
      answer: () =>
        json({
          active: null,
          items: [],
          nextCursor: null,
        } satisfies Schemas["ReadingSessionListResponse"]),
    },
  ];
}
