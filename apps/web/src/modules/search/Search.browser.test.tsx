import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const libraryId = "0198c014-6d62-7639-a69a-5b85d8741581";
const locationId = "0198c014-6d62-7639-a69a-5b85d8741582";
const searchItem = {
  copyId: "0198c014-6d62-7639-a69a-5b85d8741583",
  catalogEntryId: "0198c014-6d62-7639-a69a-5b85d8741584",
  editionId: "0198c014-6d62-7639-a69a-5b85d8741585",
  workId: "0198c014-6d62-7639-a69a-5b85d8741586",
  title: "The Republic",
  subtitle: null,
  isbn: "9780140455113",
  format: "Print",
  medium: "Physical",
  copyState: "Active",
  libraryId,
  libraryName: "Adana",
  locationId,
  locationName: "Top shelf",
  authors: ["Plato"],
  translators: ["Robin Waterfield"],
  readingId: "0198c014-6d62-7639-a69a-5b85d8741587",
  readingStatus: "Completed",
  hasCompleted: true,
  createdAt: "2026-08-24T12:00:00Z",
} as const;

afterEach(() => {
  cleanup();
  window.localStorage.clear();
});

async function renderApplication(initialEntry = "/search") {
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: [initialEntry],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
  return router;
}

describe("accessible book search", () => {
  it("searches all accessible libraries and exposes ownership context", async () => {
    let requestedQuery: URLSearchParams | undefined;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({
          items: [
            {
              id: libraryId,
              name: "Adana",
              description: null,
              role: "Owner",
              createdAt: "2026-08-24T12:00:00Z",
              joinedAt: "2026-08-24T12:00:00Z",
            },
          ],
          nextCursor: null,
        }),
      ),
      http.get("/api/v1/search/books", ({ request }) => {
        requestedQuery = new URL(request.url).searchParams;
        return HttpResponse.json({ items: [searchItem], nextCursor: null });
      }),
    );
    const router = await renderApplication();

    await userEvent.type(
      await screen.findByLabelText("Search books"),
      "Republic",
    );
    await userEvent.click(screen.getByRole("button", { name: "Search" }));

    // The screen first browses every book; wait for the typed search and its
    // results, not the browse results it replaces.
    await waitFor(() => {
      expect(requestedQuery?.get("query")).toBe("Republic");
    });
    expect(
      await screen.findByRole("link", { name: /The Republic/ }),
    ).toHaveAttribute(
      "href",
      `/libraries/${libraryId}/copies/${searchItem.copyId}`,
    );
    expect(screen.getByText("Plato")).toBeVisible();
    expect(screen.getByText("Adana, Top shelf")).toBeVisible();
    expect(screen.getByRole("img", { name: "Read" })).toBeVisible();
    expect(requestedQuery?.get("state")).toBe("Active");
    expect(router.state.location.search).toBe("?q=Republic");
  });

  it("keeps half-typed text when a filter is chosen and follows the address", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/search/books", () =>
        HttpResponse.json({ items: [searchItem], nextCursor: null }),
      ),
    );
    const router = await renderApplication();
    const field = await screen.findByLabelText("Search books");

    await userEvent.type(field, "Repub");
    await userEvent.click(screen.getByRole("button", { name: "Unread" }));
    await waitFor(() => {
      expect(router.state.location.search).toBe("?show=unread");
    });
    await screen.findByRole("link", { name: /The Republic/ });
    expect(field).toHaveValue("Repub");

    await router.navigate("/search?q=Plato");
    await waitFor(() => {
      expect(screen.getByLabelText("Search books")).toHaveValue("Plato");
    });
  });

  it("keeps filters in the URL and loads locations for the selected library", async () => {
    const requestedUrls: string[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({
          items: [
            {
              id: libraryId,
              name: "Adana",
              description: null,
              role: "Owner",
              createdAt: "2026-08-24T12:00:00Z",
              joinedAt: "2026-08-24T12:00:00Z",
            },
          ],
          nextCursor: null,
        }),
      ),
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({
          items: [
            { id: locationId, name: "Top shelf", parentLocationId: null },
          ],
        }),
      ),
      http.get("/api/v1/search/books", ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({ items: [searchItem], nextCursor: null });
      }),
    );
    const router = await renderApplication("/search?q=Republic");

    await screen.findByText("The Republic");
    await userEvent.selectOptions(screen.getByLabelText("Library"), libraryId);
    await waitFor(() => {
      expect(
        screen.getByRole("option", { name: "Top shelf" }),
      ).toBeInTheDocument();
    });
    await userEvent.selectOptions(
      screen.getByLabelText("Location"),
      locationId,
    );
    await userEvent.click(screen.getByRole("button", { name: "Read" }));

    await waitFor(() => {
      const latest = new URL(requestedUrls.at(-1) ?? "http://invalid");
      expect(latest.searchParams.get("libraryId")).toBe(libraryId);
      expect(latest.searchParams.get("locationId")).toBe(locationId);
      expect(latest.searchParams.get("readingStatus")).toBe("Completed");
    });
    expect(screen.getByRole("button", { name: "Read" })).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    expect(router.state.location.search).toContain(`libraryId=${libraryId}`);
    expect(router.state.location.search).toContain(`locationId=${locationId}`);
    expect(router.state.location.search).toContain("show=finished");
  });

  it("browses without a query and combines statuses for unfinished books", async () => {
    const requestedUrls: string[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/search/books", ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [searchItem],
          nextCursor: null,
          totalCount: 1,
        });
      }),
    );
    const router = await renderApplication();

    // Opening the screen lists every book, newest first.
    expect(await screen.findByText("The Republic")).toBeVisible();
    expect(screen.getByText("1 book")).toBeVisible();
    expect(
      new URL(requestedUrls.at(-1) ?? "http://invalid").searchParams.has(
        "query",
      ),
    ).toBe(false);

    await userEvent.click(screen.getByRole("button", { name: "Not finished" }));
    await waitFor(() => {
      const latest = new URL(requestedUrls.at(-1) ?? "http://invalid");
      expect(latest.searchParams.get("readingStatus")).toBe(
        "NotStarted,Reading,Paused,Abandoned",
      );
      expect(latest.searchParams.has("query")).toBe(false);
    });
    expect(router.state.location.search).toBe("?show=unfinished");

    // A query narrows the shelf; clearing it browses the shelf again.
    const input = screen.getByLabelText("Search books");
    await userEvent.type(input, "Republic");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    await waitFor(() => {
      expect(
        new URL(requestedUrls.at(-1) ?? "http://invalid").searchParams.get(
          "query",
        ),
      ).toBe("Republic");
    });
    await userEvent.clear(input);
    await waitFor(() => {
      expect(router.state.location.search).toBe("?show=unfinished");
      expect(
        new URL(requestedUrls.at(-1) ?? "http://invalid").searchParams.has(
          "query",
        ),
      ).toBe(false);
    });

    await userEvent.click(screen.getByRole("button", { name: "All" }));
    await waitFor(() => {
      expect(router.state.location.search).toBe("");
    });

    // Title order is a filter like the others: in the URL and the request.
    await userEvent.selectOptions(screen.getByLabelText("Order"), "title");
    await waitFor(() => {
      expect(
        new URL(requestedUrls.at(-1) ?? "http://invalid").searchParams.get(
          "sort",
        ),
      ).toBe("title");
    });
    expect(router.state.location.search).toBe("?sort=title");
  });
});
