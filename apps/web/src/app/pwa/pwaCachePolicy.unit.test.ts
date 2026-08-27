import { describe, expect, it } from "vitest";

import {
  PWA_NAVIGATION_FALLBACK_DENYLIST,
  shouldUsePwaNavigationFallback,
} from "./pwaCachePolicy";

const appOrigin = "https://library.example";

describe("PWA navigation fallback policy", () => {
  it.each([
    "/",
    "/libraries",
    "/libraries/library-1/books",
    "/reading/attempt-1",
    "/search?query=history",
  ])("allows the public app shell route %s", (path) => {
    expect(
      shouldUsePwaNavigationFallback({
        appOrigin,
        method: "GET",
        mode: "navigate",
        requestUrl: `${appOrigin}${path}`,
      }),
    ).toBe(true);
  });

  it.each([
    "/api",
    "/api/v1/libraries",
    "/auth",
    "/auth/logout",
    "/login",
    "/setup",
    "/setup/complete",
    "/join",
    "/health",
    "/health/ready",
    "/openapi",
    "/openapi/v1.json",
  ])("denies the credential or reserved route %s", (path) => {
    expect(
      shouldUsePwaNavigationFallback({
        appOrigin,
        method: "GET",
        mode: "navigate",
        requestUrl: `${appOrigin}${path}`,
      }),
    ).toBe(false);
  });

  it("denies non-navigation, non-GET, cross-origin, and malformed requests", () => {
    const requests = [
      {
        appOrigin,
        method: "POST",
        mode: "navigate",
        requestUrl: `${appOrigin}/libraries`,
      },
      {
        appOrigin,
        method: "GET",
        mode: "cors",
        requestUrl: `${appOrigin}/libraries`,
      },
      {
        appOrigin,
        method: "GET",
        mode: "navigate",
        requestUrl: "https://outside.example/libraries",
      },
      {
        appOrigin,
        method: "GET",
        mode: "navigate",
        requestUrl: "not a url",
      },
    ] as const;

    for (const request of requests) {
      expect(shouldUsePwaNavigationFallback(request)).toBe(false);
    }
  });

  it("exports the same reserved prefixes for the build-time Workbox policy", () => {
    for (const path of [
      "/api/v1",
      "/auth/logout",
      "/login",
      "/setup",
      "/join",
      "/health/ready",
      "/openapi/v1.json",
    ]) {
      expect(
        PWA_NAVIGATION_FALLBACK_DENYLIST.some((pattern) => pattern.test(path)),
      ).toBe(true);
    }
  });
});
