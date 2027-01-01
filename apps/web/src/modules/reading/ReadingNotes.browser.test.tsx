import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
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
import type { ReadingNote } from "./api/readingNoteApi";
import { deletePartitions } from "../../offline/offlineSessionTestSupport";

const workId = "0198ba45-4b40-7d87-b299-5099e34e0b06";
const readingId = "0198ba45-4b40-7d87-b299-5099e34e0b01";
const createdAt = "2026-08-17T12:00:00Z";
const reading = {
  id: readingId,
  workId,
  title: "İnce Memed",
  createdAt,
  updatedAt: createdAt,
  attempts: [
    {
      id: "0198ba45-4b40-7d87-b299-5099e34e0b02",
      status: "Reading",
      startedOn: "2026-08-17",
      finishedOn: null,
      finishedYear: null,
      revision: 1,
      createdAt,
      updatedAt: createdAt,
      trashedAt: null,
      editionId: null,
      copyId: null,
      latestProgress: {
        id: "0198ba45-4b40-7d87-b299-5099e34e0b09",
        unit: "Page",
        value: 42,
        occurredAt: createdAt,
      },
      progress: [],
      isProgressTruncated: false,
    },
  ],
  isHistoryTruncated: false,
  book: null,
  rating: null,
};
const note = (id: number, change: Partial<ReadingNote> = {}): ReadingNote => ({
  id: `0198ba45-4b40-7d87-b299-5099e34e1${id.toString().padStart(3, "0")}`,
  workId,
  quote: null,
  text: `Thought ${id.toString()}`,
  page: null,
  revision: 1,
  createdAt,
  updatedAt: createdAt,
  ...change,
});

// Keeps notes the way the real server does, and can lose one answer.
function serve(...initial: ReadingNote[]) {
  const server = {
    notes: initial,
    loseNextAnswer: false,
    writes: 0,
    queries: [] as (string | null)[],
  };
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/readings/:readingId", () => HttpResponse.json(reading)),
    http.get("/api/v1/reading-sessions", () =>
      HttpResponse.json({ active: null, items: [], nextCursor: null }),
    ),
    http.get("/api/v1/works/:workId/reading-notes", () =>
      HttpResponse.json({
        items: [...server.notes].sort(
          (left, right) =>
            Number(left.page ?? Infinity) - Number(right.page ?? Infinity),
        ),
      }),
    ),
    http.get("/api/v1/reading-notes", ({ request }) => {
      const query = new URL(request.url).searchParams.get("query");
      server.queries.push(query);
      return HttpResponse.json({
        items: server.notes
          .filter(({ text }) => query === null || text?.includes(query))
          .map((item) => ({ note: item, title: "İnce Memed", book: null })),
        nextCursor: null,
      });
    }),
    http.put("/api/v1/reading-notes/:id", async ({ params, request }) => {
      const body = (await request.json()) as ReadingNote & {
        expectedRevision: number | null;
      };
      server.writes += 1;
      const found = server.notes.find(({ id }) => id === params.id);
      if (
        found?.text === body.text &&
        found.quote === body.quote &&
        found.page === body.page
      )
        return HttpResponse.json(found);
      if ((found?.revision ?? null) !== body.expectedRevision)
        return HttpResponse.json(
          { code: "legivum.reading.revision_conflict" },
          { status: 409 },
        );
      const saved = {
        ...note(0),
        id: String(params.id),
        quote: body.quote,
        text: body.text,
        page: body.page,
        revision: Number(found?.revision ?? 0) + 1,
      };
      server.notes = [
        ...server.notes.filter(({ id }) => id !== params.id),
        saved,
      ];
      if (server.loseNextAnswer) {
        server.loseNextAnswer = false;
        return HttpResponse.error();
      }
      return HttpResponse.json(saved);
    }),
    http.delete("/api/v1/reading-notes/:id", ({ params }) => {
      server.notes = server.notes.filter(({ id }) => id !== params.id);
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return server;
}

async function open(address = `/reading/${readingId}`) {
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: window.localStorage })}
    >
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: [address] })}
      />
    </I18nextProvider>,
  );
  await screen.findByRole("heading", { name: "My notes" });
}
const press = (name: string) =>
  userEvent.click(screen.getByRole("button", { name }));
const texts = () =>
  within(screen.getByRole("region", { name: "My notes" }))
    .getAllByRole("article")
    .map((item) => item.textContent);

beforeEach(() => {
  window.localStorage.setItem("legivum.language", "en");
});
afterEach(async () => {
  cleanup();
  // What the layer kept would be sent in the next test.
  await deletePartitions();
  window.localStorage.clear();
});

describe("notes on a book", () => {
  it("are written where the reader is and listed by page", async () => {
    const server = serve(note(1, { page: 90 }), note(2));
    await open();
    await screen.findByText("Thought 1");
    await press("Add a note");
    const dialog = within(screen.getByRole("dialog"));
    expect(dialog.getByLabelText("Page (optional)")).toHaveValue(42);

    // A page alone is no note.
    await press("Save the note");
    expect(dialog.getByRole("alert")).toHaveTextContent(
      "Write a quote or a thought.",
    );
    await userEvent.fill(dialog.getByLabelText("Quote"), "O iyi insanlar");
    await press("Save the note");
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    await screen.findByText("O iyi insanlar");
    expect(server.notes.at(-1)).toMatchObject({
      quote: "O iyi insanlar",
      text: null,
      page: 42,
    });
    const [first, second, third] = texts();
    expect(first).toContain("Page 42");
    expect(second).toContain("Page 90");
    expect(third).toContain("Thought 2");
  });

  it("are written once when the answer is lost", async () => {
    const server = serve();
    await open();
    await press("Add a note");
    const field = screen.getByLabelText("Your thoughts");
    await userEvent.fill(field, "Half");
    server.loseNextAnswer = true;
    await press("Save the note");
    // It is kept here and sent again; nobody has to do anything.
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(await screen.findByText("Half")).toBeVisible();
    await waitFor(
      () => {
        expect(server.writes).toBe(2);
      },
      { timeout: 5_000 },
    );
    expect(server.notes.map(({ text }) => text)).toEqual(["Half"]);
  });

  it("keep what somebody typed until they say otherwise", async () => {
    serve();
    await open();
    await press("Add a note");
    await userEvent.fill(screen.getByLabelText("Quote"), "A long quote");
    await userEvent.keyboard("{Escape}");
    expect(screen.getByLabelText("Quote")).toHaveValue("A long quote");
    await press("Close without saving");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("tell when another device changed them, and go only after a question", async () => {
    const server = serve(note(1));
    await open();
    await screen.findByText("Thought 1");
    server.notes = [note(1, { revision: 2, text: "Changed elsewhere" })];
    await press("Note actions");
    await userEvent.click(
      screen.getByRole("menuitem", { name: "Edit the note" }),
    );
    await userEvent.fill(screen.getByLabelText("Your thoughts"), "Mine");
    await press("Save the note");
    expect(await screen.findByText(/changed on another device/)).toBeVisible();
    expect(server.notes[0]?.text).toBe("Changed elsewhere");
    expect(server.writes).toBe(1);
    await press("Close");
    await press("Close without saving");

    await press("Note actions");
    await userEvent.click(
      screen.getByRole("menuitem", { name: "Delete the note" }),
    );
    expect(server.notes).toHaveLength(1);
    await press("Delete the note");
    await waitFor(() => {
      expect(server.notes).toHaveLength(0);
    });
    expect(await screen.findByText(/Write down a sentence/)).toBeVisible();
  });
});

it("lists all notes in one place and searches them", async () => {
  const server = serve(note(1), note(2));
  await open("/reading/notes");
  await screen.findByText("Thought 1");
  expect(screen.getAllByRole("heading", { name: "İnce Memed" })).toHaveLength(
    2,
  );
  await userEvent.fill(screen.getByLabelText("Search your notes"), "2");
  await press("Search");
  await waitFor(() => {
    expect(screen.queryByText("Thought 1")).not.toBeInTheDocument();
  });
  expect(await screen.findByText("Thought 2")).toBeVisible();
  expect(server.queries.at(-1)).toBe("2");
});
