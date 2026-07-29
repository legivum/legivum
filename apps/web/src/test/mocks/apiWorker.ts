import { HttpResponse, http } from "msw";
import { setupWorker } from "msw/browser";

const handlers = [
  http.get("https://legivum.example/api/v1", () =>
    HttpResponse.json({
      name: "Legivum",
      apiVersion: "v1",
    }),
  ),
];

export const apiWorker = setupWorker(...handlers);
