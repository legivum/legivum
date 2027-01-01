import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import {
  deriveLocalPartitionName,
  openDexieLocalDataStore,
} from "../offline/dexieLocalDataStore";
import { deletePartitions } from "../offline/offlineSessionTestSupport";
import { createAppI18n } from "../shared/i18n/i18n";
import { apiWorker } from "../test/mocks/apiWorker";
import { appRoutes } from "./router";

// The app on a phone: open once with a connection, then without one.
const origin = window.location.origin;
const accountId = "01989d56-e1db-7d8f-8f38-4f4b5ec04001";
const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const phone = vi.hoisted(() => ({ getAccessToken: vi.fn() }));
vi.mock("../shared/platform/runtimePlatform", async (original) => ({
  ...(await original<object>()),
  isNativeAndroidApp: () => true,
}));
vi.mock("../modules/identity-access/native/nativeAuthBridge", () => ({
  NativeAuth: {
    getConfiguration: () =>
      Promise.resolve({
        instanceOrigin: window.location.origin,
        hasRefreshToken: true,
      }),
    getAccessToken: phone.getAccessToken,
  },
}));

const library = {
  id: libraryId,
  name: "Home shelf",
  description: null,
  isVisibleOnProfile: false,
  role: "Owner",
  createdAt: "2026-01-01T00:00:00Z",
  joinedAt: "2026-01-01T00:00:00Z",
};
const book = (index: number, title: string, state = "Active") => ({
  id: `01989d56-e1db-7d8f-8f38-${index.toString().padStart(12, "0")}`,
  catalogEntryId: `01989d56-e1db-7d8f-8f39-${index.toString().padStart(12, "0")}`,
  workId: `01989d56-e1db-7d8f-8f3a-${index.toString().padStart(12, "0")}`,
  title,
  subtitle: null,
  isbn: null,
  format: "Print",
  medium: "Physical",
  scope: "Local",
  sharedEditionId: null,
  authors: ["Author"],
  translators: [],
  state,
  hideFromPublic: false,
  canEditMetadata: true,
  revision: 1,
  createdAt: new Date(Date.UTC(2026, 0, 1, 0, 0, 1000 - index)).toISOString(),
});
const books = [
  ...Array.from({ length: 70 }, (_, index) =>
    book(index, `Book ${index.toString()}`),
  ),
  // On the second page, which nobody opens.
  book(99, "Işık Bahçesi"),
];

function serverAnswers(shelf = books) {
  phone.getAccessToken.mockResolvedValue({
    authenticated: true,
    accessToken: "memory-only",
    expiresAtMillis: Number.MAX_SAFE_INTEGER,
  });
  apiWorker.use(
    http.get("/api/v1/auth/me", () =>
      HttpResponse.json({
        accountId,
        username: "Reader",
        isInstanceAdmin: false,
        csrfToken: "",
      }),
    ),
    http.get("/api/v1/libraries", () =>
      HttpResponse.json({ items: [library], nextCursor: null }),
    ),
    http.get("/api/v1/libraries/:libraryId", () => HttpResponse.json(library)),
    http.get("/api/v1/libraries/:libraryId/books", ({ request }) => {
      const query = new URL(request.url).searchParams;
      if (query.get("state") === "Archived")
        return HttpResponse.json({
          items: [book(100, "Given away", "Archived")],
          nextCursor: null,
        });
      const from = Number(query.get("cursor") ?? 0);
      const to = from + Number(query.get("limit"));
      return HttpResponse.json({
        items: shelf.slice(from, to),
        nextCursor: to < shelf.length ? to.toString() : null,
      });
    }),
    http.get("/api/v1/sync/libraries", ({ request }) => {
      const first = !new URL(request.url).searchParams.has("cursor");
      return HttpResponse.json({
        phase: first ? "Baseline" : "Changes",
        items: first
          ? [{ libraryId, state: "Upserted", version: "1", library }]
          : [],
        nextCursor: `opaque_${crypto.randomUUID()}`,
        hasMore: first,
        offlineAccessExpiresAt: first
          ? null
          : new Date(Date.now() + 86_400_000).toISOString(),
      });
    }),
    // Extras of the screens; without them they simply show less.
    http.get("/api/v1/*", () => new HttpResponse(null, { status: 500 })),
  );
}

/** As the plugin puts it when the token has run out and nothing answers. */
function serverIsAway() {
  phone.getAccessToken.mockRejectedValue(
    Object.assign(new Error("Session renewal failed."), {
      code: "REFRESH_FAILED",
    }),
  );
}

async function openApp(address: string) {
  const i18n = await createAppI18n({ storage: { getItem: () => "en" } });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: [address] })}
      />
    </I18nextProvider>,
  );
}

async function everythingSaved() {
  const scope = { accountId, instanceOrigin: origin };
  const store = await openDexieLocalDataStore(scope, {
    databaseName: await deriveLocalPartitionName(scope),
  });
  try {
    await waitFor(
      async () => {
        const [active, archived] = await Promise.all([
          store.readBookListTime(libraryId, "Active"),
          store.readBookListTime(libraryId, "Archived"),
        ]);
        expect(active).not.toBeNull();
        expect(archived).not.toBeNull();
      },
      { timeout: 5_000 },
    );
  } finally {
    store.close();
  }
}

beforeEach(async () => {
  window.localStorage.clear();
  await deletePartitions();
});
afterEach(async () => {
  cleanup();
  window.localStorage.clear();
  await deletePartitions();
});

it("shows and searches every book without a connection, and comes back with it", async () => {
  serverAnswers();
  await openApp("/");
  await screen.findByRole("link", { name: "Home shelf" });
  await everythingSaved();
  cleanup();

  serverIsAway();
  await openApp(`/libraries/${libraryId}/books`);
  expect(
    await screen.findByRole("article", { name: "Işık Bahçesi" }),
  ).toBeVisible();
  expect(screen.getAllByRole("article")).toHaveLength(books.length);
  expect(
    screen.queryByRole("button", { name: "Add book" }),
  ).not.toBeInTheDocument();
  cleanup();

  await openApp("/search");
  await userEvent.fill(await screen.findByLabelText("Search books"), "isik");
  await userEvent.click(screen.getByRole("button", { name: "Search" }));
  await waitFor(() => {
    expect(screen.getByText("1 book")).toBeVisible();
  });
  expect(screen.getByRole("heading", { name: "Işık Bahçesi" })).toBeVisible();
  expect(screen.getByRole("button", { name: "Unread" })).toBeDisabled();
  cleanup();

  await openApp(`/libraries/${libraryId}/books`);
  await screen.findByRole("article", { name: "Işık Bahçesi" });
  serverAnswers([book(1, "Fresh from the server")]);
  window.dispatchEvent(new Event("online"));
  expect(
    await screen.findByRole("article", { name: "Fresh from the server" }),
  ).toBeVisible();
  expect(
    screen.queryByRole("article", { name: "Işık Bahçesi" }),
  ).not.toBeInTheDocument();
});

it("says in the header that it is offline, and on a page that needs the server", async () => {
  serverAnswers();
  await openApp("/");
  await screen.findByRole("link", { name: "Home shelf" });
  await everythingSaved();
  expect(
    screen.queryByRole("button", { name: "Offline" }),
  ).not.toBeInTheDocument();
  cleanup();

  serverIsAway();
  const copyId = book(1, "").id;
  await openApp(`/libraries/${libraryId}/copies/${copyId}`);
  expect(
    await screen.findByRole("heading", {
      name: "This page needs a connection",
    }),
  ).toBeVisible();
  expect(
    screen.queryByRole("button", { name: "Try again" }),
  ).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole("button", { name: "Offline" }));
  expect(screen.getByText(/You can go on reading/u)).toBeVisible();
  await userEvent.keyboard("{Escape}");
  await userEvent.click(screen.getByRole("button", { name: "Account" }));
  expect(screen.getByRole("menuitem", { name: "Sync" })).toBeVisible();
  cleanup();

  await openApp(`/libraries/${libraryId}/intake`);
  expect(
    await screen.findByText(/Looking books up and adding them needs/u),
  ).toBeVisible();
});

it("says so when nothing was saved to search", async () => {
  serverAnswers();
  await openApp("/search");
  await screen.findByLabelText("Search books");
  await everythingSaved();
  cleanup();
  await deletePartitions();
  serverIsAway();
  await openApp("/search");
  // Without a saved copy the app does not open at all.
  expect(
    await screen.findByRole("button", { name: "Try again" }),
  ).toBeVisible();
});
