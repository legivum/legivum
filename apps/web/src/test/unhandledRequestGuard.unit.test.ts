import { describe, expect, it } from "vitest";

import { isBrowserTestModuleRequest } from "./unhandledRequestGuard";

const origin = "http://localhost:63316";
const workspace = "/workspace/legivum/apps/web";
const setup = `${origin}${workspace}/src/test/browserSetup.ts?import&browserv=1`;

describe("browser test module bypass", () => {
  it.each([
    "/src/test/browserSetup.ts?import",
    `${workspace}/src/test/browserSetup.ts?import&browserv=2`,
    "/src/modules/libraries/components/PrivateBookCover.tsx",
    "/node_modules/.vite/vitest/deps/react.js?v=1",
    `${workspace}/node_modules/.vite/vitest/deps/react.js?v=1`,
  ])("allows same-workspace Vite modules: %s", (path) => {
    expect(
      isBrowserTestModuleRequest({ method: "GET", url: origin + path }, setup),
    ).toBe(true);
  });

  it.each([
    `${origin}/api/v1/libraries`,
    `${origin}/node_modules/other-package/index.js`,
    `${origin}/workspace/another-app/src/test/browserSetup.ts`,
    `${origin}${workspace}/src/../../api/v1/libraries`,
    "https://another.example/src/test/browserSetup.ts",
  ])("keeps other requests subject to the unhandled guard: %s", (url) => {
    expect(isBrowserTestModuleRequest({ method: "GET", url }, setup)).toBe(
      false,
    );
  });

  it("rejects mutations and an unexpected setup path", () => {
    const request = { method: "GET", url: `${origin}/src/example.ts` };
    expect(
      isBrowserTestModuleRequest({ ...request, method: "POST" }, setup),
    ).toBe(false);
    expect(isBrowserTestModuleRequest(request, `${origin}/unknown.ts`)).toBe(
      false,
    );
  });
});
