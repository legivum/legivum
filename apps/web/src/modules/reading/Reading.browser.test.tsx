import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const readingId = "0198ba45-4b40-7d87-b299-5099e34e0a01";
const attemptId = "0198ba45-4b40-7d87-b299-5099e34e0a02";
const catalogEntryId = "0198ba45-4b40-7d87-b299-5099e34e0a03";
const copyId = "0198ba45-4b40-7d87-b299-5099e34e0a04";
const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0a05";

const attempt = {
  id: attemptId,
  editionId: catalogEntryId,
  copyId,
  status: "Reading" as const,
  startedOn: "2026-08-17",
  finishedOn: null,
  revision: 1,
  createdAt: "2026-08-17T12:00:00Z",
  updatedAt: "2026-08-17T12:00:00Z",
  latestProgress: null,
  progress: [],
  isProgressTruncated: false,
};

const detail = {
  id: readingId,
  workId: "0198ba45-4b40-7d87-b299-5099e34e0a06",
  title: "The Republic",
  createdAt: "2026-08-17T12:00:00Z",
  updatedAt: "2026-08-17T12:00:00Z",
  attempts: [attempt],
  isHistoryTruncated: false,
};

afterEach(() => {
  cleanup();
  window.localStorage.clear();
});

async function renderApplication(initialEntry: string) {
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

describe("reading", () => {
  it("renders the empty reading state in Turkish", async () => {
    window.localStorage.setItem("legivum.language", "tr");
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    await renderApplication("/reading");

    expect(
      await screen.findByRole("heading", { name: "Henüz okuma geçmişi yok" }),
    ).toBeVisible();
    expect(screen.getByRole("link", { name: "Bir kitap seç" })).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "tr");
  });

  it("shows current reading and appends progress with optimistic revision", async () => {
    let sentBody: unknown;
    let sentCsrf: string | null = null;
    let listCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings", () => {
        listCalls += 1;
        const currentAttempt =
          listCalls === 1
            ? attempt
            : {
                ...attempt,
                revision: 2,
                latestProgress: {
                  id: "0198ba45-4b40-7d87-b299-5099e34e0a07",
                  ordinal: 1,
                  unit: "Page" as const,
                  value: 42,
                  occurredAt: "2026-08-17T12:30:00Z",
                  recordedAt: "2026-08-17T12:30:00Z",
                },
              };
        return HttpResponse.json({
          items: [
            {
              id: readingId,
              workId: detail.workId,
              title: detail.title,
              activityAt: currentAttempt.updatedAt,
              currentAttempt,
            },
          ],
          nextCursor: null,
        });
      }),
      http.post(
        "/api/v1/reading-attempts/:attemptId/progress",
        async ({ request }) => {
          sentCsrf = request.headers.get("x-csrf-token");
          sentBody = await request.clone().json();
          return HttpResponse.json({ ...attempt, revision: 2 });
        },
      ),
    );
    await renderApplication("/reading");

    expect(
      await screen.findByRole("heading", { name: "The Republic" }),
    ).toBeVisible();
    await userEvent.type(screen.getByLabelText("Progress"), "42");
    await userEvent.click(
      screen.getByRole("button", { name: "Save progress" }),
    );

    expect(await screen.findByText("Page 42")).toBeVisible();
    expect(sentCsrf).toBe("csrf-token-value");
    expect(sentBody).toEqual({
      expectedRevision: 1,
      unit: "Page",
      value: 42,
      occurredAt: null,
    });
  });

  it("starts from a library book and opens its personal reading history", async () => {
    let startBody: unknown;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({
          items: [
            {
              id: copyId,
              catalogEntryId,
              workId: detail.workId,
              title: detail.title,
              subtitle: null,
              isbn: null,
              format: "Print",
              medium: "Physical",
              scope: "Local",
              sharedEditionId: null,
              authors: ["Plato"],
              translators: [],
              state: "Active",
              revision: 1,
              createdAt: detail.createdAt,
            },
          ],
          nextCursor: null,
        }),
      ),
      http.post("/api/v1/readings", async ({ request }) => {
        startBody = await request.clone().json();
        return HttpResponse.json(detail, { status: 201 });
      }),
      http.get("/api/v1/readings/:readingId", () => HttpResponse.json(detail)),
    );
    const router = await renderApplication(`/libraries/${libraryId}/books`);

    const book = await screen.findByRole("article", { name: detail.title });
    await userEvent.click(
      await within(book).findByRole("button", {
        name: "Set as currently reading",
      }),
    );

    expect(await screen.findByText("Reading 1")).toBeVisible();
    expect(router.state.location.pathname).toBe(`/reading/${readingId}`);
    expect(startBody).toEqual({
      targetKind: "LibraryCatalogEntry",
      targetId: catalogEntryId,
      copyId,
      startedOn: null,
      status: "Reading",
      finishedOn: null,
    });
  });

  it("shows a completed book as read and offers a reread instead of marking it again", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({
          items: [
            {
              id: copyId,
              catalogEntryId,
              workId: detail.workId,
              title: detail.title,
              subtitle: null,
              isbn: null,
              format: "Print",
              medium: "Physical",
              scope: "Local",
              sharedEditionId: null,
              authors: ["Plato"],
              translators: [],
              state: "Active",
              revision: 1,
              createdAt: detail.createdAt,
            },
          ],
          nextCursor: null,
        }),
      ),
      http.get("/api/v1/reading-states", () =>
        HttpResponse.json({
          items: [
            {
              workId: detail.workId,
              readingId,
              currentStatus: null,
              hasCompleted: true,
            },
          ],
        }),
      ),
    );
    await renderApplication(`/libraries/${libraryId}/books`);

    const book = await screen.findByRole("article", { name: detail.title });
    expect(
      await within(book).findByText("Read", { exact: true }),
    ).toBeVisible();
    expect(
      within(book).getByRole("button", { name: "Read again" }),
    ).toBeVisible();
    expect(
      within(book).queryByRole("button", { name: "Mark as read" }),
    ).not.toBeInTheDocument();
  });

  it("shows a persistent live timer and the stopped session interval", async () => {
    const sessionId = "0198ba45-4b40-7d87-b299-5099e34e0a08";
    const startedAt = new Date(Date.now() - 10_000).toISOString();
    const endedAt = new Date().toISOString();
    let progressBody: unknown;
    let listCalls = 0;
    const sessionDetail = {
      ...detail,
      attempts: [
        {
          ...attempt,
          latestProgress: {
            id: "0198ba45-4b40-7d87-b299-5099e34e0a09",
            ordinal: 1,
            unit: "Page" as const,
            value: 20,
            occurredAt: "2026-08-17T12:30:00Z",
            recordedAt: "2026-08-17T12:30:00Z",
          },
        },
      ],
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json(sessionDetail),
      ),
      http.get("/api/v1/reading-sessions", () => {
        listCalls += 1;
        return HttpResponse.json(
          listCalls === 1
            ? { active: null, items: [] }
            : {
                active: null,
                items: [
                  {
                    id: sessionId,
                    readingId,
                    readingTitle: detail.title,
                    startedAt,
                    endedAt,
                    durationSeconds: 10,
                    timeZoneId: "Europe/Istanbul",
                    utcOffsetMinutes: 180,
                    note: "Compared the opening argument",
                    source: "Web",
                    revision: 2,
                  },
                ],
              },
        );
      }),
      http.post("/api/v1/reading-sessions", () =>
        HttpResponse.json(
          {
            id: sessionId,
            readingId,
            readingTitle: detail.title,
            startedAt,
            endedAt: null,
            durationSeconds: null,
            timeZoneId: "Europe/Istanbul",
            utcOffsetMinutes: 180,
            note: null,
            source: "Web",
            revision: 1,
          },
          { status: 201 },
        ),
      ),
      http.post("/api/v1/reading-sessions/:sessionId/stop", () =>
        HttpResponse.json({
          id: sessionId,
          readingId,
          readingTitle: detail.title,
          startedAt,
          endedAt,
          durationSeconds: 10,
          timeZoneId: "Europe/Istanbul",
          utcOffsetMinutes: 180,
          note: "Compared the opening argument",
          source: "Web",
          revision: 2,
        }),
      ),
      http.post(
        "/api/v1/reading-attempts/:attemptId/progress",
        async ({ request }) => {
          progressBody = await request.clone().json();
          return HttpResponse.json({ ...attempt, revision: 2 });
        },
      ),
    );
    await renderApplication(`/reading/${readingId}`);

    await userEvent.click(
      await screen.findByRole("button", { name: "Start session" }),
    );
    expect(await screen.findByText("Live")).toBeVisible();
    expect(screen.getByText(/00:00:1\d/)).toBeVisible();
    await userEvent.type(
      screen.getByLabelText("Session note (optional)"),
      "Compared the opening argument",
    );
    await userEvent.click(screen.getByRole("button", { name: "Stop session" }));

    const endingPosition = await screen.findByLabelText("Ending position");
    expect(endingPosition).toHaveValue(20);
    await userEvent.clear(endingPosition);
    await userEvent.type(endingPosition, "42");
    await userEvent.click(
      screen.getByRole("button", { name: "Save session progress" }),
    );

    expect(
      await screen.findByRole("heading", { name: "Recent sessions" }),
    ).toBeVisible();
    expect(screen.getByText("00:00:10")).toBeVisible();
    expect(screen.getByText("Compared the opening argument")).toBeVisible();
    expect(progressBody).toEqual({
      expectedRevision: 1,
      unit: "Page",
      value: 42,
      occurredAt: endedAt,
    });
  });
});
