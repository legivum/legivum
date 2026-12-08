import { HttpResponse, http } from "msw";
import { setupWorker } from "msw/browser";
import { libraryFeed } from "./librarySyncHandlers";

const handlers = [
  libraryFeed(() => []),
  http.get("https://legivum.example/api/v1", () =>
    HttpResponse.json({
      name: "Legivum",
      apiVersion: "v1",
    }),
  ),
  http.get("/api/v1/reading-states", () => HttpResponse.json({ items: [] })),
  // The signed-in home lists readings in progress and library shortcuts.
  http.get("/api/v1/readings", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  http.get("/api/v1/libraries", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  // The search screen browses every book as soon as it opens.
  http.get("/api/v1/search/books", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  http.get("/api/v1/reading-sessions", () =>
    HttpResponse.json({ active: null, items: [] }),
  ),
  http.get("/api/v1/libraries/:libraryId/locations", () =>
    HttpResponse.json({ items: [], isTruncated: false }),
  ),
  http.get(
    "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId/cover",
    () =>
      HttpResponse.json({
        revision: 0,
        present: false,
        canEdit: true,
        width: null,
        height: null,
      }),
  ),
];

export const apiWorker = setupWorker(...handlers);
