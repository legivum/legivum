import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { afterEach, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";

import { createAuthenticatedApiClient } from "../identity-access/auth/authenticatedApiClient";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { ReadingSessionTimer } from "./components/ReadingSessionTimer";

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

async function openTimer() {
  const i18n = await createAppI18n({ storage: { getItem: () => "en" } });
  let changes = 0;
  render(
    <I18nextProvider i18n={i18n}>
      <ReadingSessionTimer
        client={createAuthenticatedApiClient({
          baseUrl: window.location.origin,
          getCsrfToken: () => "token",
          getAuthenticationGeneration: () => 0,
          onUnauthorized: () => undefined,
        })}
        readingId={readingId}
        currentAttempt={null}
        onProgressChanged={() => Promise.resolve()}
        onSessionsChanged={() => {
          changes += 1;
        }}
        onShowDays={() => undefined}
      />
    </I18nextProvider>,
  );
  await press("Start session");
  await screen.findByRole("timer");
  return { changes: () => changes };
}

const press = async (name: string) => {
  await userEvent.click(await screen.findByRole("button", { name }));
};

it("saves a note written after the timer stopped, without starting anew", async () => {
  const server = sessionServer();
  const timer = await openTimer();
  await press("Stop session");

  const note = await screen.findByLabelText("Note for this session (optional)");
  expect(screen.getByRole("button", { name: "Save note" })).toBeDisabled();
  await userEvent.type(note, "The cave again");
  await press("Save note");
  expect(await screen.findByText("Note saved.")).toBeVisible();
  // A second change goes on from the revision the first one made.
  await userEvent.type(note, "!");
  await press("Save note");
  await waitFor(() => {
    expect(server.asked).toEqual([
      "start",
      "stop",
      "note 2: The cave again",
      "note 3: The cave again!",
    ]);
  });
  expect(timer.changes()).toBe(3);
  expect(
    screen.getByRole("button", { name: "Start another session" }),
  ).toBeVisible();
});

it("cancels a session only after asking", async () => {
  const server = sessionServer();
  const timer = await openTimer();

  await press("Cancel session");
  expect(
    await screen.findByRole("dialog", { name: "Cancel this session?" }),
  ).toBeVisible();
  await press("Keep reading");
  expect(screen.queryByRole("dialog")).toBeNull();
  expect(server.asked).toEqual(["start"]);

  await press("Cancel session");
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
  await press("Cancel session");
  await press("Yes, delete it");
  expect(
    await screen.findByText(/You can delete it in the history/u),
  ).toBeVisible();
  expect(server.state()).toBe("ended");
});
