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
  // Asked only to hear whether the server is there again.
  http.get("/api/v1", () =>
    HttpResponse.json({ name: "Legivum", apiVersion: "v1" }),
  ),
  http.get("/api/v1/reading-states", () => HttpResponse.json({ items: [] })),
  http.get("/api/v1/works/:workId/reading-notes", () =>
    HttpResponse.json({ items: [] }),
  ),
  http.get("/api/v1/reading-notes", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  http.get("/api/v1/to-read", () =>
    HttpResponse.json({ revision: 0, items: [] }),
  ),
  http.get("/api/v1/to-read/works", () =>
    HttpResponse.json({ works: [], recentlyFinished: [] }),
  ),
  http.get("/api/v1/libraries/:libraryId/categories", () =>
    HttpResponse.json({ items: [] }),
  ),
  http.get(
    "/api/v1/libraries/:libraryId/catalog-entries/:entryId/categories",
    () => HttpResponse.json({ items: [] }),
  ),
  http.get("/api/v1/libraries/:libraryId/book-imports", () =>
    HttpResponse.json({ items: [] }),
  ),
  http.get("/api/v1/reading-goals/:year", ({ params }) =>
    HttpResponse.json({
      year: Number(params.year),
      targetBooks: null,
      finishedBooks: 0,
      revision: null,
    }),
  ),
  // The signed-in home lists readings in progress and library shortcuts.
  http.get("/api/v1/readings", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  http.get("/api/v1/libraries", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  // A single library answers from whatever library list the test serves,
  // like the API: a member's library, otherwise not found.
  http.get("/api/v1/libraries/:libraryId", async ({ params, request }) => {
    let response: Response;
    try {
      response = await fetch(
        new URL("/api/v1/libraries?limit=50", request.url),
        {
          headers: request.headers,
        },
      );
    } catch {
      return HttpResponse.error();
    }
    if (!response.ok)
      return new HttpResponse(null, { status: response.status });
    const body = (await response.json()) as { items: { id: string }[] };
    const library = body.items.find((item) => item.id === params.libraryId);
    return library === undefined
      ? HttpResponse.json(
          { code: "legivum.libraries.not_found" },
          { status: 404 },
        )
      : HttpResponse.json(library);
  }),
  // The search screen browses every book as soon as it opens.
  http.get("/api/v1/search/books", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  ),
  http.get("/api/v1/reading-sessions", () =>
    HttpResponse.json({ active: null, items: [], nextCursor: null }),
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
