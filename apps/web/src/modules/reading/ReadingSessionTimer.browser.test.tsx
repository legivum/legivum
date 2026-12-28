import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { afterEach, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";

import { createLegivumApiClient } from "../../shared/api/apiClient";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { ReadingSessionTimer } from "./components/ReadingSessionTimer";
import { ReadingProgressSyncContext } from "./sync/readingProgressSyncContext";

const readingId = "0198ba45-4b40-7d87-b299-5099e34e0a01";
const startedAt = "2026-12-28T10:00:00Z";
const endedAt = "2026-12-28T10:25:00Z";

afterEach(cleanup);

/** Keeps one session the way the server does, and what was asked of it. */
function sessionServer({ refusesTrash = false } = {}) {
  let session = {
    id: "0198ba45-4b40-7d87-b299-5099e34e0a08",
    readingId,
    readingTitle: "The Republic",
    startedAt,
    endedAt: null as string | null,
    durationSeconds: null as number | null,
    timeZoneId: "Europe/Istanbul",
    utcOffsetMinutes: 180,
    note: null as string | null,
    source: "Web",
    timesKnown: true,
    revision: 1,
  };
  let state: "none" | "active" | "ended" | "trashed" = "none";
  const asked: string[] = [];
  const change = (next: Partial<typeof session>) => {
    session = { ...session, ...next, revision: session.revision + 1 };
    return HttpResponse.json(session);
  };
  apiWorker.use(
    http.get("/api/v1/reading-sessions", () =>
      HttpResponse.json({
        active: state === "active" ? session : null,
        items: [],
        nextCursor: null,
      }),
    ),
    http.post("/api/v1/reading-sessions", () => {
      asked.push("start");
      state = "active";
      return HttpResponse.json(session, { status: 201 });
    }),
    http.post("/api/v1/reading-sessions/:id/stop", async ({ request }) => {
      asked.push("stop");
      const { note } = (await request.json()) as { note: string | null };
      state = "ended";
      return change({ endedAt, durationSeconds: 1_500, note });
    }),
    http.put("/api/v1/reading-sessions/:id", async ({ request }) => {
      const body = (await request.json()) as Record<string, unknown>;
      asked.push(`note ${String(body.expectedRevision)}: ${String(body.note)}`);
      expect(body).toMatchObject({ startedAt, endedAt, timesKnown: true });
      return change({ note: body.note as string | null });
    }),
    http.post("/api/v1/reading-sessions/:id/trash", () => {
      asked.push("trash");
      if (refusesTrash) return new HttpResponse(null, { status: 500 });
      state = "trashed";
      return change({});
    }),
  );
  return { asked, state: () => state };
}

// These readings have no attempt, so nothing is sent through it.
const no = () => Promise.resolve(false);
const noProgressSync = {
  available: false,
  draining: false,
  operations: [],
  appliedVersions: {},
  enqueue: () => Promise.resolve({ kind: "unavailable" } as const),
  retry: no,
  recover: no,
  remove: no,
};

async function openTimer() {
  const i18n = await createAppI18n({ storage: { getItem: () => "en" } });
  let changes = 0;
  render(
    <I18nextProvider i18n={i18n}>
      <ReadingProgressSyncContext value={noProgressSync}>
        <ReadingSessionTimer
          client={createLegivumApiClient({ baseUrl: window.location.origin })}
          readingId={readingId}
          currentAttempt={null}
          onSessionsChanged={() => {
            changes += 1;
          }}
        />
      </ReadingProgressSyncContext>
    </I18nextProvider>,
  );
  await press("Start session");
  await screen.findByRole("timer");
  return { changes: () => changes };
}

const press = async (name: string) => {
  await userEvent.click(await screen.findByRole("button", { name }));
};

const note = () => screen.getByLabelText("Session note (optional)");

it("asks once for what is left to say, and opens it again", async () => {
  const server = sessionServer();
  const timer = await openTimer();
  await press("Stop session");

  expect(await screen.findByText("Session ended · 25 min")).toBeVisible();
  // While the card is open nothing here starts another session.
  expect(screen.queryByRole("button", { name: /Start/u })).toBeNull();
  await userEvent.type(note(), "The cave again");
  await press("Save");
  expect(await screen.findByText("You read: 25 min")).toBeVisible();
  expect(screen.getByText("note added")).toBeVisible();
  expect(screen.getByRole("button", { name: "Start session" })).toBeVisible();

  await press("Edit");
  expect(note()).toHaveValue("The cave again");
  await userEvent.clear(note());
  await userEvent.type(note(), "The cave, twice");
  await press("Save");
  // A second change goes on from the revision the first one made.
  await waitFor(() => {
    expect(server.asked).toEqual([
      "start",
      "stop",
      "note 2: The cave again",
      "note 3: The cave, twice",
    ]);
  });
  expect(timer.changes()).toBe(3);
});

it("saves nothing more when the reader skips", async () => {
  const server = sessionServer();
  await openTimer();
  await press("Stop session");
  await press("Skip");
  expect(await screen.findByText("You read: 25 min")).toBeVisible();
  expect(screen.queryByText("note added")).toBeNull();
  expect(server.asked).toEqual(["start", "stop"]);
});

it("keeps a note typed while the timer runs", async () => {
  sessionServer();
  await openTimer();
  expect(screen.queryByLabelText("Session note (optional)")).toBeNull();
  await press("Add a session note");
  expect(note()).toHaveFocus();
  await userEvent.type(note(), "Early thought");
  await press("Stop session");
  await screen.findByText("Session ended · 25 min");
  expect(note()).toHaveValue("Early thought");
});

it("cancels a session only after asking", async () => {
  const server = sessionServer();
  const timer = await openTimer();

  await press("Cancel");
  expect(
    await screen.findByRole("dialog", { name: "Cancel this session?" }),
  ).toBeVisible();
  await press("Keep reading");
  expect(screen.queryByRole("dialog")).toBeNull();
  expect(server.asked).toEqual(["start"]);

  await press("Cancel");
  await press("Yes, delete it");
  expect(await screen.findByText("Session cancelled.")).toBeVisible();
  expect(server.asked).toEqual(["start", "stop", "trash"]);
  expect(server.state()).toBe("trashed");
  expect(timer.changes()).toBe(1);
  expect(screen.queryByRole("timer")).toBeNull();
  expect(screen.getByRole("button", { name: "Start session" })).toBeVisible();
});

it("says where the session is when it could not be deleted", async () => {
  const server = sessionServer({ refusesTrash: true });
  await openTimer();
  await press("Cancel");
  await press("Yes, delete it");
  expect(
    await screen.findByText(/You can delete it in the history/u),
  ).toBeVisible();
  expect(server.state()).toBe("ended");
});
