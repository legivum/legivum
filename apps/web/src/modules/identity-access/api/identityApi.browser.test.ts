import { delay, HttpResponse, http } from "msw";
import { expect, it } from "vitest";

import { apiWorker } from "../../../test/mocks/apiWorker";
import {
  authenticatedMe,
  captivePortalMe,
  logoutAnswers,
  logoutSucceeds,
  meAnswers,
  mockAccount,
  stalledMe,
  unauthenticatedMe,
  unreachableMe,
} from "../../../test/mocks/identityHandlers";
import { fetchCurrentAccount, logout } from "./identityApi";

it.each([
  ["a valid account", authenticatedMe(), "authenticated"],
  ["401", unauthenticatedMe(), "unauthenticated"],
  ["a network failure", unreachableMe(), "unreachable"],
  ["502", meAnswers(502), "unreachable"],
  ["503", meAnswers(503), "unreachable"],
  ["504", meAnswers(504), "unreachable"],
  ["a captive portal page", captivePortalMe(), "unreachable"],
  [
    "a success body of another shape",
    http.get("/api/v1/auth/me", () => HttpResponse.json({ ok: true })),
    "unreachable",
  ],
  ["500", meAnswers(500), "error"],
  ["403", meAnswers(403), "error"],
  ["429", meAnswers(429), "error"],
])("classifies %s from the session check", async (_, handler, kind) => {
  apiWorker.use(handler);
  expect((await fetchCurrentAccount()).kind).toBe(kind);
});

it("stops waiting for a stalled session check", async () => {
  apiWorker.use(stalledMe());
  expect(await fetchCurrentAccount(30)).toEqual({ kind: "unreachable" });
});

it.each([
  ["204", logoutSucceeds(), "revoked"],
  ["400", logoutAnswers(400), "csrf-rejected"],
  ["500", logoutAnswers(500), "error"],
  ["503", logoutAnswers(503), "unreachable"],
  [
    "a network failure",
    http.post("/api/v1/auth/logout", () => HttpResponse.error()),
    "unreachable",
  ],
])("classifies %s from sign-out", async (_, handler, result) => {
  apiWorker.use(handler);
  expect(await logout(mockAccount.csrfToken)).toBe(result);
});

it("stops waiting for a stalled sign-out", async () => {
  apiWorker.use(
    http.post("/api/v1/auth/logout", async () => {
      await delay("infinite");
      return HttpResponse.error();
    }),
  );
  expect(await logout(mockAccount.csrfToken, 30)).toBe("unreachable");
});
