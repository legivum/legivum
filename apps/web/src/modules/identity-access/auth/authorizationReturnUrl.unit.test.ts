import { describe, expect, it } from "vitest";

import { readAuthorizationReturnUrl } from "./authorizationReturnUrl";

const origin = "https://books.example";

describe("authorization return URL", () => {
  it("accepts only the local native authorization endpoint", () => {
    const authorization =
      "/connect/authorize?client_id=legivum-android&state=opaque";
    expect(
      readAuthorizationReturnUrl(
        `?returnUrl=${encodeURIComponent(authorization)}`,
        origin,
      ),
    ).toBe(authorization);
  });

  it.each([
    "https://attacker.example/connect/authorize",
    "//attacker.example/connect/authorize",
    "/login",
    "/connect/token",
  ])("rejects an unsafe return URL: %s", (candidate) => {
    expect(
      readAuthorizationReturnUrl(
        `?returnUrl=${encodeURIComponent(candidate)}`,
        origin,
      ),
    ).toBeNull();
  });
});
