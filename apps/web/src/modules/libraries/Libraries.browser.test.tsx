import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const library = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
  name: "History of Philosophy",
  description: "Chronological reading library",
  role: "Owner",
  createdAt: "2026-08-11T15:30:00Z",
  joinedAt: "2026-08-11T15:30:00Z",
} as const;

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  document.documentElement.lang = "en";
});

async function renderApplication(
  storedLanguage?: "en" | "tr",
  initialEntry = "/libraries",
) {
  if (storedLanguage !== undefined) {
    window.localStorage.setItem("legivum.language", storedLanguage);
  }
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: [initialEntry],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}

describe("libraries", () => {
  it("shows a loading state and then the empty state", async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", async () => {
        await gate;
        return HttpResponse.json({ items: [], nextCursor: null });
      }),
    );
    await renderApplication();

    expect(await screen.findByText("Loading libraries…")).toBeVisible();
    release();
    expect(
      await screen.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
  });

  it("creates a library through the authenticated client and reloads the list", async () => {
    let listCalls = 0;
    let sentCsrf: string | null = null;
    let sentIdempotencyKey: string | null = null;
    let sentBody: unknown;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: listCalls === 1 ? [] : [library],
          nextCursor: null,
        });
      }),
      http.post("/api/v1/libraries", async ({ request }) => {
        sentCsrf = request.headers.get("x-csrf-token");
        sentIdempotencyKey = request.headers.get("idempotency-key");
        sentBody = await request.clone().json();
        return HttpResponse.json(library, { status: 201 });
      }),
    );
    await renderApplication();

    expect(
      await screen.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    await userEvent.type(screen.getByLabelText("Library name"), library.name);
    await userEvent.type(
      screen.getByLabelText("Description (optional)"),
      library.description,
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );

    expect(
      await screen.findByRole("heading", { name: library.name }),
    ).toBeVisible();
    expect(screen.getByText(library.description)).toBeVisible();
    expect(sentCsrf).toBe("csrf-token-value");
    expect(sentIdempotencyKey).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
    );
    expect(sentBody).toEqual({
      name: library.name,
      description: library.description,
    });
    expect(listCalls).toBe(2);
  });

  it("renders the empty state and form in Turkish", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    await renderApplication("tr");

    expect(
      await screen.findByRole("heading", { name: "Henüz kütüphane yok" }),
    ).toBeVisible();
    expect(screen.getByLabelText("Kütüphane adı")).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "tr");
  });

  it("validates locally and does not send an empty create request", async () => {
    let createCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries", () => {
        createCalls += 1;
        return HttpResponse.json(library, { status: 201 });
      }),
    );
    await renderApplication();
    await screen.findByRole("heading", { name: "No libraries yet" });

    const name = screen.getByLabelText("Library name");
    const description = screen.getByLabelText("Description (optional)");

    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );

    expect(
      await screen.findByText(/enter a name between 1 and 120/i),
    ).toBeVisible();
    expect(name).toHaveFocus();
    expect(name).toHaveAttribute("aria-invalid", "true");
    expect(name).toHaveAttribute("aria-describedby", "library-name-error");
    expect(createCalls).toBe(0);

    await userEvent.type(name, "a".repeat(121));
    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );
    expect(createCalls).toBe(0);

    await userEvent.fill(name, "Valid library");
    await userEvent.fill(description, "a".repeat(2_001));
    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );
    expect(
      await screen.findByText(/no more than 2,000 characters/i),
    ).toBeVisible();
    expect(description).toHaveFocus();
    expect(description).toHaveAttribute("aria-invalid", "true");
    expect(description).toHaveAttribute(
      "aria-describedby",
      "library-description-error",
    );
    expect(createCalls).toBe(0);

    name.focus();
    await userEvent.tab();
    expect(screen.getByLabelText("Description (optional)")).toHaveFocus();
    await userEvent.tab();
    expect(
      screen.getByRole("button", { name: "Create library" }),
    ).toHaveFocus();
  });

  it("loads the next cursor page without replacing existing libraries", async () => {
    const secondLibrary = {
      ...library,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de8",
      name: "History of Religions",
    };
    const cursors: (string | null)[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", ({ request }) => {
        const cursor = new URL(request.url).searchParams.get("cursor");
        cursors.push(cursor);
        return HttpResponse.json(
          cursor === null
            ? { items: [library], nextCursor: "next-page" }
            : { items: [secondLibrary], nextCursor: null },
        );
      }),
    );
    await renderApplication();
    await screen.findByRole("heading", { name: library.name });

    await userEvent.click(screen.getByRole("button", { name: "Load more" }));

    expect(
      await screen.findByRole("heading", { name: secondLibrary.name }),
    ).toBeVisible();
    expect(screen.getByRole("heading", { name: library.name })).toBeVisible();
    expect(cursors).toEqual([null, "next-page"]);
  });

  it("reports a retryable list error and recovers", async () => {
    let listCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () => {
        listCalls += 1;
        return listCalls === 1
          ? HttpResponse.json(
              { status: 500, code: "legivum.error", traceId: "trace-test" },
              { status: 500 },
            )
          : HttpResponse.json({ items: [], nextCursor: null });
      }),
    );
    await renderApplication();

    expect(
      await screen.findByRole("heading", {
        name: "Libraries could not be loaded.",
      }),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(
      await screen.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    expect(listCalls).toBe(2);
  });

  it("returns to sign in when the library session is rejected", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json(
          {
            status: 401,
            code: "legivum.identity.unauthorized",
            traceId: "trace-test",
          },
          { status: 401 },
        ),
      ),
    );
    await renderApplication();

    expect(
      await screen.findByRole("button", { name: /^sign in$/i }),
    ).toBeVisible();
  });
});

describe("library books", () => {
  const booksPath = `/libraries/${library.id}/books`;
  const book = {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
    catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
    title: "A History of Philosophy",
    subtitle: null,
    isbn: "9780192854188",
    format: "Print",
    medium: "Physical",
    authors: ["Frederick Copleston"],
    translators: [],
    createdAt: "2026-08-13T13:30:00Z",
  } as const;

  it("opens a library, lists its books, and loads the next cursor page", async () => {
    const second = {
      ...book,
      id: `${book.id.slice(0, -1)}2`,
      title: "The Presocratics",
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [library], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/books", ({ request }) => {
        const cursor = new URL(request.url).searchParams.get("cursor");
        return HttpResponse.json(
          cursor === null
            ? { items: [book], nextCursor: "next-books" }
            : { items: [second], nextCursor: null },
        );
      }),
    );
    await renderApplication();
    await userEvent.click(
      await screen.findByRole("link", { name: `Open ${library.name}` }),
    );

    expect(
      await screen.findByRole("heading", { name: book.title }),
    ).toBeVisible();
    expect(screen.getByRole("article", { name: book.title })).toBeVisible();
    expect(screen.getByText(book.authors[0])).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Load more" }));
    expect(
      await screen.findByRole("heading", { name: second.title }),
    ).toBeVisible();
    expect(screen.getByRole("heading", { name: book.title })).toBeVisible();
  });

  it("adds a manual book with the authenticated client and refreshes the list", async () => {
    let listCalls = 0;
    let sentBody: unknown;
    let sentCsrf: string | null = null;
    let sentIdempotency: string | null = null;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: listCalls === 1 ? [] : [book],
          nextCursor: null,
        });
      }),
      http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        sentBody = await request.clone().json();
        sentCsrf = request.headers.get("x-csrf-token");
        sentIdempotency = request.headers.get("idempotency-key");
        return HttpResponse.json(
          {
            id: book.id,
            libraryId: library.id,
            catalogEntryId: book.catalogEntryId,
            format: "Print",
            medium: "Physical",
            state: "Available",
            createdAt: book.createdAt,
          },
          { status: 201 },
        );
      }),
    );
    await renderApplication(undefined, booksPath);
    expect(
      await screen.findByRole("heading", { name: "No books here yet" }),
    ).toBeVisible();

    await userEvent.type(screen.getByLabelText("Title"), book.title);
    await userEvent.type(
      screen.getByLabelText("Authors (optional)"),
      book.authors[0],
    );
    await userEvent.type(screen.getByLabelText("ISBN (optional)"), book.isbn);
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));

    expect(
      await screen.findByRole("heading", { name: book.title }),
    ).toBeVisible();
    expect(sentCsrf).toBe("csrf-token-value");
    expect(sentIdempotency).toMatch(/^[0-9a-f-]{36}$/i);
    expect(sentBody).toMatchObject({
      title: book.title,
      authors: [book.authors[0]],
      isbn: book.isbn,
      format: "Print",
      copyMedium: "Physical",
    });
    expect(listCalls).toBe(2);
  });

  it("validates the title locally and renders the Turkish empty state", async () => {
    let createCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries/:libraryId/books", () => {
        createCalls += 1;
        return HttpResponse.json({}, { status: 201 });
      }),
    );
    await renderApplication("tr", booksPath);
    expect(
      await screen.findByRole("heading", { name: "Burada henüz kitap yok" }),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Kitap ekle" }));
    const title = screen.getByLabelText("Başlık");
    expect(title).toHaveFocus();
    expect(title).toHaveAttribute("aria-invalid", "true");
    expect(createCalls).toBe(0);
  });

  it("submits and resets progressive edition details", async () => {
    let sentBody: unknown;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        sentBody = await request.clone().json();
        return HttpResponse.json(
          {
            id: book.id,
            libraryId: library.id,
            catalogEntryId: book.catalogEntryId,
            format: "Audiobook",
            medium: "Digital",
            state: "Active",
            createdAt: book.createdAt,
          },
          { status: 201 },
        );
      }),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await userEvent.type(screen.getByLabelText("Title"), "Poetics");
    await userEvent.selectOptions(screen.getByLabelText("Format"), "Audiobook");
    await userEvent.selectOptions(screen.getByLabelText("Medium"), "Digital");
    await userEvent.click(screen.getByText("More edition details"));
    await userEvent.type(
      screen.getByLabelText("Title language (optional)"),
      "tr",
    );
    await userEvent.type(
      screen.getByLabelText("Original title (optional)"),
      "Περὶ ποιητικῆς",
    );
    await userEvent.type(
      screen.getByLabelText("Original title language (optional)"),
      "grc",
    );
    await userEvent.type(
      screen.getByLabelText("Subtitle (optional)"),
      "A new translation",
    );
    await userEvent.type(
      screen.getByLabelText("Edition language (optional)"),
      "en-GB",
    );
    await userEvent.type(
      screen.getByLabelText("Publisher (optional)"),
      "Legivum Press",
    );
    await userEvent.type(
      screen.getByLabelText("Edition number (optional)"),
      "2",
    );
    await userEvent.type(
      screen.getByLabelText("Edition statement (optional)"),
      "Second edition",
    );
    await userEvent.type(
      screen.getByLabelText("Duration in seconds (optional)"),
      "7200",
    );
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));

    expect(await screen.findByText("Book added.")).toBeVisible();
    expect(sentBody).toMatchObject({
      title: "Poetics",
      titleLanguage: "tr",
      originalTitle: "Περὶ ποιητικῆς",
      originalTitleLanguage: "grc",
      subtitle: "A new translation",
      editionLanguage: "en-GB",
      publisher: "Legivum Press",
      editionNumber: 2,
      editionStatement: "Second edition",
      durationSeconds: 7200,
      format: "Audiobook",
      copyMedium: "Digital",
    });
    expect(screen.getByLabelText("Original title (optional)")).toHaveValue("");
    expect(screen.getByLabelText("Edition number (optional)")).toHaveValue(
      null,
    );
    expect(screen.getByLabelText("Duration in seconds (optional)")).toHaveValue(
      null,
    );
  });

  it("rejects invalid language, original-title dependency, and numeric details locally", async () => {
    let createCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries/:libraryId/books", () => {
        createCalls += 1;
        return HttpResponse.json({}, { status: 201 });
      }),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await userEvent.type(screen.getByLabelText("Title"), "Poetics");
    await userEvent.click(screen.getByText("More edition details"));
    await userEvent.type(
      screen.getByLabelText("Original title language (optional)"),
      "grc",
    );
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(await screen.findByText(/valid whole numbers/i)).toBeVisible();
    expect(createCalls).toBe(0);

    await userEvent.type(
      screen.getByLabelText("Original title (optional)"),
      "Poetica",
    );
    await userEvent.clear(
      screen.getByLabelText("Original title language (optional)"),
    );
    await userEvent.type(
      screen.getByLabelText("Original title language (optional)"),
      "bad_tag",
    );
    await userEvent.type(
      screen.getByLabelText("Edition number (optional)"),
      "1.5",
    );
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(createCalls).toBe(0);
  });

  it("reuses a key for a network retry and rotates it when input changes", async () => {
    const keys: string[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries/:libraryId/books", ({ request }) => {
        keys.push(request.headers.get("idempotency-key") ?? "");
        return HttpResponse.json({}, { status: 503 });
      }),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    const title = screen.getByLabelText("Title");
    await userEvent.type(title, "Poetics");
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    await screen.findByText("The book could not be added. Try again.");
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    await userEvent.type(title, " revised");
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(keys).toHaveLength(3);
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[1]);
  });

  it("shows conflict and forbidden create outcomes", async () => {
    let status = 409;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({}, { status }),
      ),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await userEvent.type(screen.getByLabelText("Title"), "Poetics");
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(await screen.findByText(/retry conflicted/i)).toBeVisible();
    status = 403;
    await userEvent.type(screen.getByLabelText("Title"), " revised");
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(await screen.findByText(/role cannot add books/i)).toBeVisible();
  });
});
