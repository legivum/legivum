import "@testing-library/jest-dom/vitest";

import { afterAll, afterEach, beforeAll, vi } from "vitest";

import { apiWorker } from "./mocks/apiWorker";

beforeAll(async () => {
  await apiWorker.start({
    onUnhandledRequest: "error",
    quiet: true,
    serviceWorker: {
      url: "/mockServiceWorker.js",
    },
  });
});

afterEach(() => {
  apiWorker.resetHandlers();
  vi.restoreAllMocks();
});

afterAll(() => {
  apiWorker.stop();
});
