import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import { deriveLocalPartitionName } from "../../offline/dexieLocalDataStore";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  authenticatedMe as authenticatedMeHandler,
  type mockAccount,
} from "../../test/mocks/identityHandlers";

const readingId = "0198ba45-4b40-7d87-b299-5099e34e0a01";
const attemptId = "0198ba45-4b40-7d87-b299-5099e34e0a02";
const catalogEntryId = "0198ba45-4b40-7d87-b299-5099e34e0a03";
const copyId = "0198ba45-4b40-7d87-b299-5099e34e0a04";
const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0a05";
const readingTestAccountId =
  "00000000-0000-0000-0000-0000000000c3" as typeof mockAccount.accountId;

function authenticatedMe() {
  return authenticatedMeHandler({ accountId: readingTestAccountId });
}

const attempt = {
  id: attemptId,
  editionId: catalogEntryId,
  copyId,
  status: "Reading" as const,
  startedOn: "2026-08-17",
  finishedOn: null,
  trashedAt: null,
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

afterEach(async () => {
  cleanup();
  await deleteReadingPartition();
  window.localStorage.clear();
});

async function deleteReadingPartition(): Promise<void> {
  const name = await deriveLocalPartitionName({
    accountId: readingTestAccountId,
    instanceOrigin: window.location.origin,
  });
  await new Promise<void>((resolve, reject) => {
    const request = indexedDB.deleteDatabase(name);
    let blockedTimeout: number | undefined;
    request.onsuccess = () => {
      window.clearTimeout(blockedTimeout);
      resolve();
    };
    request.onerror = () => {
      window.clearTimeout(blockedTimeout);
      reject(request.error ?? new Error("Could not delete reading test data."));
    };
    request.onblocked = () => {
      blockedTimeout ??= window.setTimeout(() => {
        reject(new Error("Reading test data deletion was blocked."));
      }, 3_000);
    };
  });
}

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

  it("shows current reading and keeps editing on the detail screen", async () => {
    const currentAttempt = {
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
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings", () =>
        HttpResponse.json({
          items: [
            {
              id: readingId,
              workId: detail.workId,
              title: detail.title,
              activityAt: currentAttempt.updatedAt,
              currentAttempt,
              book: {
                libraryId: "0198ba45-4b40-7d87-b299-5099e34e0b01",
                copyId: "0198ba45-4b40-7d87-b299-5099e34e0b02",
                catalogEntryId: "0198ba45-4b40-7d87-b299-5099e34e0b03",
                coverDesign: "band:7",
              },
            },
            {
              id: "0198ba45-4b40-7d87-b299-5099e34e0b04",
              workId: "0198ba45-4b40-7d87-b299-5099e34e0b05",
              title: "Meditations",
              activityAt: currentAttempt.updatedAt,
              currentAttempt: null,
              book: null,
            },
          ],
          nextCursor: null,
        }),
      ),
    );
    await renderApplication("/reading");

    expect(
      await screen.findByRole("heading", { name: "The Republic" }),
    ).toBeVisible();
    expect(screen.getByText("Page 42")).toBeVisible();
    expect(screen.queryByLabelText("Progress")).not.toBeInTheDocument();
    // The library's chosen generated cover shows on the row.
    expect(
      screen
        .getByRole("link", { name: "The Republic" })
        .closest("li")
        ?.querySelector("[data-book-cover]"),
    ).toHaveClass("cover--band", "cloth-7");
    // The title opens the book; the reading's own page is a separate link.
    expect(screen.getByRole("link", { name: "The Republic" })).toHaveAttribute(
      "href",
      "/libraries/0198ba45-4b40-7d87-b299-5099e34e0b01/copies/0198ba45-4b40-7d87-b299-5099e34e0b02",
    );
    expect(
      screen.getByRole("link", { name: "Progress: The Republic" }),
    ).toHaveAttribute("href", `/reading/${readingId}`);
    // Without an accessible copy, the title falls back to the reading.
    expect(screen.getByRole("link", { name: "Meditations" })).toHaveAttribute(
      "href",
      "/reading/0198ba45-4b40-7d87-b299-5099e34e0b04",
    );
    expect(
      screen.queryByRole("link", { name: "Details: Meditations" }),
    ).not.toBeInTheDocument();
  });

  it("links a reading's page to the book it came from", async () => {
    const book = {
      libraryId: "0198ba45-4b40-7d87-b299-5099e34e0b01",
      copyId: "0198ba45-4b40-7d87-b299-5099e34e0b02",
      catalogEntryId: "0198ba45-4b40-7d87-b299-5099e34e0b03",
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json({ ...detail, book }),
      ),
    );
    await renderApplication(`/reading/${readingId}`);

    expect(
      await screen.findByRole("link", { name: "Open book" }),
    ).toHaveAttribute(
      "href",
      `/libraries/${book.libraryId}/copies/${book.copyId}`,
    );
  });

  it("keeps offline progress across reload and syncs it on reconnect", async () => {
    const online = vi.spyOn(navigator, "onLine", "get").mockReturnValue(false);
    let synced = false;
    const operationIds: string[] = [];
    const syncedProgress = {
      id: "0198ba45-4b40-7d87-b299-5099e34e0aff",
      ordinal: 1,
      unit: "Page" as const,
      value: 55,
      occurredAt: "2026-08-30T12:00:00Z",
      recordedAt: "2026-08-30T12:00:01Z",
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json(
          synced
            ? {
                ...detail,
                attempts: [
                  {
                    ...attempt,
                    latestProgress: syncedProgress,
                    progress: [syncedProgress],
                    revision: 2,
                  },
                ],
              }
            : detail,
        ),
      ),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
      http.put(
        "/api/v1/sync/operations/:operationId/reading-progress",
        ({ params }) => {
          operationIds.push(String(params.operationId));
          synced = true;
          return HttpResponse.json({
            outcome: "Applied",
            resultingRevision: 2,
          });
        },
      ),
    );

    await renderApplication(`/reading/${readingId}`);
    const progress = await screen.findByLabelText("Progress");
    await waitFor(() => {
      expect(progress).toBeEnabled();
    });
    await userEvent.type(progress, "55");
    await userEvent.click(
      screen.getByRole("button", { name: "Save progress" }),
    );

    expect(
      await screen.findByText(
        "Saved on this device. Waiting for a connection.",
      ),
    ).toBeVisible();
    cleanup();

    await renderApplication(`/reading/${readingId}`);
    expect(
      await screen.findByText(
        "Saved on this device. Waiting for a connection.",
      ),
    ).toBeVisible();

    online.mockReturnValue(true);
    window.dispatchEvent(new Event("online"));

    await waitFor(() => {
      expect(operationIds).toHaveLength(1);
    });
    expect(await screen.findAllByText("Page 55")).not.toHaveLength(0);
    await waitFor(() => {
      expect(
        screen.queryByText("Syncing this progress…"),
      ).not.toBeInTheDocument();
    });
    expect(operationIds[0]).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/u,
    );
  });

  it("queues nothing on a device whose data was deleted", async () => {
    window.localStorage.setItem(
      "legivum.local-data-erased.v1",
      JSON.stringify({
        version: 1,
        instanceOrigin: window.location.origin,
        partitionName: await deriveLocalPartitionName({
          accountId: readingTestAccountId,
          instanceOrigin: window.location.origin,
        }),
        state: "erased",
        nonce: "n",
        updatedAt: 1,
      }),
    );
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () => HttpResponse.json(detail)),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
    );
    await renderApplication(`/reading/${readingId}`);
    expect(
      await screen.findByText(/your data on this device was deleted/i),
    ).toBeVisible();
    expect(
      await screen.findByText(
        "Offline-safe saving is unavailable in this browser right now.",
      ),
    ).toBeVisible();
    expect(
      screen.getByRole("button", { name: "Save progress" }),
    ).toBeDisabled();
    const name = await deriveLocalPartitionName({
      accountId: readingTestAccountId,
      instanceOrigin: window.location.origin,
    });
    expect(
      (await indexedDB.databases()).map((database) => database.name),
    ).not.toContain(name);
  });

  it("recovers a conflict with a fresh revision and operation ID", async () => {
    let revision = 1;
    let synced = false;
    const operationIds: string[] = [];
    const requestBodies: unknown[] = [];
    const recoveredProgress = {
      id: "0198ba45-4b40-7d87-b299-5099e34e0afe",
      ordinal: 1,
      unit: "Page" as const,
      value: 60,
      occurredAt: "2026-08-30T12:00:00Z",
      recordedAt: "2026-08-30T12:00:01Z",
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json({
          ...detail,
          attempts: [
            {
              ...attempt,
              latestProgress: synced ? recoveredProgress : null,
              progress: synced ? [recoveredProgress] : [],
              revision,
            },
          ],
        }),
      ),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
      http.put(
        "/api/v1/sync/operations/:operationId/reading-progress",
        async ({ params, request }) => {
          const body = (await request.json()) as { value?: unknown };
          // Only this test's update counts: a drain left over from an earlier
          // test must not take the conflict meant for it.
          if (body.value !== 60) {
            return HttpResponse.json({
              outcome: "Applied",
              resultingRevision: revision,
            });
          }
          operationIds.push(String(params.operationId));
          requestBodies.push(body);
          if (operationIds.length === 1) {
            revision = 2;
            return HttpResponse.json(
              {
                code: "legivum.sync.revision_conflict",
                status: 409,
                traceId: "trace-test",
              },
              { status: 409 },
            );
          }
          revision = 3;
          synced = true;
          return HttpResponse.json({
            outcome: "Applied",
            resultingRevision: 3,
          });
        },
      ),
    );

    await renderApplication(`/reading/${readingId}`);
    // Progress can be typed once the device's own storage is open.
    const progress = await screen.findByLabelText("Progress");
    await waitFor(() => {
      expect(progress).toBeEnabled();
    });
    await userEvent.type(progress, "60");
    expect(progress).toHaveValue(60);
    await userEvent.click(
      screen.getByRole("button", { name: "Save progress" }),
    );
    // The conflict travels through the durable outbox; allow a slow runner.
    expect(
      await screen.findByText(
        "This reading changed elsewhere. Your progress is still safe here.",
        undefined,
        { timeout: 5_000 },
      ),
    ).toBeVisible();

    await userEvent.click(
      screen.getByRole("button", {
        name: "Refresh and try as a new update",
      }),
    );

    await waitFor(() => {
      expect(operationIds).toHaveLength(2);
    });
    expect(operationIds[1]).not.toBe(operationIds[0]);
    expect(requestBodies).toMatchObject([
      { expectedRevision: "1", value: 60 },
      { expectedRevision: "2", value: 60 },
    ]);
    expect(await screen.findAllByText("Page 60")).not.toHaveLength(0);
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
      within(book).getByRole("button", { name: /^Actions for / }),
    );
    await userEvent.click(
      await within(book).findByRole("menuitem", { name: "Start reading" }),
    );

    // Starting from the shelf keeps the reader on the shelf and offers the
    // reading as a follow-up.
    expect(
      await screen.findByText(`Started reading ${detail.title}.`),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe(
      `/libraries/${libraryId}/books`,
    );
    await userEvent.click(screen.getByRole("link", { name: "Open reading" }));
    expect(
      await screen.findByRole("heading", { name: "Current progress" }),
    ).toBeVisible();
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
      await within(book).findByRole("img", { name: "Read" }),
    ).toBeVisible();
    await userEvent.click(
      within(book).getByRole("button", { name: /^Actions for / }),
    );
    expect(
      await within(book).findByRole("menuitem", { name: "Read again" }),
    ).toBeEnabled();
    expect(
      within(book).queryByRole("menuitem", { name: "Mark as read" }),
    ).not.toBeInTheDocument();
  });

  it("shows the book's own cover on the page of its reading", async () => {
    let asked = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json({
          ...detail,
          book: { libraryId, catalogEntryId, copyId, coverDesign: null },
        }),
      ),
      http.get(
        `/api/v1/libraries/${libraryId}/catalog-entries/${catalogEntryId}/cover`,
        () => {
          asked += 1;
          return HttpResponse.json({
            revision: 0,
            present: false,
            canEdit: true,
            width: null,
            height: null,
          });
        },
      ),
    );
    await renderApplication(`/reading/${readingId}`);
    await screen.findByRole("heading", { name: "The Republic" });
    await waitFor(() => {
      expect(asked).toBeGreaterThan(0);
    });
  });

  it("shows a persistent live timer and the stopped session interval", async () => {
    const sessionId = "0198ba45-4b40-7d87-b299-5099e34e0a08";
    const startedAt = new Date(Date.now() - 10_000).toISOString();
    const endedAt = new Date().toISOString();
    let progressBody: unknown;
    let stopped = false;
    let readingDetailCalls = 0;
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
      http.get("/api/v1/readings/:readingId", () => {
        readingDetailCalls += 1;
        return HttpResponse.json(sessionDetail);
      }),
      http.get("/api/v1/reading-sessions", ({ request }) => {
        return HttpResponse.json(
          !stopped ||
            new URL(request.url).searchParams.get("trashed") === "true"
            ? { active: null, items: [], nextCursor: null }
            : {
                active: null,
                nextCursor: null,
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
                    timesKnown: true,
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
            timesKnown: true,
            revision: 1,
          },
          { status: 201 },
        ),
      ),
      http.post("/api/v1/reading-sessions/:sessionId/stop", () => {
        stopped = true;
        return HttpResponse.json({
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
          timesKnown: true,
          revision: 2,
        });
      }),
      http.put(
        "/api/v1/sync/operations/:operationId/reading-progress",
        async ({ request }) => {
          progressBody = await request.clone().json();
          return HttpResponse.json({
            outcome: "Applied",
            resultingRevision: 2,
          });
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
    await waitFor(() => {
      expect(
        screen.queryByLabelText("Ending position"),
      ).not.toBeInTheDocument();
    });

    expect(
      screen.getByText("Session saved: Less than a minute."),
    ).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Show reading days" }),
    );
    expect(screen.getByRole("tab", { name: "History" })).toHaveFocus();
    // The history shows it; the note field of the other tab holds it too.
    expect(
      screen.getByText("Compared the opening argument", {
        ignore: "textarea",
      }),
    ).toBeVisible();
    await waitFor(() => {
      expect(progressBody).toEqual({
        expectedRevision: "1",
        observedAt: endedAt,
        readingAttemptId: attemptId,
        unit: "Page",
        value: 42,
      });
    });
    await waitFor(() => {
      expect(readingDetailCalls).toBeGreaterThan(1);
    });
  });

  it("confirms completion and lets the user reopen it from History", async () => {
    let status: "Reading" | "Completed" | "Paused" = "Reading";
    let revision = 1;
    let statusCalls = 0;
    const currentDetail = () => ({
      ...detail,
      attempts: [
        {
          ...attempt,
          status,
          revision,
          finishedOn: status === "Completed" ? "2026-08-17" : null,
        },
      ],
    });
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json(currentDetail()),
      ),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
      http.put(
        "/api/v1/reading-attempts/:attemptId/status",
        async ({ request }) => {
          statusCalls += 1;
          expect(await request.clone().json()).toEqual({
            expectedRevision: 1,
            status: "Completed",
            finishedOn: null,
          });
          status = "Completed";
          revision = 2;
          return HttpResponse.json(currentDetail().attempts[0]);
        },
      ),
      http.post("/api/v1/reading-attempts/:attemptId/reopen", () => {
        status = "Paused";
        revision = 3;
        return HttpResponse.json(currentDetail().attempts[0]);
      }),
    );
    await renderApplication(`/reading/${readingId}`);

    await userEvent.click(await screen.findByText("Finish or abandon reading"));
    await userEvent.click(screen.getByRole("button", { name: "Complete" }));
    expect(statusCalls).toBe(0);
    expect(
      screen.getByRole("heading", { name: "Finish this reading?" }),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Confirm" }));

    await userEvent.click(await screen.findByRole("tab", { name: "History" }));
    expect(await screen.findByText("Completed")).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Reopen" }));
    await userEvent.click(await screen.findByRole("tab", { name: "Reading" }));
    expect(
      await screen.findByRole("heading", { name: "Current progress" }),
    ).toBeVisible();
  });

  it("associates reading tabs with panels and supports keyboard navigation", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () => HttpResponse.json(detail)),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
    );
    await renderApplication(`/reading/${readingId}`);

    const readingTab = await screen.findByRole("tab", { name: "Reading" });
    const historyTab = screen.getByRole("tab", { name: "History" });
    expect(readingTab).toHaveAttribute(
      "aria-controls",
      "reading-detail-panel-reading",
    );
    expect(historyTab).toHaveAttribute(
      "aria-controls",
      "reading-detail-panel-history",
    );
    const readingPanel = document.getElementById(
      "reading-detail-panel-reading",
    );
    const historyPanel = document.getElementById(
      "reading-detail-panel-history",
    );
    expect(readingPanel).toHaveAttribute(
      "aria-labelledby",
      "reading-detail-tab-reading",
    );
    expect(historyPanel).toHaveAttribute(
      "aria-labelledby",
      "reading-detail-tab-history",
    );
    expect(readingPanel).not.toHaveAttribute("hidden");
    expect(historyPanel).toHaveAttribute("hidden");
    expect(readingPanel).toBeVisible();
    expect(historyPanel).not.toBeVisible();

    readingTab.focus();
    await userEvent.keyboard("{ArrowRight}");
    expect(historyTab).toHaveFocus();
    expect(historyTab).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tabpanel", { name: "History" })).toBeVisible();
    expect(readingPanel).toHaveAttribute("hidden");
    expect(historyPanel).not.toHaveAttribute("hidden");
    expect(readingPanel).not.toBeVisible();
    expect(historyPanel).toBeVisible();

    await userEvent.keyboard("{Home}");
    expect(readingTab).toHaveFocus();
    expect(readingTab).toHaveAttribute("aria-selected", "true");
    await userEvent.keyboard("{End}");
    expect(historyTab).toHaveFocus();
  });

  it("shows an unknown finish date and accepts only the year", async () => {
    let finishedYear: number | null = null;
    let revision = 1;
    const historyDetail = () => ({
      ...detail,
      attempts: [
        {
          ...attempt,
          status: "Completed" as const,
          startedOn: null,
          finishedOn: null,
          finishedYear,
          revision,
        },
      ],
    });
    let correction: unknown;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json(historyDetail()),
      ),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
      http.post(
        "/api/v1/reading-attempts/:attemptId/history",
        async ({ request }) => {
          correction = await request.clone().json();
          finishedYear = 2023;
          revision = 2;
          return HttpResponse.json(historyDetail().attempts[0]);
        },
      ),
    );
    await renderApplication(`/reading/${readingId}?tab=history`);

    expect(await screen.findByText("Date unknown")).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Edit" }));
    const known = screen.getByLabelText("When did it end?");
    expect(known).toHaveValue("nothing");
    expect(screen.queryByLabelText("Finished on")).not.toBeInTheDocument();
    await userEvent.selectOptions(known, "year");
    await userEvent.type(screen.getByLabelText("Year finished"), "2023");
    await userEvent.click(screen.getByRole("button", { name: "Save changes" }));

    expect(await screen.findByText("2023")).toBeVisible();
    expect(correction).toEqual({
      expectedRevision: 1,
      status: "Completed",
      startedOn: null,
      finishedOn: null,
      finishedYear: 2023,
    });
  });

  it("moves history to recoverable trash and restores it", async () => {
    let trashedAt: string | null = null;
    let revision = 1;
    const historyDetail = () => ({
      ...detail,
      attempts: [
        {
          ...attempt,
          status: "Completed" as const,
          finishedOn: "2026-08-17",
          trashedAt,
          revision,
        },
      ],
    });
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/readings/:readingId", () =>
        HttpResponse.json(historyDetail()),
      ),
      http.get("/api/v1/reading-sessions", () =>
        HttpResponse.json({ active: null, items: [], nextCursor: null }),
      ),
      http.post("/api/v1/reading-attempts/:attemptId/trash", () => {
        trashedAt = "2026-08-18T12:00:00Z";
        revision = 2;
        return HttpResponse.json(historyDetail().attempts[0]);
      }),
      http.post("/api/v1/reading-attempts/:attemptId/restore", () => {
        trashedAt = null;
        revision = 3;
        return HttpResponse.json(historyDetail().attempts[0]);
      }),
    );
    await renderApplication(`/reading/${readingId}`);

    await userEvent.click(await screen.findByRole("tab", { name: "History" }));
    await userEvent.click(
      screen.getByRole("button", { name: "Move to trash" }),
    );
    expect(screen.getByText("Move this reading to trash?")).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Confirm move to trash" }),
    );

    expect(await screen.findByRole("heading", { name: "Trash" })).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Restore" }));
    await waitFor(() => {
      expect(
        screen.queryByRole("button", { name: "Restore" }),
      ).not.toBeInTheDocument();
    });
    expect(await screen.findByText("Completed")).toBeVisible();
  });
});
