import { readFile } from "node:fs/promises";

import type { Route } from "@playwright/test";

import { expect, test } from "./fixtures";
import { breadcrumb, openBookActions } from "./ui";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0a05";
const readingId = "0198ba45-4b40-7d87-b299-5099e34e0a01";
const attemptId = "0198ba45-4b40-7d87-b299-5099e34e0a02";
const catalogEntryId = "0198ba45-4b40-7d87-b299-5099e34e0a03";
const copyId = "0198ba45-4b40-7d87-b299-5099e34e0a04";

test("start a reading, record progress, and keep the attempt in personal history", async ({
  page,
  books,
  context,
}) => {
  books.itemsByLibrary[libraryId] = [
    {
      id: copyId,
      catalogEntryId,
      workId: "0198ba45-4b40-7d87-b299-5099e34e0a06",
      title: "The Republic",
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
      createdAt: "2026-08-17T12:00:00Z",
    },
  ];

  let revision = 1;
  let status: "Reading" | "Paused" | "Completed" | "Abandoned" = "Reading";
  let latestProgress: null | {
    id: string;
    ordinal: number;
    unit: "Page";
    value: number;
    occurredAt: string;
    recordedAt: string;
  } = null;
  let rating: null | { stars: number; revision: number; updatedAt: string } =
    null;
  let startCsrf: string | undefined;
  let mutationCsrf: string | undefined;
  let sessionCsrf: string | undefined;
  let activeSession = false;
  let stoppedSession = false;
  const sessionId = "0198ba45-4b40-7d87-b299-5099e34e0a08";
  const sessionStartedAt = new Date(Date.now() - 5_000).toISOString();
  const sessionEndedAt = new Date().toISOString();

  const attempt = () => ({
    id: attemptId,
    editionId: catalogEntryId,
    copyId,
    status,
    startedOn: "2026-08-17",
    finishedOn: status === "Completed" ? "2026-08-17" : null,
    trashedAt: null,
    revision,
    createdAt: "2026-08-17T12:00:00Z",
    updatedAt: "2026-08-17T12:30:00Z",
    latestProgress,
    progress: latestProgress === null ? [] : [latestProgress],
    isProgressTruncated: false,
  });
  const detail = () => ({
    id: readingId,
    workId: "0198ba45-4b40-7d87-b299-5099e34e0a06",
    title: "The Republic",
    createdAt: "2026-08-17T12:00:00Z",
    updatedAt: "2026-08-17T12:30:00Z",
    attempts: [attempt()],
    isHistoryTruncated: false,
    rating,
  });
  await page.route("**/api/v1/work-ratings/*", async (route) => {
    const body = route.request().postDataJSON() as { stars: number };
    rating = {
      stars: body.stars,
      revision: 1,
      updatedAt: "2026-08-17T12:30:00Z",
    };
    return route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify(rating),
    });
  });

  await page.route("**/api/v1/readings**", async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (request.method() === "POST" && path === "/api/v1/readings") {
      startCsrf = request.headers()["x-csrf-token"];
      return route.fulfill({
        status: 201,
        contentType: "application/json",
        body: JSON.stringify(detail()),
      });
    }
    if (
      request.method() === "GET" &&
      path === `/api/v1/readings/${readingId}`
    ) {
      return route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify(detail()),
      });
    }
    if (request.method() === "GET" && path === "/api/v1/readings") {
      return route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: [
            {
              id: readingId,
              workId: detail().workId,
              title: detail().title,
              activityAt: detail().updatedAt,
              currentAttempt:
                status === "Reading" || status === "Paused" ? attempt() : null,
            },
          ],
          nextCursor: null,
        }),
      });
    }
    return route.fallback();
  });
  await page.route("**/api/v1/reading-attempts/**", async (route) => {
    const request = route.request();
    mutationCsrf = request.headers()["x-csrf-token"];
    if (request.url().endsWith("/reopen")) {
      status = "Paused";
      revision += 1;
    } else {
      const body = request.postDataJSON() as { status: typeof status };
      status = body.status;
      revision += 1;
    }
    return route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify(attempt()),
    });
  });
  await page.route(
    "**/api/v1/sync/operations/*/reading-progress",
    async (route) => {
      const request = route.request();
      mutationCsrf = request.headers()["x-csrf-token"];
      const body = request.postDataJSON() as {
        unit: "Page";
        value: number;
      };
      revision += 1;
      latestProgress = {
        id: "0198ba45-4b40-7d87-b299-5099e34e0a07",
        ordinal: 1,
        unit: body.unit,
        value: body.value,
        occurredAt: "2026-08-17T12:30:00Z",
        recordedAt: "2026-08-17T12:30:00Z",
      };
      return route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          outcome: "Applied",
          resultingRevision: revision,
        }),
      });
    },
  );
  await page.route("**/api/v1/reading-sessions**", async (route) => {
    const request = route.request();
    const { pathname: path, searchParams } = new URL(request.url());
    const inTrash = searchParams.get("trashed") === "true";
    const session = {
      id: sessionId,
      readingId,
      readingTitle: "The Republic",
      startedAt: sessionStartedAt,
      endedAt: stoppedSession ? sessionEndedAt : null,
      durationSeconds: stoppedSession ? 5 : null,
      timeZoneId: "Europe/Istanbul",
      utcOffsetMinutes: 180,
      note: stoppedSession ? "Session E2E note" : null,
      source: "Web",
      revision: stoppedSession ? 2 : 1,
      timesKnown: true,
    };
    if (request.method() === "GET" && path === "/api/v1/reading-sessions") {
      return route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          active: activeSession ? session : null,
          items: stoppedSession && !inTrash ? [session] : [],
          nextCursor: null,
        }),
      });
    }
    sessionCsrf = request.headers()["x-csrf-token"];
    if (request.method() === "POST" && path === "/api/v1/reading-sessions") {
      activeSession = true;
      return route.fulfill({
        status: 201,
        contentType: "application/json",
        body: JSON.stringify(session),
      });
    }
    if (request.method() === "POST" && path.endsWith("/stop")) {
      activeSession = false;
      stoppedSession = true;
      return route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({ ...session, endedAt: sessionEndedAt }),
      });
    }
    return route.fallback();
  });

  await page.goto(`/libraries/${libraryId}/books`);
  const card = await openBookActions(page, "The Republic");
  await card.getByRole("menuitem", { name: "Start reading" }).click();
  await expect(page.getByText("Started reading The Republic.")).toBeVisible();
  await page.getByRole("link", { name: "Open reading" }).click();
  await expect(page).toHaveURL(`/reading/${readingId}`);
  await expect(
    page.getByRole("heading", { name: "Current progress" }),
  ).toBeVisible();
  expect(startCsrf).toBe("csrf-token-value");

  await page.getByRole("button", { name: "Start session" }).click();
  await expect(page.getByText("Live")).toBeVisible();
  await expect(page.getByText(/00:00:0[5-9]/)).toBeVisible();
  await page.getByRole("button", { name: "Add a session note" }).click();
  await page.getByLabel("Session note (optional)").fill("Session E2E note");
  await page.getByRole("button", { name: "Stop session" }).click();
  await expect(
    page.getByText("Session ended · Less than a minute"),
  ).toBeVisible();
  await page.getByRole("button", { name: "Skip" }).click();
  await page.getByRole("tab", { name: "History" }).click();
  await expect(page.getByText("Session E2E note")).toBeVisible();
  await page.getByRole("tab", { name: "Reading" }).click();
  expect(sessionCsrf).toBe("csrf-token-value");

  // Chromium lets the mocked server answer although the browser is offline.
  const noServer = (route: Route) => route.abort("internetdisconnected");
  await context.setOffline(true);
  await page.route("**/api/v1/**", noServer);
  await page.getByLabel("Progress", { exact: true }).fill("42");
  await page.getByRole("button", { name: "Save progress" }).click();
  const currentProgressCard = page.getByRole("article").filter({
    has: page.getByRole("heading", { name: "Current progress" }),
  });
  const pageOnCard = currentProgressCard
    .getByText("Page 42", { exact: true })
    .first();
  // Nothing but a small sign; what waits is told by whoever asks.
  const offline = page.getByRole("button", { name: "Offline" });
  const openSync = async () => {
    await page.getByRole("button", { name: "Account" }).click();
    await page.getByRole("menuitem", { name: "Sync" }).click();
    return page.getByRole("dialog", { name: "Sync" });
  };
  await expect(pageOnCard).toBeVisible();
  await expect(offline).toBeVisible();
  const sync = await openSync();
  await expect(sync.getByText(/^1 change waits\./u)).toBeVisible();
  await sync.getByRole("button", { name: "Close" }).click();
  expect(latestProgress).toBeNull();

  await page.unroute("**/api/v1/**", noServer);
  await context.setOffline(false);
  await expect
    .poll(() => mutationCsrf, { timeout: 15_000 })
    .toBe("csrf-token-value");
  await expect.poll(() => latestProgress?.value).toBe(42);
  await expect(offline).toBeHidden();
  await page.reload();
  await expect(pageOnCard).toBeVisible();
  await openSync();
  await expect(sync.getByText("Nothing waits to be sent.")).toBeVisible();
  await sync.getByRole("button", { name: "Close" }).click();

  await page.getByText("Finish or abandon reading").click();
  await page.getByRole("button", { name: "Complete" }).click();
  await expect(
    page.getByRole("heading", { name: "Finish this reading?" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Confirm" }).click();
  // The rating is offered where the reader is, and takes quarter stars.
  await expect(page.getByText("How many stars for this book?")).toBeVisible();
  const stars = page.getByRole("slider", { name: "Your rating" });
  await expect(stars).toBeFocused();
  await expect(stars).toBeInViewport();
  const box = await stars.boundingBox();
  if (box === null) throw new Error("The stars have no size.");
  await stars.click({ position: { x: box.width * 0.85, y: box.height / 2 } });
  await expect.poll(() => rating?.stars).toBe(4.25);
  await expect(stars).toHaveAttribute("aria-valuetext", "4.25 of 5 stars");
  await page.getByRole("tab", { name: "History" }).click();
  await expect(page.getByText("Completed", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Reopen" }).click();
  await page.getByRole("tab", { name: "Reading" }).click();
  await expect(
    page.getByRole("heading", { name: "Current progress" }),
  ).toBeVisible();
  await breadcrumb(page, "Reading").click();
  await expect(
    page.getByRole("heading", { name: "Past readings" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "The Republic" }),
  ).toBeVisible();

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});

test("saves a quote as a picture from the page of all notes", async ({
  page,
}) => {
  const id = (end: string) => `0198ba45-4b40-7d87-b299-5099e34e0${end}`;
  const at = "2026-08-17T12:00:00Z";
  const book = {
    libraryId: id("a05"),
    copyId: id("b03"),
    catalogEntryId: id("b04"),
    coverDesign: null,
  };
  const item = (end: string, title: string, quote: string) => ({
    note: {
      id: id(end),
      workId: id("b06"),
      quote,
      text: null,
      page: 47,
      revision: 1,
      createdAt: at,
      updatedAt: at,
    },
    title,
    book,
  });
  await page.route("**/api/v1/reading-notes**", (route) =>
    route.fulfill({
      json: {
        items: [
          item("c01", "Gece Bekçisi", "İnsan ışığı söndürünce değil"),
          item("c02", "Avlu", "Yağmur indi avluya"),
        ],
        nextCursor: null,
      },
    }),
  );
  await page.route(`**/copies/${book.copyId}`, (route) =>
    route.fulfill({
      json: {
        catalogEntryId: book.catalogEntryId,
        authors: ["Nağme Işıker"],
        coverDesign: null,
      },
    }),
  );
  await page.route(`**/catalog-entries/${book.catalogEntryId}/cover`, (route) =>
    route.fulfill({
      json: { present: false, spinePresent: false, revision: 0 },
    }),
  );
  await page.goto("/reading/notes");
  // A link of another note must not lie on this button.
  await page.getByRole("button", { name: "Note actions" }).first().click();
  await page.getByRole("menuitem", { name: "Share as a picture" }).click();
  await expect(
    page.getByRole("img", { name: /İnsan ışığı söndürünce değil/u }),
  ).toBeVisible();
  const downloading = page.waitForEvent("download");
  await page.getByRole("button", { name: "Save the picture" }).click();
  const download = await downloading;
  expect(download.suggestedFilename()).toBe("Gece Bekçisi.jpg");
  const bytes = await readFile(await download.path());
  expect([...bytes.subarray(0, 3)]).toEqual([0xff, 0xd8, 0xff]);
  await expect(page.getByText("The picture was saved.")).toBeVisible();
});
