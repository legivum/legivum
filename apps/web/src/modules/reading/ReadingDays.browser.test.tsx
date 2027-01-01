import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";
import type { ReadingSession } from "./api/readingApi";
import { deletePartitions } from "../../offline/offlineSessionTestSupport";

const readingId = "0198ba45-4b40-7d87-b299-5099e34e0c01";
const deviceZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

const evening: ReadingSession = {
  id: "0198ba45-4b40-7d87-b299-5099e34e0c02",
  readingId,
  readingTitle: "The Republic",
  // The timer's seconds; the form only shows minutes.
  startedAt: "2026-08-01T17:10:12Z",
  endedAt: "2026-08-01T17:55:40Z",
  durationSeconds: 2_728,
  timeZoneId: "Europe/Istanbul",
  utcOffsetMinutes: 180,
  note: "The cave",
  source: "Web",
  revision: 2,
  timesKnown: true,
};
const morning: ReadingSession = {
  ...evening,
  id: "0198ba45-4b40-7d87-b299-5099e34e0c03",
  startedAt: "2026-08-01T06:00:00Z",
  endedAt: "2026-08-01T06:30:00Z",
  durationSeconds: 1_800,
  note: null,
};
const dayBefore: ReadingSession = {
  ...evening,
  id: "0198ba45-4b40-7d87-b299-5099e34e0c04",
  startedAt: "2026-07-31T20:50:00Z",
  endedAt: "2026-07-31T21:20:00Z",
  durationSeconds: 1_800,
  note: null,
};

afterEach(async () => {
  cleanup();
  // What the layer kept would be sent in the next test.
  await deletePartitions();
  window.localStorage.clear();
});

async function openDays(
  items: readonly ReadingSession[],
  language = "en",
  trashed: readonly ReadingSession[] = [],
) {
  window.localStorage.setItem("legivum.language", language);
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/readings/:readingId", () =>
      HttpResponse.json({
        id: readingId,
        workId: "0198ba45-4b40-7d87-b299-5099e34e0c06",
        title: "The Republic",
        createdAt: "2026-07-01T12:00:00Z",
        updatedAt: "2026-07-01T12:00:00Z",
        attempts: [],
        isHistoryTruncated: false,
      }),
    ),
    http.get("/api/v1/reading-sessions", ({ request }) =>
      HttpResponse.json({
        active: null,
        items: isTrash(request) ? trashed : items,
        nextCursor: null,
      }),
    ),
  );
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: [`/reading/${readingId}`],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
  await userEvent.click(
    await screen.findByRole("tab", { name: /^(History|Geçmiş)$/u }),
  );
}

function isTrash(request: Request): boolean {
  return new URL(request.url).searchParams.get("trashed") === "true";
}

async function openMenuItem(time: RegExp, name: string) {
  await userEvent.click(await screen.findByRole("button", { name: time }));
  await userEvent.click(screen.getByRole("menuitem", { name }));
}

describe("reading days", () => {
  it("groups sessions by the day they started where they were read", async () => {
    await openDays([evening, morning, dayBefore], "tr");

    const heading = await screen.findByRole("heading", {
      name: "1 Ağustos 2026 Cumartesi",
    });
    const day = heading.closest("li");
    if (day === null) throw new Error("The day has no group.");
    expect(within(day).getByText("20:10 – 20:55")).toBeVisible();
    expect(within(day).getByText("09:00 – 09:30")).toBeVisible();
    expect(within(day).getByText("1 sa 15 dk")).toBeVisible();
    expect(within(day).getByText("The cave")).toBeVisible();
    expect(
      screen.getByRole("heading", { name: "31 Temmuz 2026 Cuma" }),
    ).toBeVisible();
    expect(screen.getByText("23:50 – 00:20 (ertesi gün)")).toBeVisible();
  });

  it("adds a past session from a duration, also when the answer is lost", async () => {
    const bodies: Record<string, unknown>[] = [];
    await openDays([]);
    apiWorker.use(
      http.post("/api/v1/reading-sessions/completed", async ({ request }) => {
        const body = (await request.clone().json()) as Record<string, string>;
        bodies.push(body);
        if (bodies.length === 1) return HttpResponse.error();
        return HttpResponse.json(
          {
            ...morning,
            id: body.sessionId,
            startedAt: body.startedAt,
            endedAt: body.endedAt,
            timeZoneId: body.timeZoneId,
            note: body.note,
            source: "Manual",
            revision: 1,
            overlapsAnother: true,
          },
          { status: 201 },
        );
      }),
    );
    expect(await screen.findByText("No sessions yet")).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Add past session" }),
    );
    const dialog = screen.getByRole("dialog", { name: "Add past session" });

    await userEvent.click(
      within(dialog).getByRole("button", { name: "Save session" }),
    );
    expect(within(dialog).getByRole("alert")).toHaveTextContent(
      "Enter the day and a duration",
    );

    await userEvent.fill(within(dialog).getByLabelText("Day"), "2026-08-02");
    await userEvent.fill(within(dialog).getByLabelText("Start"), "21:00");
    await userEvent.fill(
      within(dialog).getByLabelText("Duration (minutes)"),
      "50",
    );
    expect(within(dialog).getByLabelText("End")).toHaveValue("21:50");
    await userEvent.fill(
      within(dialog).getByLabelText("Session note (optional)"),
      "On the train",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Save session" }),
    );
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(screen.getByText("On the train")).toBeVisible();
    // The answer was lost: it is sent again by itself, as the same session.
    await waitFor(
      () => {
        expect(bodies).toHaveLength(2);
      },
      { timeout: 5_000 },
    );
    expect(bodies[1]).toEqual(bodies[0]);
    const start = new Date("2026-08-02T21:00");
    expect(bodies[1]).toMatchObject({
      readingId,
      startedAt: start.toISOString(),
      endedAt: new Date("2026-08-02T21:50").toISOString(),
      timeZoneId: deviceZone,
      utcOffsetMinutes: 0 - start.getTimezoneOffset(),
      note: "On the train",
      timesKnown: true,
    });
  });

  it("records only the day and the duration when the time is forgotten", async () => {
    let body: Record<string, unknown> = {};
    await openDays([]);
    apiWorker.use(
      http.post("/api/v1/reading-sessions/completed", async ({ request }) => {
        body = (await request.clone().json()) as Record<string, unknown>;
        return HttpResponse.json(
          {
            ...morning,
            startedAt: body.startedAt,
            endedAt: body.endedAt,
            timeZoneId: body.timeZoneId,
            timesKnown: false,
            overlapsAnother: true,
          },
          { status: 201 },
        );
      }),
    );
    await userEvent.click(
      await screen.findByRole("button", { name: "Add past session" }),
    );
    await userEvent.fill(screen.getByLabelText("Day"), "2026-08-02");
    await userEvent.fill(screen.getByLabelText("Duration (minutes)"), "30");
    expect(screen.getByLabelText("Start")).toHaveValue("");
    await userEvent.click(screen.getByRole("button", { name: "Save session" }));

    expect(await screen.findByText("Time not given")).toBeVisible();
    expect(screen.getByText(/shares time with another one/u)).toBeVisible();
    expect(screen.getByText("30 min")).toBeVisible();
    expect(
      screen.getByRole("heading", { name: "Sunday, August 2, 2026" }),
    ).toBeVisible();
    expect(body).toMatchObject({
      startedAt: new Date("2026-08-02T00:00").toISOString(),
      endedAt: new Date("2026-08-02T00:30").toISOString(),
      timesKnown: false,
    });
  });

  it("brings back a session deleted on an earlier visit", async () => {
    await openDays([evening], "en", [morning]);
    apiWorker.use(
      http.post("/api/v1/reading-sessions/:sessionId/restore", () =>
        HttpResponse.json({
          ...morning,
          revision: 3,
          overlapsAnother: false,
        }),
      ),
    );
    await userEvent.click(await screen.findByText("Deleted sessions"));
    await userEvent.click(
      screen.getByRole("button", {
        name: /^Restore: Saturday, August 1, 2026, 9:00\sAM/u,
      }),
    );

    await waitFor(() => {
      expect(
        screen.getByRole("button", {
          name: /^Actions for the session 9:00\sAM/u,
        }),
      ).toHaveFocus();
    });
    expect(screen.queryByText("Deleted sessions")).not.toBeInTheDocument();
  });

  it("does not record a session that has not ended", async () => {
    await openDays([]);
    await userEvent.click(
      await screen.findByRole("button", { name: "Add past session" }),
    );
    await userEvent.fill(screen.getByLabelText("Day"), "2099-01-01");
    await userEvent.fill(screen.getByLabelText("Start"), "10:00");
    await userEvent.fill(screen.getByLabelText("End"), "11:00");
    await userEvent.click(screen.getByRole("button", { name: "Save session" }));
    expect(screen.getByRole("alert")).toHaveTextContent(
      "A session cannot end in the future.",
    );
  });

  it("corrects a note without rounding the timed session", async () => {
    let body: unknown;
    await openDays([evening]);
    apiWorker.use(
      http.put("/api/v1/reading-sessions/:sessionId", async ({ request }) => {
        body = await request.clone().json();
        return HttpResponse.json({
          ...evening,
          note: "The divided line",
          revision: 3,
          overlapsAnother: false,
        });
      }),
    );
    await openMenuItem(/^Actions for the session/u, "Edit");
    const dialog = screen.getByRole("dialog", { name: "Edit session" });
    const note = within(dialog).getByLabelText("Session note (optional)");
    expect(note).toHaveValue("The cave");
    expect(screen.getByLabelText("Start")).toHaveValue("20:10");
    await userEvent.fill(note, "The divided line");
    await userEvent.click(screen.getByRole("button", { name: "Save changes" }));

    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(screen.getByText("The divided line")).toBeVisible();
    expect(screen.queryByText("The cave")).not.toBeInTheDocument();
    expect(body).toEqual({
      expectedRevision: 2,
      readingId,
      startedAt: evening.startedAt,
      endedAt: evening.endedAt,
      timeZoneId: "Europe/Istanbul",
      utcOffsetMinutes: 180,
      note: "The divided line",
      timesKnown: true,
    });
  });

  it("keeps the form open when the session changed elsewhere", async () => {
    await openDays([evening]);
    await openMenuItem(/^Actions for the session/u, "Edit");
    apiWorker.use(
      http.put("/api/v1/reading-sessions/:sessionId", () =>
        HttpResponse.json(
          { code: "legivum.reading.revision_conflict", status: 409 },
          { status: 409 },
        ),
      ),
      http.get("/api/v1/reading-sessions", ({ request }) =>
        HttpResponse.json({
          active: null,
          items: isTrash(request)
            ? []
            : [{ ...evening, note: "From the phone", revision: 3 }],
          nextCursor: null,
        }),
      ),
    );
    await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "This session changed elsewhere.",
    );
    await waitFor(() => {
      expect(screen.getByText("From the phone")).toBeInTheDocument();
    });
  });

  it("deletes a session and brings it back in its place", async () => {
    const revisions: unknown[] = [];
    await openDays([evening, morning]);
    apiWorker.use(
      http.post(
        "/api/v1/reading-sessions/:sessionId/:action",
        async ({ request }) => {
          const { expectedRevision } = (await request.clone().json()) as {
            expectedRevision: number;
          };
          revisions.push(expectedRevision);
          return HttpResponse.json({
            ...evening,
            revision: expectedRevision + 1,
            overlapsAnother: false,
          });
        },
      ),
    );
    const [first] = await screen.findAllByRole("button", {
      name: /^Actions for the session/u,
    });
    if (first === undefined) throw new Error("No session is listed.");
    await userEvent.click(first);
    await userEvent.click(screen.getByRole("menuitem", { name: "Delete" }));

    const undo = await screen.findByRole("button", { name: "Undo" });
    await waitFor(() => {
      expect(undo).toHaveFocus();
    });
    expect(screen.queryByText("The cave")).not.toBeInTheDocument();
    expect(screen.getByText(/^Session deleted:/u)).toBeVisible();
    await userEvent.click(undo);

    expect(await screen.findByText("The cave")).toBeVisible();
    expect(
      screen.queryByRole("button", { name: "Undo" }),
    ).not.toBeInTheDocument();
    expect(revisions).toEqual([2, 3]);
  });

  it("continues the list past its first page", async () => {
    await openDays([evening]);
    apiWorker.use(
      http.get("/api/v1/reading-sessions", ({ request }) =>
        HttpResponse.json(
          isTrash(request)
            ? { active: null, items: [], nextCursor: null }
            : new URL(request.url).searchParams.get("cursor") === "next"
              ? { active: null, items: [dayBefore], nextCursor: null }
              : { active: null, items: [evening], nextCursor: "next" },
        ),
      ),
    );
    cleanup();
    const i18n = await createAppI18n({ storage: window.localStorage });
    render(
      <I18nextProvider i18n={i18n}>
        <RouterProvider
          router={createMemoryRouter(appRoutes, {
            initialEntries: [`/reading/${readingId}`],
          })}
        />
      </I18nextProvider>,
    );
    await userEvent.click(await screen.findByRole("tab", { name: "History" }));
    await userEvent.click(
      await screen.findByRole("button", { name: "Load more" }),
    );
    expect(await screen.findByText(/next day/u)).toBeVisible();
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });
});
