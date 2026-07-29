import "@testing-library/jest-dom/vitest";

import { afterAll, afterEach, beforeAll, vi } from "vitest";

import { apiWorker } from "./mocks/apiWorker";
import { unhandledRequestGuard } from "./unhandledRequestGuard";

beforeAll(async () => {
  await apiWorker.start({
    onUnhandledRequest(request, print) {
      const url = new URL(request.url);
      const isViteModule =
        url.origin === window.location.origin &&
        (url.pathname.startsWith("/src/") ||
          url.pathname.startsWith("/node_modules/.vite/"));

      if (isViteModule) {
        return;
      }

      unhandledRequestGuard.record(request);
      print.error();
    },
    quiet: true,
    serviceWorker: {
      url: "/mockServiceWorker.js",
    },
  });
});

afterEach(() => {
  try {
    unhandledRequestGuard.assertNoUnhandledRequests();
  } finally {
    unhandledRequestGuard.reset();
    apiWorker.resetHandlers();
    vi.restoreAllMocks();
  }
});

afterAll(() => {
  apiWorker.stop();
});
