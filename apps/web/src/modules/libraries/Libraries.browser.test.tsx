import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";
import Dexie from "dexie";

import { appRoutes } from "../../app/router";
import {
  deriveLocalPartitionName,
  openDexieLocalDataStore,
} from "../../offline/dexieLocalDataStore";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { libraryFeed } from "../../test/mocks/librarySyncHandlers";
import {
  authenticatedMe,
  mockAccount,
  setupStatus,
  unauthenticatedMe,
} from "../../test/mocks/identityHandlers";

const library = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
  name: "History of Philosophy",
  description: "Chronological reading library",
  isVisibleOnProfile: false,
  role: "Owner",
  createdAt: "2026-08-11T15:30:00Z",
  joinedAt: "2026-08-11T15:30:00Z",
} as const;

afterEach(async () => {
  cleanup();
  vi.restoreAllMocks();
  await deleteLocalPartitions();
  window.localStorage.clear();
  window.history.replaceState(null, "", "/");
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
  return router;
}

async function openNewLibrary(label: string) {
  const [button] = screen.getAllByRole("button", { name: label });
  if (button === undefined) throw new Error(`No "${label}" button.`);
  await userEvent.click(button);
}

// Adding a book starts from the library's "Add book" menu.
async function openAddBook(choice: string, menuLabel = "Add book") {
  await userEvent.click(await screen.findByRole("button", { name: menuLabel }));
  await userEvent.click(screen.getByRole("menuitem", { name: choice }));
}

// The add-book dialog's submit button shares its name with the menu button.
function addBookSubmit() {
  return within(screen.getByRole("dialog")).getByRole("button", {
    name: /^(Add book|Kitap ekle)$/,
  });
}

// Per-book actions live in each card's actions menu.
async function openBookActions(container: HTMLElement = document.body) {
  await userEvent.click(
    within(container).getByRole("button", { name: /^Actions for / }),
  );
}

async function waitForLibrarySnapshot(
  expectedName: string = library.name,
): Promise<void> {
  const store = await openDexieLocalDataStore({
    accountId: mockAccount.accountId,
    instanceOrigin: window.location.origin,
  });
  try {
    await waitFor(async () => {
      expect(
        (await store.readLibraryPage(null))?.items.some(
          (item) => item.name === expectedName,
        ),
      ).toBe(true);
    });
  } finally {
    store.close();
  }
}

async function deleteLocalPartitions(): Promise<void> {
  const databaseNames = await Promise.all(
    [mockAccount.accountId, "00000000-0000-0000-0000-0000000000b2"].map(
      (accountId) =>
        deriveLocalPartitionName({
          accountId,
          instanceOrigin: window.location.origin,
        }),
    ),
  );
  // close() can still be draining an in-flight initialization transaction.
  // Wait for IDB's actual deletion completion; an onblocked event is not failure.
  await Promise.all(databaseNames.map((name) => Dexie.delete(name)));
}

// The whole list is fetched quietly once the libraries are in step.
const noBooks = () =>
  http.get("/api/v1/libraries/:libraryId/books", () =>
    HttpResponse.json({ items: [], nextCursor: null }),
  );

describe("libraries", () => {
  it("falls back to the same account's saved libraries as read-only offline data", async () => {
    apiWorker.use(
      authenticatedMe(),
      noBooks(),
      libraryFeed(() => [library]),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [library], nextCursor: "next-page" }),
      ),
    );
    await renderApplication();
    expect(
      await screen.findByRole("heading", { name: library.name }),
    ).toBeVisible();

    await waitForLibrarySnapshot();
    cleanup();
    apiWorker.use(
      authenticatedMe(),
      noBooks(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
    );
    await renderApplication();

    expect(await screen.findByText("Offline saved copy")).toBeVisible();
    expect(screen.getByRole("heading", { name: library.name })).toBeVisible();
    expect(
      screen.queryByRole("heading", { name: "Create a library" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });

  it("shows an honest offline empty state when this account has no saved libraries", async () => {
    apiWorker.use(
      http.get("/api/v1/sync/libraries", () => HttpResponse.error()),
      authenticatedMe({
        accountId:
          "00000000-0000-0000-0000-0000000000b2" as typeof mockAccount.accountId,
      }),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
    );
    await renderApplication("tr");

    expect(
      await screen.findByRole("heading", {
        name: "Çevrimdışı kullanılabilecek kayıtlı kütüphane yok",
      }),
    ).toBeVisible();
  });

  it("does not disguise a malformed server response as an offline outage", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [library], nextCursor: null }),
      ),
    );
    await renderApplication();
    expect(
      await screen.findByRole("heading", { name: library.name }),
    ).toBeVisible();

    cleanup();
    apiWorker.use(
      authenticatedMe(),
      http.get(
        "/api/v1/libraries",
        () =>
          new HttpResponse("{malformed", {
            headers: { "Content-Type": "application/json" },
          }),
      ),
    );
    await renderApplication();

    expect(
      await screen.findByRole("heading", {
        name: "Libraries could not be loaded.",
      }),
    ).toBeVisible();
    expect(screen.queryByText("Offline saved copy")).not.toBeInTheDocument();
  });

  it("never appends a stale cached page when online pagination loses the network", async () => {
    const staleSecondPage = {
      ...library,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de8",
      name: "Stale second page",
    };
    apiWorker.use(
      authenticatedMe(),
      noBooks(),
      libraryFeed(() => [library]),
      http.get("/api/v1/libraries", ({ request }) =>
        new URL(request.url).searchParams.has("cursor")
          ? HttpResponse.json({ items: [staleSecondPage], nextCursor: null })
          : HttpResponse.json({ items: [library], nextCursor: "next-page" }),
      ),
    );
    await renderApplication();
    await userEvent.click(
      await screen.findByRole("button", { name: "Load more" }),
    );
    expect(
      await screen.findByRole("heading", { name: staleSecondPage.name }),
    ).toBeVisible();

    await waitForLibrarySnapshot();
    cleanup();
    const freshFirstPage = { ...library, name: "Current first page" };
    apiWorker.use(
      authenticatedMe(),
      noBooks(),
      libraryFeed(() => [freshFirstPage]),
      http.get("/api/v1/libraries", ({ request }) =>
        new URL(request.url).searchParams.has("cursor")
          ? HttpResponse.error()
          : HttpResponse.json({
              items: [freshFirstPage],
              nextCursor: "next-page",
            }),
      ),
    );
    await renderApplication();
    await waitForLibrarySnapshot(freshFirstPage.name);
    await userEvent.click(
      await screen.findByRole("button", { name: "Load more" }),
    );

    expect(await screen.findByText("Offline saved copy")).toBeVisible();
    expect(
      screen.getByRole("heading", { name: freshFirstPage.name }),
    ).toBeVisible();
    expect(
      screen.queryByRole("heading", { name: staleSecondPage.name }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });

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
    await openNewLibrary("New library");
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
      isVisibleOnProfile: false,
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
    await openNewLibrary("Yeni kütüphane");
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

    await openNewLibrary("New library");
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
      activeBookCount: 1,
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
    // The active book count leads the row when the API reports it.
    expect(
      screen.getByText("1 book", { exact: false }).closest("p"),
    ).toHaveTextContent("1 book · Chronological reading library");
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
      setupStatus(false),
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

// Screens reached by a direct link resolve the library's name from the list.
function libraryListFallback() {
  apiWorker.use(
    http.get("/api/v1/libraries", () =>
      HttpResponse.json({ items: [library], nextCursor: null }),
    ),
  );
}

describe("library books", () => {
  beforeEach(libraryListFallback);
  const booksPath = `/libraries/${library.id}/books`;
  const book = {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
    catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
    title: "A History of Philosophy",
    subtitle: null,
    isbn: "9780192854188",
    format: "Print",
    medium: "Physical",
    scope: "Local",
    sharedEditionId: null,
    authors: ["Frederick Copleston"],
    translators: [],
    state: "Active",
    hideFromPublic: false,
    canEditMetadata: true,
    revision: 1,
    createdAt: "2026-08-13T13:30:00Z",
  } as const;

  it("falls back to saved books without exposing online actions", async () => {
    apiWorker.use(
      authenticatedMe(),
      libraryFeed(() => [library]),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [book], nextCursor: "next-page" }),
      ),
    );
    await renderApplication(undefined, booksPath);
    expect(
      await screen.findByRole("article", { name: book.title }),
    ).toBeVisible();

    await waitForLibrarySnapshot();
    cleanup();
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.error(),
      ),
    );
    await renderApplication(undefined, booksPath);

    expect(await screen.findByText("Offline saved copy")).toBeVisible();
    expect(screen.getByRole("article", { name: book.title })).toBeVisible();
    expect(
      screen.queryByRole("button", { name: "Add book" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /^Actions for / }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });
  it("closes expired offline books without waiting for another foreground request", async () => {
    const at = Date.now();
    const clock = vi.spyOn(Date, "now").mockReturnValue(at);
    apiWorker.use(
      authenticatedMe(),
      libraryFeed(() => [library]),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [library], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [book], nextCursor: null }),
      ),
    );
    await renderApplication();
    await waitForLibrarySnapshot();
    await userEvent.click(
      await screen.findByRole("link", { name: library.name }),
    );
    expect(
      await screen.findByRole("article", { name: book.title }),
    ).toBeVisible();
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.error(),
      ),
    );
    window.dispatchEvent(new Event("offline"));
    expect(await screen.findByText("Offline saved copy")).toBeVisible();
    expect(screen.getByRole("heading", { name: library.name })).toBeVisible();
    const unexpectedForeground = vi.fn();
    apiWorker.use(
      http.get("/api/v1/sync/libraries", () => HttpResponse.error()),
      http.get("/api/v1/libraries/:libraryId/books", () => {
        unexpectedForeground();
        return new Promise<never>(() => undefined);
      }),
    );
    clock.mockReturnValue(at + 31 * 86_400_000);
    window.dispatchEvent(new Event("focus"));
    expect(
      await screen.findByRole("heading", {
        name: "No saved books are available offline",
      }),
    ).toBeVisible();
    expect(
      screen.queryByRole("article", { name: book.title }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("heading", { name: library.name }),
    ).not.toBeInTheDocument();
    expect(unexpectedForeground).not.toHaveBeenCalled();
  });

  it.each(["metadata", "cover"] as const)(
    "closes an open %s editor when its book view becomes offline",
    async (editor) => {
      const at = Date.now();
      const clock = vi.spyOn(Date, "now").mockReturnValue(at);
      apiWorker.use(
        authenticatedMe(),
        libraryFeed(() => [library]),
        http.get("/api/v1/libraries/:libraryId/books", () =>
          HttpResponse.json({ items: [book], nextCursor: null }),
        ),
        http.get(
          "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId",
          () =>
            HttpResponse.json({
              catalogEntryId: book.catalogEntryId,
              editionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df4",
              workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
              revision: 1,
              title: book.title,
              titleLanguage: "en",
              originalTitle: null,
              originalTitleLanguage: null,
              subtitle: null,
              editionLanguage: "en",
              publisher: "Private draft publisher",
              publicationYear: 2003,
              editionNumber: 1,
              editionStatement: null,
              isbn: book.isbn,
              pageCount: 512,
              durationSeconds: null,
              authors: [...book.authors],
              translators: [],
              format: "Print",
            }),
        ),
      );
      await renderApplication(undefined, booksPath);
      await waitForLibrarySnapshot();
      const card = await screen.findByRole("article", { name: book.title });
      await openBookActions(card);
      await userEvent.click(
        within(card).getByRole("menuitem", {
          name: editor === "metadata" ? "Edit details" : "Change cover",
        }),
      );
      const dialog = await screen.findByRole("dialog", {
        name: editor === "metadata" ? "Edit book details" : "Book cover",
      });
      if (editor === "metadata")
        expect(await within(dialog).findByLabelText("Title")).toHaveValue(
          book.title,
        );
      else
        expect(
          await within(dialog).findByRole("button", {
            name: "Use this design",
          }),
        ).toBeVisible();
      apiWorker.use(
        http.get("/api/v1/libraries/:libraryId/books", () =>
          HttpResponse.error(),
        ),
        http.get("/api/v1/sync/libraries", () => HttpResponse.error()),
      );
      window.dispatchEvent(new Event("offline"));
      await waitFor(() => {
        expect(dialog).not.toBeInTheDocument();
      });
      clock.mockReturnValue(at + 31 * 86_400_000);
      window.dispatchEvent(new Event("focus"));
      expect(
        await screen.findByRole("heading", {
          name: "No saved books are available offline",
        }),
      ).toBeVisible();
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
      expect(screen.queryByDisplayValue(book.title)).not.toBeInTheDocument();
      expect(screen.queryByDisplayValue(book.isbn)).not.toBeInTheDocument();
    },
  );

  const sharedEditionId = "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa";
  const sharedEdition = {
    sharedEditionId,
    title: "The Republic",
    subtitle: null,
    isbn: "9780140455113",
    format: "Print",
    authors: ["Plato"],
    translators: ["Desmond Lee"],
  } as const;
  const audiobookEdition = {
    ...sharedEdition,
    sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb",
    subtitle: "An audio edition",
    isbn: null,
    format: "Audiobook",
  } as const;

  async function chooseSharedCatalog() {
    await openAddBook("From the shared catalog");
  }

  async function searchShared(query: string) {
    await userEvent.type(
      screen.getByLabelText("Search the shared catalog"),
      query,
    );
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
  }

  it("edits local metadata, refreshes the card, and reports a stale revision", async () => {
    const workId = "01989d56-e1db-7d8f-8f38-4f4b5ec04df3";
    let editableTitle: string = book.title;
    const editableAuthors: string[] = [...book.authors];
    let listedBook = {
      ...book,
      workId,
      scope: "Library",
      title: editableTitle,
      authors: [...editableAuthors],
      translators: [...book.translators] as string[],
    };
    let metadata = {
      catalogEntryId: book.catalogEntryId,
      editionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df4",
      workId,
      revision: 1,
      title: editableTitle,
      titleLanguage: "en",
      originalTitle: null,
      originalTitleLanguage: null,
      subtitle: null,
      editionLanguage: "en",
      publisher: "Old Press",
      publicationYear: 2003,
      editionNumber: 1,
      editionStatement: null,
      isbn: book.isbn,
      pageCount: 512,
      durationSeconds: null,
      authors: [...editableAuthors],
      translators: [] as string[],
      format: "Print",
      seriesTitle: "Oxford Companions",
      seriesNumber: "9",
      heightMillimetres: 195,
    };
    let conflict = false;
    let sentCsrf: string | null = null;
    let sentBody: Record<string, unknown> | null = null;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [listedBook], nextCursor: null }),
      ),
      http.get(
        "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId",
        () => HttpResponse.json(metadata),
      ),
      http.put(
        "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId",
        async ({ request }) => {
          sentCsrf = request.headers.get("x-csrf-token");
          sentBody = (await request.json()) as Record<string, unknown>;
          if (conflict) {
            return HttpResponse.json(
              {
                status: 409,
                code: "legivum.catalog.metadata_revision_conflict",
                traceId: "trace-test",
              },
              { status: 409 },
            );
          }
          metadata = {
            ...metadata,
            revision: 2,
            title: String(sentBody.title),
            authors: sentBody.authors as string[],
          };
          editableTitle = metadata.title;
          listedBook = {
            ...listedBook,
            title: metadata.title,
            authors: metadata.authors,
          };
          return HttpResponse.json(metadata);
        },
      ),
    );
    await renderApplication(undefined, booksPath);
    const card = await screen.findByRole("article", { name: book.title });
    const editButton = within(card).getByRole("button", {
      name: /^Actions for /,
    });
    await userEvent.click(editButton);
    await userEvent.click(
      within(card).getByRole("menuitem", { name: "Edit details" }),
    );

    const dialog = await screen.findByRole("dialog", {
      name: "Edit book details",
    });
    const title = await within(dialog).findByLabelText("Title");
    expect(within(dialog).getByRole("button", { name: "Close" })).toHaveFocus();
    expect(title).toHaveValue(book.title);
    expect(within(dialog).getByText("Print")).toBeVisible();
    await userEvent.clear(title);
    await userEvent.type(title, "A New History of Philosophy");
    await userEvent.clear(within(dialog).getByLabelText("Authors (optional)"));
    await userEvent.type(
      within(dialog).getByLabelText("Authors (optional)"),
      "Frederick Copleston, New Author",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Save changes" }),
    );

    expect(await screen.findByText("Book details updated.")).toBeVisible();
    expect(
      await screen.findByRole("heading", {
        name: "A New History of Philosophy",
      }),
    ).toBeVisible();
    expect(sentCsrf).toBe("csrf-token-value");
    expect(sentBody).toMatchObject({
      expectedRevision: 1,
      title: "A New History of Philosophy",
      authors: ["Frederick Copleston", "New Author"],
      // What the reader did not touch stays.
      seriesTitle: "Oxford Companions",
      seriesNumber: "9",
      heightMillimetres: 195,
    });
    expect(sentBody).not.toHaveProperty("format");

    conflict = true;
    await userEvent.type(title, " revised");
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Save changes" }),
    );
    expect(
      await screen.findByText(/changed elsewhere.*close and reopen/i),
    ).toBeVisible();
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Close" }),
    );
    expect(editButton).toHaveFocus();
  });

  it("hides metadata editing from a viewer", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({
          items: [{ ...book, canEditMetadata: false }],
          nextCursor: null,
        }),
      ),
    );
    await renderApplication(undefined, booksPath);

    const card = await screen.findByRole("article", { name: book.title });
    await openBookActions(card);
    expect(
      within(card).queryByRole("menuitem", { name: "Edit details" }),
    ).not.toBeInTheDocument();
  });

  it("locks the metadata form while one update is in flight", async () => {
    let releaseUpdate!: () => void;
    let markStarted!: () => void;
    const updateGate = new Promise<void>((resolve) => {
      releaseUpdate = resolve;
    });
    const updateStarted = new Promise<void>((resolve) => {
      markStarted = resolve;
    });
    let updateCalls = 0;
    const localBook = {
      ...book,
      workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
      scope: "Library",
    } as const;
    const metadata = {
      catalogEntryId: localBook.catalogEntryId,
      editionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df4",
      workId: localBook.workId,
      revision: 1,
      title: localBook.title,
      titleLanguage: "en",
      originalTitle: null,
      originalTitleLanguage: null,
      subtitle: null,
      editionLanguage: "en",
      publisher: null,
      publicationYear: null,
      editionNumber: null,
      editionStatement: null,
      isbn: localBook.isbn,
      pageCount: null,
      durationSeconds: null,
      authors: [...localBook.authors],
      translators: [] as string[],
      format: "Print" as const,
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [localBook], nextCursor: null }),
      ),
      http.get(
        "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId",
        () => HttpResponse.json(metadata),
      ),
      http.put(
        "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId",
        async () => {
          updateCalls += 1;
          markStarted();
          await updateGate;
          return HttpResponse.json({
            ...metadata,
            revision: 2,
            title: "Updated title",
          });
        },
      ),
    );
    await renderApplication(undefined, booksPath);
    const card = await screen.findByRole("article", { name: localBook.title });
    await openBookActions(card);
    await userEvent.click(
      within(card).getByRole("menuitem", { name: "Edit details" }),
    );
    const dialog = await screen.findByRole("dialog", {
      name: "Edit book details",
    });
    const title = await within(dialog).findByLabelText("Title");
    const save = within(dialog).getByRole("button", { name: "Save changes" });

    await userEvent.clear(title);
    await userEvent.type(title, "Updated title");
    await userEvent.click(save);
    await updateStarted;

    expect(title).toBeDisabled();
    expect(save).toBeDisabled();
    save
      .closest("form")
      ?.dispatchEvent(
        new SubmitEvent("submit", { bubbles: true, cancelable: true }),
      );
    expect(updateCalls).toBe(1);

    releaseUpdate();
    expect(await screen.findByText("Book details updated.")).toBeVisible();
    expect(updateCalls).toBe(1);
  });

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
      await screen.findByRole("link", { name: library.name }),
    );

    expect(
      await screen.findByRole("heading", { name: book.title }),
    ).toBeVisible();
    expect(screen.getByRole("article", { name: book.title })).toBeVisible();
    expect(screen.getByText(book.authors[0])).toBeVisible();
    // The end of the list is near, so the next page comes by itself.
    expect(
      await screen.findByRole("heading", { name: second.title }),
    ).toBeVisible();
    expect(screen.getByRole("heading", { name: book.title })).toBeVisible();
    expect(screen.queryByRole("button", { name: "Load more" })).toBeNull();
  });

  // Books with their own works, two pages of them.
  const manyBooks = Array.from({ length: 80 }, (_, index) => {
    const suffix = String(index).padStart(12, "0");
    return {
      ...book,
      id: `01989d56-e1db-7d8f-8f38-${suffix}`,
      catalogEntryId: `01989d56-e1db-7d8f-9f38-${suffix}`,
      workId: `01989d56-e1db-7d8f-af38-${suffix}`,
      title: `Book ${String(index)}`,
      hasCover: index === 0,
      coverRevision: index === 0 ? 3 : null,
    };
  });
  const serveManyBooks = (requests: URL[] = []) => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [library], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/books", ({ request }) => {
        const url = new URL(request.url);
        requests.push(url);
        const second = url.searchParams.has("cursor");
        return HttpResponse.json({
          items: second ? manyBooks.slice(50) : manyBooks.slice(0, 50),
          nextCursor: second ? null : "next",
        });
      }),
      http.get("/api/v1/reading-states", ({ request }) => {
        const ids = new URL(request.url).searchParams.get("workIds") ?? "";
        // The server's own limit.
        return ids.split(",").length > 50
          ? HttpResponse.json({}, { status: 400 })
          : HttpResponse.json({ items: [] });
      }),
      http.get(
        "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover/content",
        () => HttpResponse.json({}, { status: 404 }),
      ),
    );
    return requests;
  };

  it("offers reading actions for every book of a long list", async () => {
    serveManyBooks();
    await renderApplication(undefined, `/libraries/${library.id}/books`);
    await screen.findByRole("article", { name: "Book 0" });
    window.scrollTo(0, document.documentElement.scrollHeight);
    for (const name of ["Book 79", "Book 0"]) {
      await openBookActions(
        await screen.findByRole("article", { name }, { timeout: 8_000 }),
      );
      await waitFor(() => {
        expect(
          screen.getByRole("menuitem", { name: "Mark as read" }),
        ).toBeEnabled();
      });
      await userEvent.keyboard("{Escape}");
    }
  });

  it("says once that a listed book is read, with a rating and an undo", async () => {
    serveManyBooks();
    const attemptId = "0198ba45-4b40-7d87-b299-5099e34e0a02";
    const entryId = "0198ba45-4b40-7d87-b299-5099e34e0a09";
    let restored = false;
    apiWorker.use(
      http.post("/api/v1/readings", () =>
        HttpResponse.json(
          { id: "reading", title: "Book 0", attempts: [{ id: attemptId }] },
          { status: 201 },
        ),
      ),
      http.get("/api/v1/to-read/works", () =>
        HttpResponse.json({
          works: [],
          recentlyFinished: [{ entryId, attemptId, title: "Book 0" }],
        }),
      ),
      http.post(`/api/v1/to-read/entries/${entryId}/restore`, () => {
        restored = true;
        return HttpResponse.json({ listRevision: 2, entry: { id: entryId } });
      }),
    );
    await renderApplication(undefined, `/libraries/${library.id}/books`);
    await openBookActions(
      await screen.findByRole("article", { name: "Book 0" }),
    );
    const read = screen.getByRole("menuitem", { name: "Mark as read" });
    await waitFor(() => {
      expect(read).toBeEnabled();
    });
    await userEvent.click(read);

    const notice = await screen.findByText(
      "Marked Book 0 as read and took it off your list.",
    );
    expect(notice.parentElement?.parentElement?.children).toHaveLength(1);
    expect(screen.getByRole("link", { name: "Rate it" })).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Undo" }));
    expect(
      await screen.findByText("Book 0 is back on your list."),
    ).toBeVisible();
    expect(restored).toBe(true);
  });

  it("keeps the books when the next ones cannot be loaded", async () => {
    let broken = true;
    serveManyBooks();
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/books", ({ request }) =>
        new URL(request.url).searchParams.has("cursor")
          ? broken
            ? HttpResponse.json({}, { status: 500 })
            : HttpResponse.json({ items: [manyBooks[1]], nextCursor: null })
          : HttpResponse.json({ items: [manyBooks[0]], nextCursor: "next" }),
      ),
    );
    await renderApplication(undefined, `/libraries/${library.id}/books`);
    expect(
      await screen.findByText("The next books could not be loaded."),
    ).toBeVisible();
    expect(screen.getByRole("article", { name: "Book 0" })).toBeVisible();
    broken = false;
    await userEvent.click(screen.getByRole("button", { name: "Load more" }));
    expect(
      await screen.findByRole("article", { name: "Book 1" }),
    ).toBeVisible();
  });

  it("asks for the chosen order and remembers it", async () => {
    const requests = serveManyBooks();
    await renderApplication(undefined, `/libraries/${library.id}/books`);
    await screen.findByRole("article", { name: "Book 0" });
    expect(requests[0]?.searchParams.get("sort")).toBe("Newest");
    await userEvent.selectOptions(
      screen.getByLabelText("Order"),
      "Publisher A–Z",
    );
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get("sort")).toBe("Publisher");
    });
    cleanup();
    await renderApplication(undefined, `/libraries/${library.id}/books`);
    expect(await screen.findByLabelText("Order")).toHaveValue("Publisher");
  });

  it("comes back from a book to the same place, without fetching covers again", async () => {
    const requests = serveManyBooks();
    let pictures = 0;
    const picture = await new OffscreenCanvas(2, 3)
      .getContext("2d")
      ?.canvas.convertToBlob({ type: "image/jpeg" });
    if (picture === undefined) throw new Error("No picture.");
    apiWorker.use(
      http.get(
        "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover/content",
        () => {
          pictures += 1;
          return new HttpResponse(picture, {
            headers: { "Content-Type": "image/jpeg" },
          });
        },
      ),
      http.get("/api/v1/libraries/:libraryId/copies/:copyId", () =>
        HttpResponse.json({}, { status: 404 }),
      ),
    );
    const router = await renderApplication(
      undefined,
      `/libraries/${library.id}/books`,
    );
    const first = await screen.findByRole("article", { name: "Book 0" });
    await waitFor(() => {
      expect(first.querySelector("img")).not.toBeNull();
    });
    await userEvent.click(screen.getByRole("button", { name: "Shelf" }));
    await userEvent.click(screen.getByRole("button", { name: "Covers" }));
    expect(
      screen.getByRole("article", { name: "Book 0" }).querySelector("img"),
    ).not.toBeNull();

    window.scrollTo(0, document.documentElement.scrollHeight);
    const far = await screen.findByRole(
      "article",
      { name: "Book 70" },
      { timeout: 8_000 },
    );
    far.scrollIntoView({ block: "center" });
    const place = window.scrollY;
    expect(place).toBeGreaterThan(500);
    // Each page is asked for once.
    expect(
      requests.filter(({ searchParams }) => searchParams.has("cursor")),
    ).toHaveLength(1);
    await userEvent.click(within(far).getByRole("link"));
    await screen.findByText("This copy is unavailable.");
    expect(window.scrollY).toBe(0);

    await router.navigate(-1);
    expect(
      await screen.findByRole("article", { name: "Book 70" }),
    ).toBeVisible();
    expect(Math.abs(window.scrollY - place)).toBeLessThan(5);
    // The refresh that follows does not shorten the list.
    await waitFor(() => {
      expect(screen.queryByRole("button", { name: "Loading…" })).toBeNull();
    });
    expect(screen.getByRole("article", { name: "Book 79" })).toBeVisible();
    expect(Math.abs(window.scrollY - place)).toBeLessThan(5);
    expect(pictures).toBe(1);
  });

  it("keeps the library name while switching to archived books", async () => {
    let releaseArchived: () => void = () => undefined;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [library], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        if (new URL(request.url).searchParams.get("state") === "Archived") {
          await new Promise<void>((resolve) => {
            releaseArchived = resolve;
          });
          return HttpResponse.json({ items: [], nextCursor: null });
        }
        return HttpResponse.json({ items: [book], nextCursor: null });
      }),
    );
    await renderApplication();
    await userEvent.click(
      await screen.findByRole("link", { name: library.name }),
    );
    expect(
      await screen.findByRole("heading", { level: 1, name: library.name }),
    ).toBeVisible();

    await userEvent.click(screen.getByRole("button", { name: "Archived" }));
    expect(screen.getByRole("heading", { level: 1 })).toHaveAccessibleName(
      library.name,
    );
    releaseArchived();
    expect(
      await screen.findByRole("heading", { name: "No archived copies" }),
    ).toBeVisible();
    expect(screen.getByRole("heading", { level: 1 })).toHaveAccessibleName(
      library.name,
    );
  });

  it("edits, locates, and archives a copy from its detail page", async () => {
    const rootLocation = {
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04daa",
      libraryId: library.id,
      parentLocationId: null,
      name: "Home",
      type: "Building",
      description: null,
      depth: 0,
      sortOrder: 0,
    } as const;
    const shelfLocation = {
      ...rootLocation,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04dab",
      parentLocationId: rootLocation.id,
      name: "Philosophy shelf",
      type: null,
      depth: 1,
    } as const;
    let copy = {
      id: book.id,
      libraryId: library.id,
      catalogEntryId: book.catalogEntryId,
      title: book.title,
      subtitle: null,
      isbn: book.isbn,
      format: book.format,
      medium: book.medium,
      state: "Active",
      location: null,
      condition: null,
      acquiredOn: null,
      acquisitionSource: null,
      note: null,
      canEdit: true,
      revision: 1,
      createdAt: book.createdAt,
      updatedAt: book.createdAt,
      authors: book.authors,
      translators: book.translators,
      // The edition's details arrive with the copy.
      edition: {
        catalogEntryId: book.catalogEntryId,
        editionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df4",
        workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
        revision: 1,
        title: book.title,
        titleLanguage: null,
        originalTitle: null,
        originalTitleLanguage: null,
        subtitle: null,
        editionLanguage: null,
        publisher: "Image Books",
        publicationYear: 1993,
        editionNumber: null,
        editionStatement: null,
        isbn: book.isbn,
        pageCount: 524,
        durationSeconds: null,
        authors: [...book.authors],
        translators: [],
        format: "Print",
      },
    } as Record<string, unknown>;
    let updateBody: unknown;
    let locationCsrf: string | null = null;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/copies/:copyId", () =>
        HttpResponse.json(copy),
      ),
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({ items: [rootLocation], isTruncated: false }),
      ),
      http.post("/api/v1/libraries/:libraryId/locations", ({ request }) => {
        locationCsrf = request.headers.get("x-csrf-token");
        return HttpResponse.json(shelfLocation, { status: 201 });
      }),
      http.put(
        "/api/v1/libraries/:libraryId/copies/:copyId",
        async ({ request }) => {
          updateBody = await request.clone().json();
          copy = {
            ...copy,
            ...(updateBody as object),
            location: {
              id: shelfLocation.id,
              name: shelfLocation.name,
              type: null,
              depth: 1,
            },
            revision: 2,
          };
          return HttpResponse.json(copy);
        },
      ),
      http.post("/api/v1/libraries/:libraryId/copies/:copyId/archive", () => {
        copy = { ...copy, state: "Archived", revision: 3 };
        return HttpResponse.json(copy);
      }),
      http.get("/api/v1/reading-states", () =>
        HttpResponse.json({ items: [] }),
      ),
    );
    await renderApplication(
      undefined,
      `/libraries/${library.id}/copies/${book.id}`,
    );

    expect(
      await screen.findByRole("heading", { name: book.title }),
    ).toBeVisible();
    expect(await screen.findByText("Image Books")).toBeVisible();
    expect(screen.getByText("524")).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Edit copy" }));
    await userEvent.click(screen.getByText("Create a location"));
    await userEvent.type(
      screen.getByLabelText("Location name"),
      shelfLocation.name,
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Parent location"),
      rootLocation.id,
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Create location" }),
    );
    expect(
      await screen.findByText("Location created and selected."),
    ).toBeVisible();
    expect(locationCsrf).toBe("csrf-token-value");
    expect(screen.getByLabelText("Location")).toHaveValue(shelfLocation.id);

    await userEvent.selectOptions(
      screen.getByLabelText("Binding"),
      "Hardcover with dust jacket",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Condition"),
      "Very good",
    );
    await userEvent.type(screen.getByLabelText("Private note"), "Signed copy");
    await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Copy details saved.")).toBeVisible();
    expect(updateBody).toMatchObject({
      expectedRevision: 1,
      locationId: shelfLocation.id,
      binding: "HardcoverWithJacket",
      condition: "Very good",
      note: "Signed copy",
    });

    expect(screen.getByText("Philosophy shelf")).toBeVisible();
    expect(screen.getByText("Very good")).toBeVisible();

    await userEvent.click(screen.getByRole("button", { name: "Book actions" }));
    await userEvent.click(
      screen.getByRole("menuitem", { name: "Archive copy" }),
    );
    expect(await screen.findByText("Copy archived.")).toBeVisible();
    expect(screen.getByText("Archived")).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Book actions" }));
    expect(
      screen.getByRole("menuitem", { name: "Restore copy" }),
    ).toBeVisible();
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
    expect(
      screen.getByRole("link", { name: /^Photograph the cover/u }),
    ).toHaveAttribute("href", booksPath.replace(/books$/u, "intake"));
    expect(
      screen.getByRole("link", { name: /^Bring your Goodreads list/u }),
    ).toHaveAttribute("href", booksPath.replace(/books$/u, "import"));

    await userEvent.click(
      screen.getByRole("button", { name: /^Type it yourself/u }),
    );
    await userEvent.type(screen.getByLabelText("Title"), book.title);
    await userEvent.type(
      screen.getByLabelText("Authors (optional)"),
      book.authors[0],
    );
    await userEvent.type(screen.getByLabelText("ISBN (optional)"), book.isbn);
    await userEvent.click(addBookSubmit());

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
    await openAddBook("Elle gir", "Kitap ekle");
    await userEvent.click(addBookSubmit());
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
    await openAddBook("Type the details");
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
    await userEvent.click(addBookSubmit());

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
    await openAddBook("Type the details");
    await userEvent.type(screen.getByLabelText("Title"), "Poetics");
    await userEvent.click(screen.getByText("More edition details"));
    await userEvent.type(
      screen.getByLabelText("Original title language (optional)"),
      "grc",
    );
    await userEvent.click(addBookSubmit());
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
    await userEvent.click(addBookSubmit());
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
    await openAddBook("Type the details");
    const title = screen.getByLabelText("Title");
    await userEvent.type(title, "Poetics");
    await userEvent.click(addBookSubmit());
    await screen.findByText("The book could not be added. Try again.");
    await userEvent.click(addBookSubmit());
    await userEvent.type(title, " revised");
    await userEvent.click(addBookSubmit());
    await waitFor(() => {
      expect(keys).toHaveLength(3);
    });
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
    await openAddBook("Type the details");
    await userEvent.type(screen.getByLabelText("Title"), "Poetics");
    await userEvent.click(addBookSubmit());
    expect(await screen.findByText(/retry conflicted/i)).toBeVisible();
    status = 403;
    await userEvent.type(screen.getByLabelText("Title"), " revised");
    await userEvent.click(addBookSubmit());
    expect(await screen.findByText(/role cannot add books/i)).toBeVisible();
  });

  it("offers every way to add a book from one menu", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });

    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(
      screen.getByRole("menuitem", { name: "Scan barcode or type ISBN" }),
    ).toHaveAttribute("href", `/libraries/${library.id}/intake#isbn`);
    expect(
      screen.getByRole("menuitem", { name: "Photograph the cover or search" }),
    ).toHaveAttribute("href", `/libraries/${library.id}/intake`);
    await userEvent.click(
      screen.getByRole("menuitem", { name: "Type the details" }),
    );
    const dialog = await screen.findByRole("dialog", { name: "Add a book" });
    expect(within(dialog).getByLabelText("Title")).toBeVisible();
    expect(screen.queryByLabelText("Search the shared catalog")).toBeNull();
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Close" }),
    );
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await chooseSharedCatalog();
    expect(
      await screen.findByRole("dialog", {
        name: "Add from the shared catalog",
      }),
    ).toBeVisible();
    expect(screen.getByLabelText("Search the shared catalog")).toBeVisible();
    expect(screen.queryByLabelText("Title")).toBeNull();
    expect(
      screen.getByText("Search the shared catalog to see editions here."),
    ).toBeVisible();
  });

  it("requires two characters before searching the shared catalog", async () => {
    let searchCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/catalog/editions", () => {
        searchCalls += 1;
        return HttpResponse.json({ items: [] });
      }),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await chooseSharedCatalog();

    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    const queryInput = screen.getByLabelText("Search the shared catalog");
    expect(
      await screen.findByText(
        "Enter between 2 and 100 characters without line breaks.",
      ),
    ).toBeVisible();
    expect(queryInput).toHaveFocus();
    expect(queryInput).toHaveAttribute("aria-invalid", "true");
    expect(searchCalls).toBe(0);

    await userEvent.type(queryInput, "a");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    expect(searchCalls).toBe(0);

    await userEvent.type(queryInput, "b");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    expect(await screen.findByText(/No shared edition matches/i)).toBeVisible();
    expect(searchCalls).toBe(1);
  });

  it("reports loading, empty, and error shared catalog searches", async () => {
    let searchCalls = 0;
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/catalog/editions", async () => {
        searchCalls += 1;
        if (searchCalls === 1) {
          await gate;
          return HttpResponse.json({ items: [] });
        }
        return HttpResponse.json({}, { status: 503 });
      }),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await chooseSharedCatalog();

    await searchShared("Republic");
    expect(
      await screen.findByText("Searching the shared catalog…"),
    ).toBeVisible();
    release();
    expect(
      await screen.findByText("No shared edition matches this search."),
    ).toBeVisible();

    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    expect(
      await screen.findByText(
        "The shared catalog could not be searched. Try again.",
      ),
    ).toBeVisible();
    expect(searchCalls).toBe(2);
  });

  it("reuses a selected shared edition with a compatible medium and refreshes", async () => {
    let listCalls = 0;
    let sentBody: unknown;
    let sentCsrf: string | null = null;
    let sentIdempotency: string | null = null;
    const sharedCopy = {
      ...book,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfc",
      title: sharedEdition.title,
      isbn: sharedEdition.isbn,
      scope: "Shared",
      sharedEditionId,
      authors: [...sharedEdition.authors],
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: listCalls === 1 ? [] : [sharedCopy],
          nextCursor: null,
        });
      }),
      http.get("/api/v1/catalog/editions", ({ request }) => {
        const url = new URL(request.url);
        expect(url.searchParams.get("query")).toBe("Republic");
        return HttpResponse.json({
          items: [sharedEdition, audiobookEdition],
        });
      }),
      http.post(
        "/api/v1/libraries/:libraryId/books/from-shared",
        async ({ request }) => {
          sentBody = await request.clone().json();
          sentCsrf = request.headers.get("x-csrf-token");
          sentIdempotency = request.headers.get("idempotency-key");
          return HttpResponse.json({}, { status: 201 });
        },
      ),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await chooseSharedCatalog();
    await searchShared("Republic");

    // The audiobook edition accepts both media; the print edition does not.
    await userEvent.click(
      await screen.findByRole("radio", { name: /An audio edition/ }),
    );
    const mediumSelect = screen.getByLabelText("Medium");
    expect(mediumSelect).toBeEnabled();
    expect(
      within(mediumSelect)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual(["Physical", "Digital"]);

    await userEvent.click(screen.getByRole("radio", { name: /Plato · Print/ }));
    expect(screen.getByLabelText("Medium")).toBeDisabled();
    expect(screen.getByLabelText("Medium")).toHaveValue("Physical");

    await userEvent.click(screen.getByRole("button", { name: "Add copy" }));

    expect(
      await screen.findByRole("heading", { name: sharedEdition.title }),
    ).toBeVisible();
    expect(
      await screen.findByText("Copy added from the shared catalog."),
    ).toBeVisible();
    expect(sentBody).toEqual({
      sharedEditionId,
      copyMedium: "Physical",
      hideFromPublic: false,
    });
    expect(sentCsrf).toBe("csrf-token-value");
    expect(sentIdempotency).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
    );
    expect(listCalls).toBe(2);
  });

  it("replays one idempotency key for a reuse retry and rotates it on change", async () => {
    const keys: string[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/catalog/editions", () =>
        HttpResponse.json({ items: [sharedEdition, audiobookEdition] }),
      ),
      http.post(
        "/api/v1/libraries/:libraryId/books/from-shared",
        ({ request }) => {
          keys.push(request.headers.get("idempotency-key") ?? "");
          return HttpResponse.json({}, { status: 503 });
        },
      ),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await chooseSharedCatalog();
    await searchShared("Republic");

    await userEvent.click(
      await screen.findByRole("radio", { name: /Plato · Print/ }),
    );
    await userEvent.click(screen.getByRole("button", { name: "Add copy" }));
    expect(
      await screen.findByText("The copy could not be added. Try again."),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Add copy" }));
    await userEvent.click(
      screen.getByRole("radio", { name: /An audio edition/ }),
    );
    await userEvent.click(screen.getByRole("button", { name: "Add copy" }));

    await waitFor(() => {
      expect(keys).toHaveLength(3);
    });
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[1]);
  });

  it("explains a stale shared edition and a forbidden reuse", async () => {
    let status = 404;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/catalog/editions", () =>
        HttpResponse.json({ items: [sharedEdition] }),
      ),
      http.post("/api/v1/libraries/:libraryId/books/from-shared", () =>
        HttpResponse.json(
          {
            status,
            code:
              status === 404
                ? "legivum.catalog.shared_edition_not_found"
                : "legivum.libraries.book_add_forbidden",
            traceId: "trace-test",
          },
          { status },
        ),
      ),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("heading", { name: "No books here yet" });
    await chooseSharedCatalog();
    await searchShared("Republic");
    await userEvent.click(await screen.findByRole("radio", { name: /Plato/ }));

    await userEvent.click(screen.getByRole("button", { name: "Add copy" }));
    expect(
      await screen.findByText(
        "This edition is no longer in the shared catalog. Search again.",
      ),
    ).toBeVisible();

    status = 403;
    await userEvent.click(screen.getByRole("button", { name: "Add copy" }));
    expect(
      await screen.findByText("Your library role cannot add books."),
    ).toBeVisible();
  });

  it("offers promotion only to an instance admin on an unpromoted local book", async () => {
    const promoted = {
      ...book,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
      catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df4",
      title: "Meditations",
      sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df8",
    };
    const sharedBound = {
      ...book,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df5",
      catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df6",
      title: "The Odyssey",
      scope: "Shared",
      sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df9",
    };
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({
          items: [book, promoted, sharedBound],
          nextCursor: null,
        }),
      ),
    );
    await renderApplication(undefined, booksPath);

    const local = await screen.findByRole("article", { name: book.title });
    await openBookActions(local);
    expect(
      within(local).getByRole("menuitem", { name: "Share with catalog" }),
    ).toBeEnabled();
    expect(
      within(local).getByRole("menuitem", { name: "Edit details" }),
    ).toBeEnabled();
    expect(within(local).queryByText("Shared catalog")).toBeNull();
    await userEvent.keyboard("{Escape}");

    const promotedCard = screen.getByRole("article", { name: promoted.title });
    await openBookActions(promotedCard);
    expect(
      within(promotedCard).queryByRole("menuitem", {
        name: "Share with catalog",
      }),
    ).toBeNull();
    expect(within(promotedCard).getByText("Shared catalog")).toBeVisible();
    expect(
      within(promotedCard).getByRole("menuitem", { name: "Edit details" }),
    ).toBeEnabled();
    await userEvent.keyboard("{Escape}");

    const sharedCard = screen.getByRole("article", { name: sharedBound.title });
    await openBookActions(sharedCard);
    expect(within(sharedCard).getByText("Shared catalog")).toBeVisible();
    expect(
      within(sharedCard).queryByRole("menuitem", {
        name: "Share with catalog",
      }),
    ).toBeNull();
    expect(
      within(sharedCard).queryByRole("menuitem", { name: "Edit details" }),
    ).toBeNull();
  });

  it("hides every promotion action from a non-admin account", async () => {
    apiWorker.use(
      http.get("/api/v1/auth/me", () =>
        HttpResponse.json({ ...mockAccount, isInstanceAdmin: false }),
      ),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [book], nextCursor: null }),
      ),
    );
    await renderApplication(undefined, booksPath);

    await screen.findByRole("article", { name: book.title });
    await openBookActions();
    expect(
      screen.queryByRole("menuitem", { name: "Share with catalog" }),
    ).toBeNull();
    expect(screen.queryByText("Shared catalog")).toBeNull();
  });

  it("promotes a local edition, refreshes the list, and reports a rejection", async () => {
    let listCalls = 0;
    let promoteCalls = 0;
    let promotedPath: string | null = null;
    let promoteCsrf: string | null = null;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: [promoteCalls === 0 ? book : { ...book, sharedEditionId }],
          nextCursor: null,
        });
      }),
      http.post(
        "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId/promote",
        ({ request }) => {
          promoteCalls += 1;
          promotedPath = new URL(request.url).pathname;
          promoteCsrf = request.headers.get("x-csrf-token");
          return HttpResponse.json(
            {
              catalogEntryId: book.catalogEntryId,
              sharedEditionId,
              sharedWorkId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfd",
            },
            { status: 201 },
          );
        },
      ),
    );
    await renderApplication(undefined, booksPath);
    const card = await screen.findByRole("article", { name: book.title });

    await openBookActions(card);
    await userEvent.click(
      within(card).getByRole("menuitem", { name: "Share with catalog" }),
    );

    expect(
      await screen.findByText("This edition is now in the shared catalog."),
    ).toBeVisible();
    await openBookActions();
    expect(
      screen.queryByRole("menuitem", { name: "Share with catalog" }),
    ).toBeNull();
    expect(screen.getByText("Shared catalog")).toBeVisible();
    expect(promotedPath).toBe(
      `/api/v1/libraries/${library.id}/catalog-entries/${book.catalogEntryId}/promote`,
    );
    expect(promoteCsrf).toBe("csrf-token-value");
    expect(listCalls).toBe(2);
  });

  it("reports a forbidden promotion without changing the card", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [book], nextCursor: null }),
      ),
      http.post(
        "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId/promote",
        () =>
          HttpResponse.json(
            {
              status: 403,
              code: "legivum.catalog.promotion_forbidden",
              traceId: "trace-test",
            },
            { status: 403 },
          ),
      ),
    );
    await renderApplication(undefined, booksPath);
    await screen.findByRole("article", { name: book.title });

    await openBookActions();
    await userEvent.click(
      screen.getByRole("menuitem", { name: "Share with catalog" }),
    );

    expect(
      await screen.findByText(
        "Only an instance administrator can share an edition.",
      ),
    ).toBeVisible();
    await openBookActions();
    expect(
      screen.getByRole("menuitem", { name: "Share with catalog" }),
    ).toBeEnabled();
    expect(screen.queryByText("Shared catalog")).toBeNull();
  });
});

describe("library invitations", () => {
  beforeEach(libraryListFallback);
  const credential = `v1.${"A".repeat(43)}`;
  const invitation = {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df9",
    role: "Editor",
    allowsAccountCreation: true,
    effectiveAllowsAccountCreation: true,
    expiresAt: "2026-08-31T12:00:00Z",
    revision: 1,
    createdAt: "2026-08-24T12:00:00Z",
  } as const;

  it("creates, shows once, lists and revokes an invitation", async () => {
    let listCalls = 0;
    let createCsrf: string | null = null;
    let revokeCsrf: string | null = null;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/members", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/invitations", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: listCalls === 1 ? [] : [invitation],
          nextCursor: null,
        });
      }),
      http.post("/api/v1/libraries/:libraryId/invitations", ({ request }) => {
        createCsrf = request.headers.get("x-csrf-token");
        return HttpResponse.json(
          { ...invitation, credential },
          { status: 201 },
        );
      }),
      http.post(
        "/api/v1/libraries/:libraryId/invitations/:invitationId/revoke",
        ({ request }) => {
          revokeCsrf = request.headers.get("x-csrf-token");
          return new HttpResponse(null, { status: 204 });
        },
      ),
    );

    await renderApplication(undefined, `/libraries/${library.id}/invitations`);
    expect(
      await screen.findByText("There are no pending invitations."),
    ).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Create invitation" }),
    );

    expect(
      await screen.findByDisplayValue(
        `${window.location.origin}/join#${credential}`,
      ),
    ).toBeVisible();
    expect(await screen.findByText("Can create an account")).toBeVisible();
    expect(createCsrf).toBe("csrf-token-value");
    await userEvent.click(screen.getByRole("button", { name: "Revoke" }));
    expect(await screen.findByText("Invitation revoked.")).toBeVisible();
    expect(screen.queryByText("Can create an account")).toBeNull();
    expect(revokeCsrf).toBe("csrf-token-value");
  });

  it("reuses the idempotency key after an ambiguous creation failure", async () => {
    const requestKeys: string[] = [];
    let listCalls = 0;
    let createCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/members", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/invitations", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: listCalls === 1 ? [] : [invitation],
          nextCursor: null,
        });
      }),
      http.post("/api/v1/libraries/:libraryId/invitations", ({ request }) => {
        createCalls += 1;
        requestKeys.push(request.headers.get("idempotency-key") ?? "");
        if (createCalls === 1) return HttpResponse.error();
        return HttpResponse.json(
          {
            status: 409,
            code: "legivum.libraries.invitation_credential_already_issued",
            traceId: "trace-test",
          },
          { status: 409 },
        );
      }),
    );

    await renderApplication(undefined, `/libraries/${library.id}/invitations`);
    await screen.findByText("There are no pending invitations.");

    await userEvent.click(
      screen.getByRole("button", { name: "Create invitation" }),
    );
    expect(
      await screen.findByText("The invitation request failed. Try again."),
    ).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Create invitation" }),
    );

    expect(
      await screen.findByText(
        "A link was already issued for this request. Revoke it and create another.",
      ),
    ).toBeVisible();
    expect(await screen.findByText("Can create an account")).toBeVisible();
    expect(requestKeys).toHaveLength(2);
    expect(requestKeys[0]).not.toBe("");
    expect(requestKeys[1]).toBe(requestKeys[0]);
  });

  it("changes a member role and removes access", async () => {
    const ownerId = "01989d56-e1db-7d8f-8f38-4f4b5ec04da0";
    const memberId = "01989d56-e1db-7d8f-8f38-4f4b5ec04da1";
    let roleCsrf: string | null = null;
    let removeCsrf: string | null = null;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/invitations", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/libraries/:libraryId/members", () =>
        HttpResponse.json({
          items: [
            {
              accountId: memberId,
              username: "AdaReader",
              role: "Editor",
              joinedAt: "2026-08-25T12:00:00Z",
            },
            {
              accountId: ownerId,
              username: "LibraryOwner",
              role: "Owner",
              joinedAt: "2026-08-24T12:00:00Z",
            },
          ],
          nextCursor: null,
        }),
      ),
      http.patch(
        "/api/v1/libraries/:libraryId/members/:accountId",
        ({ request }) => {
          roleCsrf = request.headers.get("x-csrf-token");
          return new HttpResponse(null, { status: 204 });
        },
      ),
      http.delete(
        "/api/v1/libraries/:libraryId/members/:accountId",
        ({ request }) => {
          removeCsrf = request.headers.get("x-csrf-token");
          return new HttpResponse(null, { status: 204 });
        },
      ),
    );

    await renderApplication(undefined, `/libraries/${library.id}/invitations`);
    const roleSelect = await screen.findByRole("combobox", {
      name: "Role for AdaReader",
    });
    expect(screen.getByText("LibraryOwner")).toBeVisible();
    expect(screen.getByText("Owner")).toBeVisible();

    await userEvent.selectOptions(roleSelect, "Admin");
    expect(
      await screen.findByText("AdaReader's role was updated."),
    ).toBeVisible();
    expect(roleSelect).toHaveValue("Admin");
    expect(roleCsrf).toBe("csrf-token-value");

    await userEvent.click(screen.getByRole("button", { name: "Remove" }));
    expect(
      await screen.findByText(
        "Press Confirm removal to remove AdaReader from this library.",
      ),
    ).toBeVisible();
    expect(removeCsrf).toBeNull();
    await userEvent.click(
      screen.getByRole("button", { name: "Confirm removal" }),
    );
    expect(
      await screen.findByText("AdaReader was removed from this library."),
    ).toBeVisible();
    expect(screen.queryByText("AdaReader")).toBeNull();
    expect(removeCsrf).toBe("csrf-token-value");
  });

  it("clears the fragment and creates a non-admin account from an invitation", async () => {
    let acceptedBody: unknown;
    window.history.replaceState(null, "", `/join#${credential}`);
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(false),
      http.post("/api/v1/invitations/inspect", async ({ request }) => {
        expect(await request.clone().json()).toEqual({ credential });
        expect(window.location.hash).toBe("");
        return HttpResponse.json({
          libraryName: library.name,
          role: "Editor",
          expiresAt: invitation.expiresAt,
          allowsAccountCreation: true,
        });
      }),
      http.post("/api/v1/invitations/accept-new", async ({ request }) => {
        acceptedBody = await request.clone().json();
        return HttpResponse.json({
          accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa",
          username: "InvitedReader",
          isInstanceAdmin: false,
          libraryId: library.id,
          role: "Editor",
          csrfToken: "invited-csrf",
        });
      }),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );

    await renderApplication(undefined, "/join");
    expect(
      await screen.findByRole("heading", { name: library.name }),
    ).toBeVisible();
    expect(
      await screen.findByRole("heading", { name: "Create an account" }),
    ).toBeVisible();
    await userEvent.type(
      screen.getByLabelText("Username", { selector: "#join-new-username" }),
      "InvitedReader",
    );
    const password = "a sufficiently long password";
    await userEvent.type(
      screen.getByLabelText("Password", { selector: "#join-new-password" }),
      password,
    );
    await userEvent.type(screen.getByLabelText("Repeat password"), password);
    await userEvent.click(
      screen.getByRole("button", { name: "Create account and join" }),
    );

    expect(await screen.findByText("No books here yet")).toBeVisible();
    expect(screen.getByRole("heading", { name: library.name })).toBeVisible();
    expect(acceptedBody).toEqual({
      credential,
      username: "InvitedReader",
      password,
    });
  });

  it("creates no invited account before the earlier session is closed", async () => {
    window.history.replaceState(null, "", `/join#${credential}`);
    window.localStorage.setItem(
      "legivum.pending-revocation.v1",
      JSON.stringify({
        version: 1,
        instanceOrigin: window.location.origin,
        accountId: mockAccount.accountId,
        requestedAt: 1,
      }),
    );
    const order: string[] = [];
    apiWorker.use(
      http.get("/api/v1/auth/me", () => HttpResponse.error()),
      setupStatus(false),
      http.post("/api/v1/invitations/inspect", () =>
        HttpResponse.json({
          libraryName: library.name,
          role: "Editor",
          expiresAt: invitation.expiresAt,
          allowsAccountCreation: true,
        }),
      ),
      http.post("/api/v1/invitations/accept-new", () => {
        order.push("accept");
        return HttpResponse.json({
          accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa",
          username: "InvitedReader",
          isInstanceAdmin: false,
          libraryId: library.id,
          role: "Editor",
          csrfToken: "invited-csrf",
        });
      }),
      http.get("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    await renderApplication(undefined, "/join");
    const password = "a sufficiently long password";
    await userEvent.type(
      await screen.findByLabelText("Username", {
        selector: "#join-new-username",
      }),
      "InvitedReader",
    );
    await userEvent.type(
      screen.getByLabelText("Password", { selector: "#join-new-password" }),
      password,
    );
    await userEvent.type(screen.getByLabelText("Repeat password"), password);
    const submit = screen.getByRole("button", {
      name: "Create account and join",
    });
    await userEvent.click(submit);
    expect(await screen.findByText(/so you can.t sign in/i)).toBeVisible();
    expect(order).toEqual([]);

    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/auth/logout", () => {
        order.push("logout");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    await userEvent.click(submit);
    expect(await screen.findByText("No books here yet")).toBeVisible();
    expect(order).toEqual(["logout", "accept"]);
    expect(
      window.localStorage.getItem("legivum.pending-revocation.v1"),
    ).toBeNull();
    expect(window.localStorage.getItem("legivum.session-hint.v1")).toContain(
      "InvitedReader",
    );
  });

  it("hides invitation management after a permission denial", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries/:libraryId/members", () =>
        HttpResponse.json(
          {
            status: 403,
            code: "legivum.libraries.member_forbidden",
            traceId: "trace-test",
          },
          { status: 403 },
        ),
      ),
      http.get("/api/v1/libraries/:libraryId/invitations", () =>
        HttpResponse.json(
          {
            status: 403,
            code: "legivum.libraries.invitation_forbidden",
            traceId: "trace-test",
          },
          { status: 403 },
        ),
      ),
    );

    await renderApplication(undefined, `/libraries/${library.id}/invitations`);

    expect(
      await screen.findByRole("heading", {
        name: "Invitation management is unavailable.",
      }),
    ).toBeVisible();
    expect(
      screen.queryByRole("button", { name: "Create invitation" }),
    ).toBeNull();
  });

  it("shows a uniform unavailable state for an invalid invitation", async () => {
    let observeSetup!: () => void;
    const setupObserved = new Promise<void>((resolve) => {
      observeSetup = resolve;
    });
    window.history.replaceState(null, "", "/join#invalid");
    apiWorker.use(
      unauthenticatedMe(),
      http.get("/api/v1/setup/status", () => {
        observeSetup();
        return HttpResponse.json({ setupRequired: false });
      }),
    );

    await renderApplication(undefined, "/join");

    expect(
      await screen.findByRole("heading", {
        name: "This invitation is not available.",
      }),
    ).toBeVisible();
    expect(
      screen.queryByRole("button", { name: "Create account and join" }),
    ).toBeNull();
    await setupObserved;
  });

  it("requires sign-in when an invitation cannot create accounts", async () => {
    window.history.replaceState(null, "", `/join#${credential}`);
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(false),
      http.post("/api/v1/invitations/inspect", () =>
        HttpResponse.json({
          libraryName: library.name,
          role: "Viewer",
          expiresAt: invitation.expiresAt,
          allowsAccountCreation: false,
        }),
      ),
    );

    await renderApplication(undefined, "/join");

    expect(
      await screen.findByRole("heading", {
        name: "An existing account is required",
      }),
    ).toBeVisible();
    expect(
      screen.getByRole("heading", { name: "Already have an account?" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("heading", { name: "Create an account" }),
    ).toBeNull();
  });
});
