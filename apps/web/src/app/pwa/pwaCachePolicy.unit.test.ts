import { describe, expect, it } from "vitest";

import { PWA_NAVIGATION_FALLBACK_DENYLIST } from "./pwaCachePolicy";

describe("PWA navigation fallback policy", () => {
  it.each([
    "/api",
    "/api/v1/libraries",
    "/connect",
    "/connect/authorize",
    "/connect/token",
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
    "/mcp",
    "/.well-known/oauth-authorization-server",
  ])("denies the credential or reserved route %s", (path) => {
    expect(
      PWA_NAVIGATION_FALLBACK_DENYLIST.some((pattern) => pattern.test(path)),
    ).toBe(true);
  });

  it("exports the same reserved prefixes for the build-time Workbox policy", () => {
    for (const path of [
      "/api/v1",
      "/connect/authorize",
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

  it("does not deny unrelated route names sharing a prefix", () => {
    expect(
      PWA_NAVIGATION_FALLBACK_DENYLIST.some((pattern) =>
        pattern.test("/connected-books"),
      ),
    ).toBe(false);
  });
});
