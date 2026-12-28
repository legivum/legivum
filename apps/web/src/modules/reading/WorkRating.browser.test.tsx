import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0b05";
const copyId = "0198ba45-4b40-7d87-b299-5099e34e0b04";
const workId = "0198ba45-4b40-7d87-b299-5099e34e0b06";
const readingId = "0198ba45-4b40-7d87-b299-5099e34e0b01";
const createdAt = "2026-08-17T12:00:00Z";

const copy = {
  id: copyId,
  catalogEntryId: "0198ba45-4b40-7d87-b299-5099e34e0b03",
  title: "İnce Memed",
  subtitle: null,
  isbn: null,
  format: "Print",
  medium: "Physical",
  scope: "Local",
  authors: ["Yaşar Kemal"],
  state: "Active",
  location: null,
  condition: null,
  binding: null,
  acquiredOn: null,
  acquisitionSource: null,
  note: null,
  coverDesign: null,
  revision: 1,
  createdAt,
  updatedAt: createdAt,
  canEdit: true,
  edition: {
    workId,
    title: "İnce Memed",
    originalTitle: null,
    publisher: null,
    publicationPlace: null,
    publicationYear: null,
    editionStatement: null,
    editionNumber: null,
    pageCount: null,
    durationSeconds: null,
    authors: ["Yaşar Kemal"],
    translators: [],
    format: "Print",
  },
};

interface StoredRating {
  stars: number;
  revision: number;
  updatedAt: string;
}

// A server that keeps one rating the way the real one does.
function serve(initial: number | null = null, delayMs = 0) {
  const server = {
    rating: null as StoredRating | null,
    completed: false,
    requests: [] as string[],
    csrf: null as string | null,
  };
  if (initial !== null)
    server.rating = { stars: initial, revision: 1, updatedAt: createdAt };
  const conflict = () =>
    HttpResponse.json(
      { code: "legivum.reading.revision_conflict" },
      { status: 409 },
    );
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/libraries/:libraryId/copies/:copyId", () =>
      HttpResponse.json(copy),
    ),
    http.get("/api/v1/libraries/:libraryId/locations", () =>
      HttpResponse.json({ items: [], isTruncated: false }),
    ),
    http.get(
      "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover/content",
      () => HttpResponse.json({}, { status: 404 }),
    ),
    http.get("/api/v1/reading-states", () =>
      HttpResponse.json({
        items:
          server.rating === null && !server.completed
            ? []
            : [
                {
                  workId,
                  readingId: server.completed ? readingId : null,
                  currentStatus: null,
                  hasCompleted: server.completed,
                  rating: server.rating,
                },
              ],
      }),
    ),
    http.post("/api/v1/readings", () => {
      server.completed = true;
      return HttpResponse.json(
        {
          id: readingId,
          workId,
          title: copy.title,
          createdAt,
          updatedAt: createdAt,
          attempts: [],
          isHistoryTruncated: false,
        },
        { status: 201 },
      );
    }),
    http.put("/api/v1/work-ratings/:workId", async ({ request }) => {
      const body = (await request.clone().json()) as {
        stars: number;
        expectedRevision: number | null;
      };
      server.csrf = request.headers.get("x-csrf-token");
      server.requests.push(
        `put ${String(body.stars)} over ${String(body.expectedRevision)}`,
      );
      if (delayMs > 0)
        await new Promise((resolve) => setTimeout(resolve, delayMs));
      if ((server.rating?.revision ?? null) !== body.expectedRevision)
        return conflict();
      server.rating = {
        stars: body.stars,
        revision: (server.rating?.revision ?? 0) + 1,
        updatedAt: createdAt,
      };
      return HttpResponse.json(server.rating);
    }),
    http.delete("/api/v1/work-ratings/:workId", ({ request }) => {
      const expected = new URL(request.url).searchParams.get(
        "expectedRevision",
      );
      server.requests.push(`delete ${String(expected)}`);
      if (String(server.rating?.revision) !== expected) return conflict();
      server.rating = null;
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return server;
}

async function openBook(language: "en" | "tr" = "en") {
  window.localStorage.setItem("legivum.language", language);
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: [`/libraries/${libraryId}/copies/${copyId}`],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
  const slider = await screen.findByRole("slider", {
    name: language === "en" ? "Your rating" : "Puanın",
  });
  return { router, slider };
}

/** Clicks the stars at a share of their width. */
async function clickAt(slider: HTMLElement, share: number) {
  const box = slider.getBoundingClientRect();
  await userEvent.click(slider, {
    position: { x: box.width * share, y: box.height / 2 },
  });
}

// Component tests run without the app's styles (and their fonts); the stars
// only need to stand side by side.
const styles = document.createElement("style");
styles.textContent =
  ".star-rating{display:inline-flex}.star{width:2rem;height:2rem}";

beforeEach(() => {
  document.head.append(styles);
});

afterEach(() => {
  styles.remove();
  cleanup();
  window.localStorage.clear();
});

describe("rating a book", () => {
  it("takes the quarter star under the pointer, replaces it and removes it", async () => {
    const server = serve();
    const { slider } = await openBook();
    expect(slider).toHaveAttribute("aria-valuetext", "Not rated");

    // The first quarter of the third star.
    await clickAt(slider, 0.45);
    await waitFor(() => {
      expect(server.rating?.stars).toBe(2.25);
    });
    expect(server.csrf).toBe("csrf-token-value");
    expect(slider).toHaveAttribute("aria-valuetext", "2.25 of 5 stars");

    await clickAt(slider, 0.99);
    await waitFor(() => {
      expect(server.rating?.stars).toBe(5);
    });

    await userEvent.click(
      screen.getByRole("button", { name: "Remove rating" }),
    );
    await waitFor(() => {
      expect(server.rating).toBeNull();
    });
    expect(server.requests).toEqual([
      "put 2.25 over null",
      "put 5 over 1",
      "delete 2",
    ]);
    expect(slider).toHaveFocus();
    expect(
      screen.queryByRole("button", { name: "Remove rating" }),
    ).not.toBeInTheDocument();
  });

  it("moves by quarters with the keyboard and saves where it stops", async () => {
    const server = serve(4);
    const { slider } = await openBook("tr");
    expect(slider).toHaveAttribute("aria-valuetext", "5 üzerinden 4 yıldız");

    slider.focus();
    await userEvent.keyboard("{ArrowLeft}{ArrowLeft}{ArrowLeft}{ArrowRight}");
    expect(slider).toHaveAttribute("aria-valuenow", "3.5");
    await waitFor(
      () => {
        expect(server.requests).toEqual(["put 3.5 over 1"]);
      },
      { timeout: 3_000 },
    );

    await userEvent.keyboard("{Home}{ArrowLeft}");
    expect(slider).toHaveAttribute("aria-valuetext", "5 üzerinden 0,25 yıldız");
    // Leaving the control saves at once.
    await userEvent.tab();
    await waitFor(() => {
      expect(server.requests).toEqual(["put 3.5 over 1", "put 0.25 over 2"]);
    });
  });

  it("walks by quarters with the buttons and saves once", async () => {
    const server = serve(3);
    const { slider } = await openBook();
    const more = screen.getByRole("button", { name: "A quarter star more" });
    await userEvent.click(more);
    await userEvent.click(more);
    await userEvent.click(more);
    await userEvent.click(
      screen.getByRole("button", { name: "A quarter star less" }),
    );
    expect(slider).toHaveAttribute("aria-valuetext", "3.5 of 5 stars");
    await waitFor(
      () => {
        expect(server.requests).toEqual(["put 3.5 over 1"]);
      },
      { timeout: 3_000 },
    );
  });

  it("takes a half for a tap and a quarter for a slide", async () => {
    const server = serve();
    const { slider } = await openBook();
    const box = slider.getBoundingClientRect();
    const touch = (type: string, share: number) => {
      fireEvent(
        slider,
        new PointerEvent(type, {
          bubbles: true,
          pointerId: 1,
          pointerType: "touch",
          clientX: box.left + box.width * share,
          clientY: box.top + 5,
        }),
      );
    };
    slider.setPointerCapture = () => undefined;
    touch("pointerdown", 0.62);
    touch("pointerup", 0.62);
    await waitFor(() => {
      expect(server.rating?.stars).toBe(3.5);
    });
    touch("pointerdown", 0.2);
    touch("pointermove", 0.62);
    touch("pointerup", 0.62);
    await waitFor(() => {
      expect(server.rating?.stars).toBe(3.25);
    });
  });

  it("sends quick changes one after the other and keeps the last", async () => {
    const server = serve(null, 150);
    const { slider } = await openBook();
    await clickAt(slider, 0.15);
    await clickAt(slider, 0.35);
    await clickAt(slider, 0.75);
    await waitFor(() => {
      expect(server.rating?.stars).toBe(3.75);
    });
    expect(server.requests[0]).toBe("put 0.75 over null");
    expect(server.requests.at(-1)).toMatch(/^put 3.75 over \d$/u);
    expect(slider).toHaveAttribute("aria-valuenow", "3.75");
  });

  it("shows the current rating when it changed elsewhere", async () => {
    const server = serve(2);
    const { slider } = await openBook();
    server.rating = { stars: 3.5, revision: 4, updatedAt: createdAt };
    await clickAt(slider, 0.99);
    expect(
      await screen.findByText(
        "Your rating changed elsewhere. This is the current one.",
      ),
    ).toBeVisible();
    expect(slider).toHaveAttribute("aria-valuenow", "3.5");
  });

  it("goes back to the saved rating when saving fails", async () => {
    serve(2);
    apiWorker.use(
      http.put("/api/v1/work-ratings/:workId", () =>
        HttpResponse.json({}, { status: 500 }),
      ),
    );
    const { slider } = await openBook();
    await clickAt(slider, 0.99);
    expect(
      await screen.findByText("The rating could not be saved. Try again."),
    ).toBeVisible();
    expect(slider).toHaveAttribute("aria-valuenow", "2");
  });

  it("asks for a rating in place after the book is marked as read", async () => {
    const server = serve();
    const { router, slider } = await openBook();
    await userEvent.click(screen.getByRole("button", { name: "Mark as read" }));

    expect(
      await screen.findByText("How many stars for this book?"),
    ).toBeVisible();
    expect(screen.getByText("Read", { exact: true })).toBeVisible();
    expect(router.state.location.pathname).toBe(
      `/libraries/${libraryId}/copies/${copyId}`,
    );
    expect(slider).toHaveFocus();
    await clickAt(slider, 0.85);
    await waitFor(() => {
      expect(server.rating?.stars).toBe(4.25);
    });
    expect(screen.getByText("Your rating")).toBeVisible();
  });

  it("dates a finished book by its reading, never by when it was recorded", async () => {
    serve();
    const item = (id: string, title: string, finish: object) => ({
      id,
      workId: id,
      title,
      activityAt: "2026-12-28T10:00:00Z",
      currentAttempt: null,
      ...finish,
    });
    apiWorker.use(
      http.get("/api/v1/readings", () =>
        HttpResponse.json({
          items: [
            item(readingId, "Dated", { finishedOn: "2024-05-17" }),
            item(copyId, "Year only", { finishedYear: 2019 }),
            item(libraryId, "Unknown", {}),
          ],
          nextCursor: null,
        }),
      ),
    );
    const { router } = await openBook();
    await router.navigate("/reading");
    await screen.findByRole("link", { name: "Dated" });
    expect(screen.getByText("May 17, 2024")).toBeVisible();
    expect(screen.getByText("2019")).toBeVisible();
    expect(screen.queryByText("Dec 28, 2026")).not.toBeInTheDocument();
  });

  it("shows the rating beside finished books only", async () => {
    serve();
    const item = (id: string, title: string, currentAttempt: unknown) => ({
      id,
      workId: id,
      title,
      activityAt: createdAt,
      currentAttempt,
      rating: { stars: 4.5, revision: 1, updatedAt: createdAt },
    });
    apiWorker.use(
      http.get("/api/v1/readings", () =>
        HttpResponse.json({
          items: [
            item(readingId, "Finished book", null),
            item(copyId, "Open book", {
              id: copyId,
              editionId: null,
              copyId: null,
              status: "Reading",
              startedOn: null,
              finishedOn: null,
              trashedAt: null,
              revision: 1,
              createdAt,
              updatedAt: createdAt,
              latestProgress: null,
              progress: [],
              isProgressTruncated: false,
            }),
          ],
          nextCursor: null,
        }),
      ),
    );
    const { router } = await openBook();
    await router.navigate("/reading");
    await screen.findByRole("link", { name: "Finished book" });
    expect(screen.getAllByRole("img", { name: "4.5 of 5 stars" })).toHaveLength(
      1,
    );
  });
});
