import { HttpResponse, http } from "msw";
import { setupWorker } from "msw/browser";

const handlers = [
  http.get("https://legivum.example/api/v1", () =>
    HttpResponse.json({
      name: "Legivum",
      apiVersion: "v1",
    }),
  ),
  http.get("/api/v1/reading-states", () => HttpResponse.json({ items: [] })),
  http.get("/api/v1/reading-sessions", () =>
    HttpResponse.json({ active: null, items: [] }),
  ),
];

export const apiWorker = setupWorker(...handlers);
