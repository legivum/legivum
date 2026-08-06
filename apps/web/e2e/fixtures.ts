import { expect, test as base, type Route } from "@playwright/test";

const applicationOrigin = "http://127.0.0.1:4173";

const account = {
  accountId: "00000000-0000-0000-0000-0000000000a1",
  username: "FirstAdmin",
  isInstanceAdmin: true,
  csrfToken: "csrf-token-value",
} as const;

export interface IdentityController {
  me: "authenticated" | "unauthenticated";
  setupRequired: boolean;
  login: "success" | "invalid";
  setup: "success" | "rejected";
  logoutCsrf: string | null;
}

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? "application/problem+json" : "application/json",
    headers: { "cache-control": "no-store" },
    body: JSON.stringify(body),
  });
}

function problem(route: Route, status: number, code: string) {
  return json(route, status, { status, code, traceId: "trace-e2e" });
}

export const test = base.extend<{
  blockExternalRequests: boolean;
  identity: IdentityController;
}>({
  blockExternalRequests: [
    async ({ context }, use) => {
      await context.route(/https?:\/\/.*/, async (route) => {
        const requestOrigin = new URL(route.request().url()).origin;

        if (requestOrigin === applicationOrigin) {
          await route.continue();
          return;
        }

        await route.abort("blockedbyclient");
      });

      await use(true);
    },
    { auto: true },
  ],
  identity: [
    async ({ page }, use) => {
      const controller: IdentityController = {
        me: "authenticated",
        setupRequired: false,
        login: "success",
        setup: "success",
        logoutCsrf: null,
      };

      await page.route("**/api/v1/auth/me", (route) =>
        controller.me === "authenticated"
          ? json(route, 200, account)
          : problem(route, 401, "legivum.identity.unauthorized"),
      );
      await page.route("**/api/v1/setup/status", (route) =>
        json(route, 200, { setupRequired: controller.setupRequired }),
      );
      await page.route("**/api/v1/auth/login", (route) =>
        controller.login === "success"
          ? json(route, 200, account)
          : problem(route, 401, "legivum.identity.unauthorized"),
      );
      await page.route("**/api/v1/setup/complete", (route) =>
        controller.setup === "success"
          ? json(route, 200, account)
          : problem(route, 400, "legivum.identity.setup_invalid"),
      );
      await page.route("**/api/v1/auth/logout", (route) => {
        controller.logoutCsrf =
          route.request().headers()["x-csrf-token"] ?? null;
        return route.fulfill({ status: 204 });
      });

      await use(controller);
    },
    { auto: true },
  ],
});

export { expect };
