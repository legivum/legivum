import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";
import type { ToReadEntry } from "./api/toReadApi";
import { deletePartitions } from "../../offline/offlineSessionTestSupport";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0a05";
const uuid = (tail: number) =>
  `0198ba45-4b40-7d87-b299-${String(tail).padStart(12, "0")}`;

function entry(
  number: number,
  title: string,
  more: Partial<ToReadEntry> = {},
): ToReadEntry {
  return {
    id: uuid(number),
    workId: uuid(100 + number),
    title,
    author: null,
    note: null,
    addedAt: "2026-12-26T09:00:00Z",
    revision: 1,
    reading: null,
    book: {
      libraryId,
      copyId: uuid(200 + number),
      catalogEntryId: uuid(300 + number),
      coverDesign: null,
      hasCover: false,
      coverRevision: 0,
    },
    match: null,
    ...more,
  };
}

const wanted = { workId: null, book: null } as const;

// A small server: it keeps the order and the revision as the real one does.
function serveList(initial: readonly ToReadEntry[]) {
  const server = {
    items: [...initial],
    removed: [] as { entry: ToReadEntry; index: number }[],
    revision: 7,
    moves: [] as unknown[],
    added: [] as { key: string | null; body: unknown }[],
  };
  const find = (id: unknown) =>
    server.items.findIndex((item) => item.id === id);
  const answer = (item: ToReadEntry, status = 200) =>
    HttpResponse.json(
      { listRevision: server.revision, entry: item },
      { status },
    );
  const conflict = () =>
    HttpResponse.json(
      { status: 409, code: "legivum.planning.revision_conflict", traceId: "t" },
      { status: 409 },
    );
  const base = "/api/v1/to-read/entries";
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/to-read", () =>
      HttpResponse.json({ revision: server.revision, items: server.items }),
    ),
    http.post(base, async ({ request }) => {
      const body = (await request.json()) as {
        title: string;
        author: string | null;
        note: string | null;
      };
      server.added.push({ key: request.headers.get("idempotency-key"), body });
      const item = entry(50 + server.added.length, body.title, {
        ...wanted,
        author: body.author === "" ? null : body.author,
        note: body.note === "" ? null : body.note,
      });
      server.items.push(item);
      server.revision += 1;
      return answer(item, 201);
    }),
    http.put(`${base}/:id/position`, async ({ params, request }) => {
      const body = (await request.json()) as {
        expectedListRevision: number;
        afterEntryId: string | null;
      };
      server.moves.push(body);
      if (body.expectedListRevision !== server.revision) return conflict();
      const [item] = server.items.splice(find(params.id), 1);
      if (item === undefined) return conflict();
      server.items.splice(find(body.afterEntryId) + 1, 0, item);
      server.revision += 1;
      return answer(item);
    }),
    http.put(`${base}/:id/note`, async ({ params, request }) => {
      const body = (await request.json()) as { note: string };
      const index = find(params.id);
      const item = server.items[index];
      if (item === undefined) return conflict();
      server.items[index] = { ...item, note: body.note, revision: 2 };
      return answer(server.items[index]);
    }),
    http.post(`${base}/:id/remove`, ({ params }) => {
      const index = find(params.id);
      const [item] = server.items.splice(index, 1);
      if (item === undefined) return conflict();
      server.removed.push({ entry: item, index });
      server.revision += 1;
      return answer(item);
    }),
    http.post(`${base}/:id/restore`, () => {
      const last = server.removed.pop();
      if (last === undefined) return conflict();
      server.items.splice(last.index, 0, last.entry);
      server.revision += 1;
      return answer(last.entry);
    }),
  );
  return server;
}

async function openReading() {
  const i18n = await createAppI18n({ storage: window.localStorage });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: ["/reading"] })}
      />
    </I18nextProvider>,
  );
  return screen.findByRole("list", { name: "To read" });
}

function nth<T>(items: ArrayLike<T>, index: number): T {
  const item = items[index];
  if (item === undefined) throw new Error(`There is no item ${String(index)}.`);
  return item;
}

const titles = () =>
  within(screen.getByRole("list", { name: "To read" }))
    .getAllByRole("heading", { level: 3 })
    .map((heading) => heading.textContent);

async function choose(title: string, action: string) {
  await userEvent.click(
    screen.getByRole("button", { name: `Actions for ${title}` }),
  );
  await userEvent.click(await screen.findByRole("menuitem", { name: action }));
}

function dragHandle(title: string): HTMLElement {
  const row = screen
    .getByRole("heading", { level: 3, name: title })
    .closest("li");
  const handle = row?.querySelector<HTMLElement>(".to-read__handle");
  if (handle == null) throw new Error("The row has no handle.");
  // A synthetic pointer cannot be captured.
  handle.setPointerCapture = () => undefined;
  return handle;
}

afterEach(async () => {
  cleanup();
  // What the layer kept would be sent in the next test.
  await deletePartitions();
  window.localStorage.clear();
});

describe("the list of books to read", () => {
  it("shows where each book stands and says when a book leaves the list", async () => {
    serveList([
      entry(1, "İnce Memed", {
        author: "Yaşar Kemal",
        note: "Ayşe önerdi",
        reading: { readingId: uuid(401), status: "Reading" },
      }),
      entry(2, "The Republic"),
      entry(3, "Kürk Mantolu Madonna", wanted),
    ]);
    const list = await openReading();

    const rows = within(list).getAllByRole("listitem");
    const [first, second, third] = [nth(rows, 0), nth(rows, 1), nth(rows, 2)];
    expect(first).toHaveTextContent("Yaşar Kemal");
    expect(first).toHaveTextContent("Ayşe önerdi");
    expect(within(first).getByText("Reading")).toBeVisible();
    expect(
      within(second).getByRole("link", { name: "The Republic" }),
    ).toHaveAttribute("href", `/libraries/${libraryId}/copies/${uuid(202)}`);
    expect(third).toHaveTextContent("Not in your libraries");
    expect(within(third).queryByRole("link")).toBeNull();
    expect(screen.getByText(/When you finish it, it comes off/u)).toBeVisible();
  });

  it("moves a book from its menu, says so and keeps the focus on it", async () => {
    const server = serveList([entry(1, "A"), entry(2, "B"), entry(3, "C")]);
    await openReading();

    await choose("C", "Move to the top");

    expect(titles()).toEqual(["C", "A", "B"]);
    expect(await screen.findByText("C is now number 1.")).toBeInTheDocument();
    await waitFor(() => {
      expect(
        screen.getByRole("button", { name: "Actions for C" }),
      ).toHaveFocus();
    });
    await choose("C", "Move down");
    expect(titles()).toEqual(["A", "C", "B"]);
    await waitFor(() => {
      expect(server.items.map((item) => item.title)).toEqual(["A", "C", "B"]);
    });
    // Each move carries the revision the one before it produced.
    expect(server.moves).toEqual([
      { expectedListRevision: 7, afterEntryId: null },
      { expectedListRevision: 8, afterEntryId: uuid(1) },
    ]);
  });

  it("moves a book by dragging its handle, and Escape leaves it where it was", async () => {
    const server = serveList([entry(1, "A"), entry(2, "B"), entry(3, "C")]);
    const list = await openReading();
    const height = nth(list.children, 0).getBoundingClientRect().height;
    const drag = (distance: number) => {
      const handle = dragHandle("A");
      const y = handle.getBoundingClientRect().top + 5;
      const pointer = { pointerId: 1, button: 0, bubbles: true };
      fireEvent.pointerDown(handle, { ...pointer, clientY: y });
      fireEvent.pointerMove(handle, { ...pointer, clientY: y + distance });
      return () => fireEvent.pointerUp(handle, { ...pointer, clientY: y });
    };

    const release = drag(height * 1.7);
    await userEvent.keyboard("{Escape}");
    release();
    expect(titles()).toEqual(["A", "B", "C"]);

    drag(height * 1.7)();
    expect(titles()).toEqual(["B", "C", "A"]);
    await waitFor(() => {
      expect(server.moves).toEqual([
        { expectedListRevision: 7, afterEntryId: uuid(3) },
      ]);
    });
  });

  it("shows the newest order when another device changed the list first", async () => {
    const server = serveList([entry(1, "A"), entry(2, "B")]);
    await openReading();
    server.items.push(entry(3, "Added on the phone"));
    server.revision += 1;

    await choose("B", "Move up");

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Your list changed on another device.",
    );
    await waitFor(() => {
      expect(titles()).toEqual(["A", "B", "Added on the phone"]);
    });
  });

  it("takes a book off and puts it back in its place", async () => {
    serveList([entry(1, "A"), entry(2, "B"), entry(3, "C")]);
    await openReading();

    await choose("B", "Take off my list");
    await waitFor(() => {
      expect(titles()).toEqual(["A", "C"]);
    });
    await waitFor(() => {
      expect(
        screen.getByRole("button", { name: "Actions for C" }),
      ).toHaveFocus();
    });

    await userEvent.click(screen.getByRole("button", { name: "Undo" }));
    await waitFor(() => {
      expect(titles()).toEqual(["A", "B", "C"]);
    });
    expect(screen.getByText("B is back on your list.")).toBeVisible();
    expect(screen.queryByRole("button", { name: "Undo" })).toBeNull();
  });

  it("says that a typed book is already listed, and adds it when asked again", async () => {
    const server = serveList([entry(1, "Suç ve Ceza")]);
    await openReading();
    await userEvent.click(screen.getByRole("button", { name: "Add a book" }));
    const dialog = screen.getByRole("dialog");
    const title = within(dialog).getByLabelText("Title");
    await userEvent.fill(title, "suc ve ceza");
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Add to my list" }),
    );
    expect(within(dialog).getByRole("alert")).toHaveTextContent(
      "is already on your list",
    );
    expect(server.added).toHaveLength(0);

    // Another title is another question.
    await userEvent.fill(title, "suc ve ceza 2");
    expect(within(dialog).queryByRole("alert")).toBeNull();
    await userEvent.fill(title, "suc ve ceza");
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Add to my list" }),
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Add anyway" }),
    );
    await waitFor(() => {
      expect(titles()).toEqual(["Suç ve Ceza", "suc ve ceza"]);
    });
    expect(server.added).toHaveLength(1);
  });

  it("adds a book the reader does not have, once, and changes its note", async () => {
    const server = serveList([entry(1, "A")]);
    await openReading();

    await userEvent.click(screen.getByRole("button", { name: "Add a book" }));
    const dialog = screen.getByRole("dialog");
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Add to my list" }),
    );
    expect(within(dialog).getByRole("alert")).toHaveTextContent(
      "Write the title",
    );
    await userEvent.fill(
      within(dialog).getByLabelText("Title"),
      "Tutunamayanlar",
    );
    apiWorker.use(
      http.post(
        "/api/v1/to-read/entries",
        ({ request }) => {
          server.added.push({
            key: request.headers.get("idempotency-key"),
            body: null,
          });
          return HttpResponse.error();
        },
        { once: true },
      ),
    );
    const save = within(dialog).getByRole("button", { name: "Add to my list" });
    await userEvent.click(save);
    await waitFor(() => {
      expect(titles()).toEqual(["A", "Tutunamayanlar"]);
    });
    // It is kept here and sent again, as the same request.
    await waitFor(
      () => {
        expect(server.added).toHaveLength(2);
      },
      { timeout: 5_000 },
    );
    expect(server.added[1]?.key).toBe(server.added[0]?.key);

    await choose("Tutunamayanlar", "Add a note");
    await userEvent.fill(
      screen.getByLabelText("Note (optional)"),
      "Bir klasik",
    );
    await userEvent.click(screen.getByRole("button", { name: "Save note" }));
    expect(await screen.findByText("Bir klasik")).toBeVisible();
  });

  it("offers to connect a book that has since come into a library", async () => {
    const match = {
      workId: uuid(500),
      libraryId,
      libraryName: "Home",
      copyId: uuid(501),
      catalogEntryId: uuid(502),
      title: "Kürk Mantolu Madonna",
      authors: ["Sabahattin Ali"],
    };
    const server = serveList([
      entry(1, "Kürk Mantolu Madonna", { ...wanted, match }),
      entry(2, "Satranç", { ...wanted, match: { ...match, title: "Satranç" } }),
    ]);
    const sent: unknown[] = [];
    apiWorker.use(
      http.put("/api/v1/to-read/entries/:id/book", async ({ request }) => {
        sent.push(await request.json());
        server.items[0] = entry(1, "Kürk Mantolu Madonna");
        return HttpResponse.json({ listRevision: 7, entry: server.items[0] });
      }),
      http.post(
        "/api/v1/to-read/entries/:id/decline-match",
        async ({ request }) => {
          sent.push(await request.json());
          server.items[1] = entry(2, "Satranç", wanted);
          return HttpResponse.json({ listRevision: 7, entry: server.items[1] });
        },
      ),
    );
    await openReading();
    expect(
      screen.getAllByText("Is this the book you added to Home?"),
    ).toHaveLength(2);

    await userEvent.click(
      nth(screen.getAllByRole("button", { name: "Yes, this one" }), 0),
    );
    await waitFor(() => {
      expect(
        screen.getAllByRole("button", { name: "Yes, this one" }),
      ).toHaveLength(1);
    });
    await userEvent.click(
      screen.getByRole("button", { name: "No, another book" }),
    );
    await waitFor(() => {
      expect(screen.queryByText(/Is this the book/u)).toBeNull();
    });
    expect(sent).toEqual([
      {
        expectedRevision: 1,
        targetKind: "LibraryCatalogEntry",
        targetId: match.catalogEntryId,
      },
      { workId: match.workId },
    ]);
  });

  it("keeps a long list short until it is opened", async () => {
    serveList(
      Array.from({ length: 8 }, (_, index) =>
        entry(index + 1, `Book ${String(index + 1)}`),
      ),
    );
    await openReading();
    expect(titles()).toHaveLength(5);

    // A book that moves out of sight opens the list, so it can be followed.
    await choose("Book 1", "Move to the bottom");
    expect(titles()).toHaveLength(8);
    expect(titles().at(-1)).toBe("Book 1");
    await userEvent.click(screen.getByRole("button", { name: "Show fewer" }));
    expect(titles()).toHaveLength(5);
  });

  it("tells the reader when finishing a book took it off, and undoes it", async () => {
    const workId = uuid(101);
    const readingId = uuid(401);
    const attemptId = uuid(402);
    let status = "Reading";
    const attempt = () => ({
      id: attemptId,
      editionId: null,
      copyId: null,
      status,
      startedOn: "2026-12-01",
      finishedOn: status === "Completed" ? "2026-12-26" : null,
      trashedAt: null,
      revision: 1,
      createdAt: "2026-12-01T12:00:00Z",
      updatedAt: "2026-12-26T12:00:00Z",
      latestProgress: null,
      progress: [],
      isProgressTruncated: false,
    });
    let restored = false;
    serveList([]);
    apiWorker.use(
      http.get("/api/v1/readings/:id", () =>
        HttpResponse.json({
          id: readingId,
          workId,
          title: "İnce Memed",
          createdAt: "2026-12-01T12:00:00Z",
          updatedAt: "2026-12-26T12:00:00Z",
          attempts: [attempt()],
          isHistoryTruncated: false,
          book: null,
        }),
      ),
      http.put("/api/v1/reading-attempts/:id/status", () => {
        status = "Completed";
        return HttpResponse.json(attempt());
      }),
      http.get("/api/v1/to-read/works", () =>
        HttpResponse.json({
          works: [],
          recentlyFinished: [
            { entryId: uuid(1), attemptId, title: "İnce Memed" },
          ],
        }),
      ),
      http.post("/api/v1/to-read/entries/:id/restore", ({ params }) => {
        restored = params.id === uuid(1);
        return HttpResponse.json({
          listRevision: 9,
          entry: entry(1, "İnce Memed"),
        });
      }),
    );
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

    await userEvent.click(await screen.findByText("Finish or abandon reading"));
    await userEvent.click(screen.getByRole("button", { name: "Complete" }));
    await userEvent.click(
      nth(within(screen.getByRole("alertdialog")).getAllByRole("button"), 0),
    );
    expect(
      await screen.findByText(
        "You finished İnce Memed, so it is off your list.",
      ),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Undo" }));
    expect(
      await screen.findByText("İnce Memed is back on your list."),
    ).toBeVisible();
    expect(restored).toBe(true);
  });

  it("says so when the list cannot be loaded, and tries again", async () => {
    serveList([entry(1, "A")]);
    let isAway = true;
    apiWorker.use(
      http.get("/api/v1/to-read", () =>
        isAway ? HttpResponse.error() : undefined,
      ),
    );
    const i18n = await createAppI18n({ storage: window.localStorage });
    render(
      <I18nextProvider i18n={i18n}>
        <RouterProvider
          router={createMemoryRouter(appRoutes, {
            initialEntries: ["/reading"],
          })}
        />
      </I18nextProvider>,
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Your list could not be loaded.",
    );
    isAway = false;
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("list", { name: "To read" })).toBeVisible();
  });
});
