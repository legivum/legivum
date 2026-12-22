import "@testing-library/jest-dom/vitest";

import { afterAll, afterEach, beforeAll, vi } from "vitest";

import { apiWorker } from "./mocks/apiWorker";
import {
  isBrowserTestModuleRequest,
  unhandledRequestGuard,
} from "./unhandledRequestGuard";

beforeAll(async () => {
  await apiWorker.start({
    onUnhandledRequest(request, print) {
      if (isBrowserTestModuleRequest(request, import.meta.url)) {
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
    // A leftover session marker would change the next test's requests.
    window.localStorage.clear();
    vi.restoreAllMocks();
  }
});

afterAll(() => {
  apiWorker.stop();
});
