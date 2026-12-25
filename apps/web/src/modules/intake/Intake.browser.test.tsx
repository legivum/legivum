import {
  act,
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, MemoryRouter, RouterProvider } from "react-router";
import { StrictMode, type ComponentProps } from "react";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import {
  LocalStorePausedError,
  type IntakeDraftV1,
  type LocalDataStore,
} from "../../offline";
import { deriveLocalPartitionName } from "../../offline/dexieLocalDataStore";
import {
  OfflineDataContext,
  type OfflineDataContextValue,
} from "../../offline/offlineDataContext";
import { createLegivumApiClient } from "../../shared/api/apiClient";
import { createAppI18n } from "../../shared/i18n/i18n";
import { canvasToJpeg } from "../../shared/platform/canvasJpeg";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  authenticatedMe,
  mockAccount,
} from "../../test/mocks/identityHandlers";
import { IsbnDraftForm } from "./components/IsbnDraftForm";
import { ScopedAuthenticatedBookIntake } from "./routes/BookIntakeRoute";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const secondLibraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de8";
const path = `/libraries/${libraryId}/intake`;

beforeEach(() => {
  apiWorker.use(
    http.get("/api/v1/search/metadata-suggestions", () =>
      HttpResponse.json({ items: [] }),
    ),
  );
});

afterEach(async () => {
  cleanup();
  const databaseName = await deriveLocalPartitionName({
    accountId: mockAccount.accountId,
    instanceOrigin: window.location.origin,
  });
  await new Promise<void>((resolve, reject) => {
    const request = indexedDB.deleteDatabase(databaseName);
    request.onsuccess = () => {
      resolve();
    };
    request.onerror = () => {
      reject(request.error ?? new Error("Could not delete intake test data."));
    };
  });
  window.localStorage.clear();
});

describe("book intake", () => {
  it("suggests contributors already present in accessible libraries", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/search/metadata-suggestions", ({ request }) => {
        const { searchParams } = new URL(request.url);
        return HttpResponse.json({
          items:
            searchParams.get("kind") === "authors" &&
            searchParams.get("query") === "Imm"
              ? ["Immanuel Kant"]
              : [],
        });
      }),
    );

    await renderApplication();
    await chooseMethod("Type it");
    const authors = await screen.findByLabelText("Authors (optional)", {
      selector: "input",
    });
    await waitFor(() => {
      expect(authors).toBeEnabled();
    });
    await userEvent.type(authors, "Imm");
    await userEvent.click(
      await screen.findByRole("button", { name: "Immanuel Kant" }),
    );

    expect(authors).toHaveValue("Immanuel Kant");
  });

  it("suggests existing publishers in quick manual entry", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/search/metadata-suggestions", ({ request }) => {
        const { searchParams } = new URL(request.url);
        return HttpResponse.json({
          items:
            searchParams.get("kind") === "publishers" &&
            searchParams.get("query") === "Pen"
              ? ["Penguin Books"]
              : [],
        });
      }),
    );

    await renderApplication();
    await chooseMethod("Type it");
    const publisher = await screen.findByLabelText("Publisher (optional)", {
      selector: "input",
    });
    await waitFor(() => {
      expect(publisher).toBeEnabled();
    });
    await userEvent.type(publisher, "Pen");
    await userEvent.click(
      await screen.findByRole("button", { name: "Penguin Books" }),
    );
    expect(publisher).toHaveValue("Penguin Books");
    await userEvent.type(screen.getByLabelText("Title"), "A test book");
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );
    const draft = await screen.findByRole("article", { name: "A test book" });
    expect(within(draft).getByLabelText("Publisher (optional)")).toHaveValue(
      "Penguin Books",
    );
  });

  it("restores a manual draft after reload and keeps it after an API error", async () => {
    let attempts = 0;
    const idempotencyKeys: string[] = [];
    let addBody: Record<string, unknown> | undefined;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        attempts += 1;
        idempotencyKeys.push(request.headers.get("idempotency-key") ?? "");
        addBody = (await request.json()) as Record<string, unknown>;
        return attempts === 1
          ? HttpResponse.json({}, { status: 503 })
          : HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );

    await renderApplication();
    await chooseMethod("Type it");
    await userEvent.type(await screen.findByLabelText("Title"), "Poetics");
    await userEvent.type(
      await screen.findByLabelText("Authors (optional)"),
      "Aristotle",
    );
    await userEvent.type(
      screen.getByLabelText("Edition number (optional)"),
      "2",
    );
    await userEvent.type(
      screen.getByLabelText("Edition statement (optional)"),
      "Revised second edition",
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );
    expect(
      await screen.findByRole("article", { name: "Poetics" }),
    ).toBeVisible();

    cleanup();
    await renderApplication();
    const restored = await screen.findByRole("article", { name: "Poetics" });
    expect(
      within(restored).getByLabelText("Edition number (optional)"),
    ).toHaveValue("2");
    expect(
      within(restored).getByLabelText("Edition statement (optional)"),
    ).toHaveValue("Revised second edition");
    await userEvent.click(
      within(restored).getByRole("button", { name: "Add book" }),
    );
    expect(await within(restored).findByText(/draft is safe/i)).toBeVisible();
    expect(within(restored).getByDisplayValue("Poetics")).toBeVisible();

    await userEvent.click(
      within(restored).getByRole("button", { name: "Add book" }),
    );
    expect(await within(restored).findByText("Added")).toBeVisible();
    expect(
      within(restored).queryByRole("button", { name: "Add book" }),
    ).not.toBeInTheDocument();
    expect(idempotencyKeys).toHaveLength(2);
    expect(idempotencyKeys[0]).toBe(idempotencyKeys[1]);
    expect(addBody).toMatchObject({
      editionNumber: 2,
      editionStatement: "Revised second edition",
    });
  });

  it("gives photos to the book they were taken for, not to the next one typed", async () => {
    const photographed: string[] = [];
    let added = 0;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/libraries/:libraryId/books", () => {
        added += 1;
        return HttpResponse.json(
          {
            id: crypto.randomUUID(),
            catalogEntryId: `01989d56-e1db-7d8f-8f38-4f4b5ec04d0${String(added)}`,
          },
          { status: 201 },
        );
      }),
      http.get(
        "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover",
        () => HttpResponse.json({ revision: 0, present: false, canEdit: true }),
      ),
      http.put(
        "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover/spine",
        ({ params }) => {
          photographed.push(String(params.entryId));
          return HttpResponse.json({ revision: 1, present: false });
        },
      ),
    );
    const canvas = document.createElement("canvas");
    canvas.width = 300;
    canvas.height = 400;
    canvas.getContext("2d")?.fillRect(130, 20, 40, 360);
    const photo = await new Promise<Blob | null>((resolve) => {
      canvas.toBlob(resolve, "image/png");
    });
    if (photo === null) throw new Error("No photo.");

    await renderApplication();
    await userEvent.click(
      await screen.findByRole("button", { name: "Photograph the spine" }),
    );
    const dialog = screen.getByRole("dialog");
    await userEvent.upload(
      within(dialog).getByLabelText("Choose a photo"),
      new File([photo], "spine.png", { type: "image/png" }),
    );
    // Opening the first photo can take seconds on slow CI.
    const patient = { timeout: 10_000 };
    await userEvent.click(
      await within(dialog).findByRole(
        "button",
        { name: "Use this photo" },
        patient,
      ),
    );
    await userEvent.click(
      await screen.findByRole("button", { name: /It isn't listed/u }, patient),
    );
    for (const title of ["Poetics", "Rhetoric"]) {
      if (title === "Rhetoric") await chooseMethod("Type it");
      const form = within(await screen.findByRole("tabpanel"));
      await userEvent.type(form.getByLabelText("Title"), title);
      await userEvent.click(
        form.getByRole("button", { name: "Add to review" }),
      );
      const draft = await screen.findByRole("article", { name: title });
      await userEvent.click(
        within(draft).getByRole("button", { name: "Add book" }),
      );
      expect(await within(draft).findByText("Added")).toBeVisible();
      if (title === "Poetics")
        await waitFor(() => {
          expect(photographed).toHaveLength(1);
        }, patient);
    }
    expect(photographed).toEqual(["01989d56-e1db-7d8f-8f38-4f4b5ec04d01"]);
  });

  it.each([200, 403])(
    "photographs a book in the review queue and stores it when added (%i)",
    async (status) => {
      const covers: string[] = [];
      apiWorker.use(
        authenticatedMe(),
        http.get("/api/v1/search/metadata-suggestions", () =>
          HttpResponse.json({ items: ["Plato"] }),
        ),
        http.get("/api/v1/intake/isbn/:isbn", () =>
          HttpResponse.json({
            status: "Found",
            candidate: isbnCandidate("9780140449143", "The Republic"),
          }),
        ),
        http.post("/api/v1/libraries/:libraryId/books", () =>
          HttpResponse.json(
            {
              id: crypto.randomUUID(),
              catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04d01",
            },
            { status: 201 },
          ),
        ),
        http.get(
          "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover",
          () =>
            HttpResponse.json({ revision: 0, present: false, canEdit: true }),
        ),
        http.put(
          "/api/v1/libraries/:libraryId/catalog-entries/:entryId/cover",
          ({ params }) => {
            covers.push(String(params.entryId));
            return HttpResponse.json(
              { revision: 1, present: true },
              { status },
            );
          },
        ),
      );
      await renderApplication();
      await chooseMethod("Barcode or ISBN");
      await userEvent.type(
        await screen.findByLabelText("ISBN", { selector: "input" }),
        "9780140449143",
      );
      await userEvent.click(screen.getByRole("button", { name: "Find book" }));
      await userEvent.click(
        within(
          await screen.findByRole("article", { name: "The Republic" }),
        ).getByRole("button", { name: "Add to review" }),
      );
      const queue = within(
        screen.getByRole("region", { name: "Review queue" }),
      );
      const draft = within(
        await queue.findByRole("article", { name: "The Republic" }),
      );
      await userEvent.click(
        await draft.findByRole("button", { name: "Photograph the cover" }),
      );
      const canvas = document.createElement("canvas");
      canvas.width = 300;
      canvas.height = 400;
      canvas.getContext("2d")?.fillRect(40, 20, 220, 360);
      const dialog = within(screen.getByRole("dialog"));
      await userEvent.upload(
        dialog.getByLabelText("Choose a photo"),
        new File([canvasToJpeg(canvas, 0.9)], "c.jpg", { type: "image/jpeg" }),
      );
      const patient = { timeout: 10_000 };
      await userEvent.click(
        await dialog.findByRole("button", { name: "Use this photo" }, patient),
      );
      expect(
        await draft.findByRole("img", { name: "Your photo of the cover" }),
      ).toBeVisible();
      expect(covers).toHaveLength(0);
      // The author came from the catalogue; nobody is typing a name.
      expect(draft.getByLabelText("Authors (optional)")).toHaveValue("Plato");
      expect(draft.queryByRole("button", { name: "Plato" })).toBeNull();

      await userEvent.click(draft.getByRole("button", { name: "Add book" }));
      expect(await draft.findByText("Added")).toBeVisible();
      await waitFor(() => {
        expect(covers).toEqual(["01989d56-e1db-7d8f-8f38-4f4b5ec04d01"]);
      }, patient);
      if (status === 200)
        expect(draft.queryByText(/could not be saved/u)).toBeNull();
      else
        expect(
          await draft.findByText(/photo could not be saved/u),
        ).toBeVisible();
    },
  );

  it("queues a shared catalog result for review before reusing it", async () => {
    let reuseBody: unknown;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/catalog/editions", () =>
        HttpResponse.json({
          items: [
            {
              sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa",
              workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb",
              title: "The Republic",
              subtitle: null,
              isbn: "9780140455113",
              format: "Print",
              authors: ["Plato"],
              translators: [],
            },
          ],
        }),
      ),
      http.post(
        "/api/v1/libraries/:libraryId/books/from-shared",
        async ({ request }) => {
          reuseBody = await request.json();
          return HttpResponse.json(
            { id: crypto.randomUUID() },
            { status: 201 },
          );
        },
      ),
    );

    await renderApplication("tr");
    await chooseMethod("Katalog");
    await userEvent.type(
      await screen.findByLabelText("Ortak katalogda ara"),
      "Republic",
    );
    await userEvent.click(screen.getByRole("button", { name: "Ara" }));
    const sharedResult = (await screen.findByText("The Republic")).closest(
      "li",
    );
    expect(sharedResult).not.toBeNull();
    if (sharedResult === null)
      throw new Error("Shared result was not rendered.");
    await userEvent.click(
      within(sharedResult).getByRole("button", { name: "İncelemeye ekle" }),
    );
    const draft = await screen.findByRole("article", { name: "The Republic" });
    await userEvent.click(
      within(draft).getByRole("button", { name: "Kitabı ekle" }),
    );
    expect(await within(draft).findByText("Eklendi")).toBeVisible();
    expect(reuseBody).toEqual({
      sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa",
      copyMedium: "Physical",
      hideFromPublic: false,
      locationId: null,
      binding: null,
      condition: null,
      acquiredOn: null,
      acquisitionSource: null,
      note: null,
    });
  });

  it("reviews an ISBN suggestion, preserves edition metadata, and handles invalid or unavailable lookup", async () => {
    let addBody: Record<string, unknown> | undefined;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/intake/isbn/:isbn", ({ params }) =>
        params.isbn === "9780140449143"
          ? HttpResponse.json({
              status: "Found",
              candidate: {
                isbn: "9780140449143",
                title: "The Republic",
                subtitle: "A dialogue",
                titleLanguage: "eng",
                editionLanguage: "eng",
                publisher: "Penguin",
                publicationYear: 2003,
                pageCount: 416,
                authors: ["Plato"],
                translators: [],
                format: "Print",
                sharedEditionId: null,
                provider: "OpenLibrary",
                sources: [
                  {
                    field: "title",
                    provider: "OpenLibrary",
                    sourceUrl: "https://openlibrary.org/isbn/9780140449143",
                  },
                ],
              },
            })
          : HttpResponse.json({ status: "Unavailable", candidate: null }),
      ),
      http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        addBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );

    await renderApplication();
    await chooseMethod("Barcode or ISBN");
    const lookup = await screen.findByLabelText("ISBN", { selector: "input" });
    await userEvent.type(lookup, "invalid");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("valid ISBN");

    await userEvent.clear(lookup);
    await userEvent.type(lookup, "9780140449143");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    const suggestion = await screen.findByRole("article", {
      name: "The Republic",
    });
    expect(
      within(suggestion).getByText("Penguin", { exact: false }),
    ).toBeVisible();
    await userEvent.click(
      within(suggestion).getByRole("button", { name: "Add to review" }),
    );

    const title = await screen.findByDisplayValue("The Republic");
    const draft = title.closest("article");
    expect(draft).not.toBeNull();
    if (draft === null) throw new Error("ISBN draft was not rendered.");
    await userEvent.clear(title);
    await userEvent.type(title, "Republic — reviewed");
    await userEvent.type(
      within(draft).getByLabelText("Edition number (optional)"),
      "3",
    );
    await userEvent.type(
      within(draft).getByLabelText("Edition statement (optional)"),
      "Third printing",
    );
    await userEvent.click(
      within(draft).getByRole("button", { name: "Add book" }),
    );
    expect(await within(draft).findByText("Added")).toBeVisible();
    expect(addBody).toMatchObject({
      title: "Republic — reviewed",
      subtitle: "A dialogue",
      publisher: "Penguin",
      publicationYear: 2003,
      editionNumber: 3,
      editionStatement: "Third printing",
      pageCount: 416,
      isbn: "9780140449143",
    });

    await userEvent.clear(lookup);
    await userEvent.type(lookup, "9780140446364");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    expect(await screen.findByText(/provider is unavailable/i)).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Continue with this ISBN" }),
    );
    const manualForm = await screen.findByRole("form", {
      name: "Book details",
    });
    expect(within(manualForm).getByLabelText(/^ISBN/)).toHaveValue(
      "9780140446364",
    );
    expect(within(manualForm).getByLabelText("Title")).toHaveFocus();
    expect(
      screen.getByRole("article", { name: "Republic — reviewed" }),
    ).toBeVisible();
  });

  it("leads from an unknown ISBN to the cover search", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/intake/isbn/:isbn", () =>
        HttpResponse.json({ status: "NotFound", candidate: null }),
      ),
    );

    await renderApplication();
    await chooseMethod("Barcode or ISBN");
    const lookup = await screen.findByLabelText("ISBN", { selector: "input" });
    await userEvent.type(lookup, "9786253841423");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    expect(await screen.findByText(/No edition was found/i)).toBeVisible();

    await userEvent.click(
      screen.getByRole("button", { name: "Photograph the cover" }),
    );
    const camera = screen.getByRole("dialog", { name: "Photograph the cover" });
    await userEvent.click(
      within(camera).getByRole("button", { name: "Close" }),
    );
    expect(screen.getByRole("tab", { name: "Photo or name" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    // Typing the details instead keeps the number too.
    expect(screen.getByText(/ISBN 9786253841423 will be saved/u)).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: /It isn't listed/u }),
    );
    expect(
      screen.getByLabelText(/^ISBN/u, {
        selector: "#intake-panel-find input",
      }),
    ).toHaveValue("9786253841423");
  });

  it("frees the barcode camera before the cover is photographed", async () => {
    const looked = vi.fn();
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", () => {
        looked();
        return HttpResponse.json({ status: "NotFound", candidate: null });
      }),
    );
    const stop = vi.fn();
    const onCoverEntry = vi.fn();
    let detect: (isbn: string) => void = () => undefined;
    await renderScopedIsbnForm(
      libraryId,
      () => Promise.resolve(true),
      () => ({
        start: ({ onDetected }) => {
          detect = onDetected;
          return Promise.resolve({
            kind: "started",
            previewMode: "native",
            stop,
          });
        },
      }),
      onCoverEntry,
    );
    await userEvent.click(screen.getByRole("button", { name: "Scan barcode" }));
    await screen.findByText(/Point the camera|barcode/iu, {
      selector: "[role=status]",
    });
    act(() => {
      detect("9786050212419");
    });
    // On a phone the scanner covers the page, so it offers the way on itself.
    const [offered] = await screen.findAllByRole("button", {
      name: "Photograph the cover",
    });
    if (offered === undefined) throw new Error("No way on is offered.");
    // Still in view: looking it up again would take the button away.
    act(() => {
      detect("9786050212419");
    });
    expect(offered).toBeVisible();
    expect(looked).toHaveBeenCalledTimes(1);
    await userEvent.click(offered);
    expect(onCoverEntry).toHaveBeenCalledWith("9786050212419");
    expect(stop).toHaveBeenCalled();
    expect(screen.getByRole("button", { name: "Scan barcode" })).toBeVisible();
  });

  it("offers other ways on a network error without calling it not found", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/intake/isbn/:isbn", () => HttpResponse.error()),
    );

    await renderApplication();
    await chooseMethod("Barcode or ISBN");
    const lookup = await screen.findByLabelText("ISBN", { selector: "input" });
    await userEvent.type(lookup, "9786253841423");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));

    expect(await screen.findByText(/could not connect/i)).toBeVisible();
    expect(screen.queryByText(/No edition was found/i)).toBeNull();
    expect(
      screen.getByRole("button", { name: "Photograph the cover" }),
    ).toBeVisible();
    expect(
      screen.getByRole("button", { name: "Continue with this ISBN" }),
    ).toBeVisible();
  });

  it("keeps typed ISBN entry available when camera scanning is unsupported", async () => {
    apiWorker.use(authenticatedMe());
    const descriptor = Object.getOwnPropertyDescriptor(
      navigator,
      "mediaDevices",
    );
    Object.defineProperty(navigator, "mediaDevices", {
      configurable: true,
      value: undefined,
    });
    try {
      await renderApplication();
      await chooseMethod("Barcode or ISBN");
      await userEvent.click(
        await screen.findByRole("button", { name: "Scan barcode" }),
      );
      expect(
        await screen.findByText(/camera scanning is unavailable here/i),
      ).toBeVisible();
      expect(
        screen.getByLabelText("ISBN", { selector: "input" }),
      ).toBeVisible();
    } finally {
      if (descriptor === undefined) {
        Reflect.deleteProperty(navigator, "mediaDevices");
      } else {
        Object.defineProperty(navigator, "mediaDevices", descriptor);
      }
    }
  });

  it("adds every ready draft sequentially and keeps a failed draft for retry", async () => {
    let attempt = 0;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/libraries/:libraryId/books", () => {
        attempt += 1;
        return attempt === 1
          ? HttpResponse.json({}, { status: 503 })
          : HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );
    await renderApplication();
    await chooseMethod("Type it");
    const title = await screen.findByLabelText("Title");
    await userEvent.type(title, "First batch book");
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );
    await userEvent.type(title, "Second batch book");
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );

    await userEvent.click(
      await screen.findByRole("button", { name: "Add all ready (2)" }),
    );

    expect(await screen.findByText("Added: 1 · Failed: 1")).toBeVisible();
    const first = screen.getByRole("article", { name: "First batch book" });
    const second = screen.getByRole("article", { name: "Second batch book" });
    expect(within(first).getByText("Ready")).toBeVisible();
    expect(within(second).getByText("Added")).toBeVisible();
  });

  it("blocks batch submission until edited review fields are saved", async () => {
    let requestBody: Record<string, unknown> | undefined;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        requestBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );
    await renderApplication();
    await chooseMethod("Type it");
    await userEvent.type(await screen.findByLabelText("Title"), "Old title");
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );

    const draft = await screen.findByRole("article", { name: "Old title" });
    const title = within(draft).getByDisplayValue("Old title");
    await userEvent.clear(title);
    await userEvent.type(title, "Saved title");
    const addAll = screen.getByRole("button", { name: "Add all ready (1)" });
    expect(addAll).toBeDisabled();
    expect(screen.getByText(/save edited drafts/i)).toBeVisible();

    await userEvent.click(
      within(draft).getByRole("button", { name: "Save draft" }),
    );
    await waitFor(() => {
      expect(addAll).toBeEnabled();
    });
    await userEvent.click(addAll);

    expect(await screen.findByText("Added: 1 · Failed: 0")).toBeVisible();
    expect(requestBody).toMatchObject({ title: "Saved title" });
  });

  it("applies compatible session defaults to each new draft", async () => {
    let requestBody: Record<string, unknown> | undefined;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
        requestBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );
    await renderApplication();
    await userEvent.selectOptions(
      await screen.findByLabelText("Default medium"),
      "Digital",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Default visibility"),
      "Private",
    );
    await chooseMethod("Type it");
    await userEvent.selectOptions(screen.getByLabelText("Format"), "Audiobook");
    await userEvent.type(screen.getByLabelText("Title"), "Listening copy");
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );

    const draft = await screen.findByRole("article", {
      name: "Listening copy",
    });
    expect(within(draft).getByLabelText("Medium")).toHaveValue("Digital");
    expect(
      within(draft).getByLabelText("Hide this copy from public views"),
    ).toBeChecked();
    await userEvent.click(
      within(draft).getByRole("button", { name: "Add book" }),
    );

    expect(await within(draft).findByText("Added")).toBeVisible();
    expect(requestBody).toMatchObject({
      title: "Listening copy",
      format: "Audiobook",
      copyMedium: "Digital",
      hideFromPublic: true,
    });
  });

  it("requires an explicit extra copy and clears duplicate state after removal", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/intake/isbn/:isbn", () =>
        HttpResponse.json({
          status: "Found",
          candidate: {
            isbn: "9780140449143",
            title: "The Republic",
            subtitle: null,
            titleLanguage: "eng",
            editionLanguage: "eng",
            publisher: "Penguin",
            publicationYear: 2003,
            pageCount: 416,
            authors: ["Plato"],
            translators: [],
            format: "Print",
            sharedEditionId: null,
            provider: "OpenLibrary",
            sources: [],
          },
        }),
      ),
    );
    await renderApplication();
    await chooseMethod("Barcode or ISBN");
    const lookup = await screen.findByLabelText("ISBN", { selector: "input" });
    await userEvent.type(lookup, "9780140449143");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    await userEvent.click(
      within(
        await screen.findByRole("article", { name: "The Republic" }),
      ).getByRole("button", { name: "Add to review" }),
    );

    await userEvent.type(lookup, "9780140449143");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    expect(await screen.findByText(/^Duplicate —/u)).toBeVisible();
    expect(
      screen.getByRole("button", { name: "Add another copy" }),
    ).toBeVisible();

    await userEvent.click(screen.getByRole("button", { name: "Remove" }));
    await waitFor(() => {
      expect(
        screen.getAllByRole("article", { name: "The Republic" }),
      ).toHaveLength(1);
    });
    const remainingSuggestion = screen.getByRole("article", {
      name: "The Republic",
    });
    expect(
      within(remainingSuggestion).getByRole("button", {
        name: "Add to review",
      }),
    ).toBeVisible();
  });

  it("clears draft, dirty, and session-default state before a new library finishes loading", async () => {
    const secondLibraryLoad = deferred<readonly IntakeDraftV1[]>();
    const batchStarted = deferred<unknown>();
    const batchRelease = deferred<unknown>();
    const firstDraft = intakeDraft(libraryId, "Library A book");
    const secondDraft = intakeDraft(secondLibraryId, "Library B book");
    let firstLibraryDrafts: readonly IntakeDraftV1[] = [firstDraft];
    apiWorker.use(
      http.post("/api/v1/libraries/:libraryId/books", async () => {
        batchStarted.resolve(undefined);
        await batchRelease.promise;
        return HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );
    const store = intakeStore({
      listIntakeDrafts: (scope) =>
        scope === libraryId
          ? Promise.resolve(firstLibraryDrafts)
          : secondLibraryLoad.promise,
      putIntakeDraft: (draft) => {
        firstLibraryDrafts = [draft];
        return Promise.resolve();
      },
    });
    const view = await renderScopedIntake(store, libraryId);

    const firstCard = await screen.findByRole("article", {
      name: "Library A book",
    });
    await userEvent.type(
      within(firstCard).getByDisplayValue("Library A book"),
      " edited",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Default medium"),
      "Digital",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Default visibility"),
      "Private",
    );
    expect(screen.getByText(/save edited drafts/i)).toBeVisible();
    await userEvent.click(
      within(firstCard).getByRole("button", { name: "Save draft" }),
    );
    await waitFor(() => {
      expect(screen.queryByText(/save edited drafts/i)).not.toBeInTheDocument();
    });
    await userEvent.click(
      screen.getByRole("button", { name: "Add all ready (1)" }),
    );
    await batchStarted.promise;
    expect(screen.getByText("Adding ready books…")).toBeVisible();

    view.rerender(secondLibraryId);

    expect(
      screen.queryByRole("article", { name: "Library A book" }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText(/save edited drafts/i)).not.toBeInTheDocument();
    expect(screen.getByLabelText("Default medium")).toHaveValue("Physical");
    expect(screen.getByLabelText("Default visibility")).toHaveValue("Public");
    expect(screen.getByText("Opening intake queue…")).toBeVisible();

    batchRelease.resolve(undefined);
    secondLibraryLoad.resolve([secondDraft]);
    expect(
      await screen.findByRole("article", { name: "Library B book" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("article", { name: "Library A book" }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText(/Added:/u)).not.toBeInTheDocument();
  });

  it.each(["false", "throw"])(
    "preserves a found camera book when local save returns %s",
    async (failure) => {
      const isbn = "9780140449143";
      let detect: ((value: string) => void) | undefined;
      apiWorker.use(
        http.get("/api/v1/intake/isbn/:isbn", () =>
          HttpResponse.json({
            status: "Found",
            candidate: isbnCandidate(isbn, "Found camera book"),
          }),
        ),
      );
      const onSave = vi.fn<(draft: IntakeDraftV1) => Promise<boolean>>();
      if (failure === "throw")
        onSave.mockRejectedValueOnce(new Error("Storage unavailable"));
      else onSave.mockResolvedValueOnce(false);
      onSave.mockResolvedValue(true);
      await renderScopedIsbnForm(libraryId, onSave, () => ({
        start: ({ onDetected }: { onDetected: (value: string) => void }) => {
          detect = onDetected;
          return Promise.resolve({ kind: "started" as const, stop: vi.fn() });
        },
      }));
      await userEvent.click(
        screen.getByRole("button", { name: "Scan barcode" }),
      );
      await waitFor(() => {
        expect(detect).toBeDefined();
      });
      act(() => detect?.(isbn));
      expect(
        await screen.findByText(
          /could not save the book to your review queue/i,
        ),
      ).toBeVisible();
      expect(screen.queryByText(/lookup could not connect/i)).toBeNull();
      await userEvent.click(
        screen.getByRole("button", { name: "Close camera" }),
      );
      expect(screen.getByText("Found camera book")).toBeVisible();
      await userEvent.click(
        screen.getByRole("button", { name: "Add to review" }),
      );
      await waitFor(() => {
        expect(onSave).toHaveBeenCalledTimes(2);
      });
      await waitFor(() => {
        expect(screen.queryByText(/could not save the book/i)).toBeNull();
      });
    },
  );

  it("drops a late camera lookup when library scope changes", async () => {
    const isbn = "9780140449143";
    const lookupStarted = deferred<unknown>();
    const lookupRelease = deferred<unknown>();
    let detect: ((value: string) => void) | undefined;
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", async () => {
        lookupStarted.resolve(undefined);
        await lookupRelease.promise;
        return HttpResponse.json({
          status: "Found",
          candidate: isbnCandidate(isbn, "Late camera book"),
        });
      }),
    );
    const onSave = vi.fn(() => Promise.resolve(true));
    const createCameraScanner = () => ({
      start: ({ onDetected }: { onDetected: (value: string) => void }) => {
        detect = onDetected;
        return Promise.resolve({ kind: "started" as const, stop: vi.fn() });
      },
    });
    const view = await renderScopedIsbnForm(
      libraryId,
      onSave,
      createCameraScanner,
    );
    await userEvent.click(screen.getByRole("button", { name: "Scan barcode" }));
    await waitFor(() => {
      expect(detect).toBeDefined();
    });
    act(() => {
      detect?.(isbn);
    });
    await lookupStarted.promise;

    view.rerender(secondLibraryId);
    lookupRelease.resolve(undefined);
    await waitFor(() => {
      expect(onSave).not.toHaveBeenCalled();
    });
    expect(screen.queryByText("Late camera book")).not.toBeInTheDocument();
  });
});

describe("book intake without a confirmed session", () => {
  it("keeps drafts editable but adds nothing to the server", async () => {
    const saved: IntakeDraftV1[] = [];
    const store = intakeStore({
      listIntakeDrafts: () =>
        Promise.resolve([intakeDraft(libraryId, "Offline draft")]),
      putIntakeDraft: (draft) => {
        saved.push(draft);
        return Promise.resolve();
      },
    });
    await renderScopedIntake(store, libraryId, { serverMutations: "blocked" });

    const card = await screen.findByRole("article", { name: "Offline draft" });
    expect(
      screen.getByRole("button", { name: "Add all ready (1)" }),
    ).toBeDisabled();
    await userEvent.type(
      within(card).getByDisplayValue("Offline draft"),
      " edited",
    );
    await userEvent.click(
      within(card).getByRole("button", { name: "Save draft" }),
    );
    await waitFor(() => {
      expect(saved).toHaveLength(1);
    });
  });

  it("does not report a paused store as broken", async () => {
    const store = intakeStore({
      listIntakeDrafts: () =>
        Promise.resolve([intakeDraft(libraryId, "Paused draft")]),
      putIntakeDraft: () => Promise.reject(new LocalStorePausedError()),
    });
    await renderScopedIntake(store, libraryId);
    const card = await screen.findByRole("article", { name: "Paused draft" });
    await userEvent.type(
      within(card).getByDisplayValue("Paused draft"),
      " edited",
    );
    await userEvent.click(
      within(card).getByRole("button", { name: "Save draft" }),
    );
    expect(await screen.findByText(/save edited drafts/i)).toBeVisible();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("offers no drafts after local data was deleted", async () => {
    await renderScopedIntake(null, libraryId, {
      status: "erased",
      erasure: "complete",
    });
    await chooseMethod("Type it");
    expect(screen.queryByText("Opening intake queue…")).not.toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Add all ready (0)" }),
    ).toBeDisabled();
    expect(
      await screen.findByRole("button", { name: "Add to review" }),
    ).toBeDisabled();
  });
});

// Each way of adding a book has its own tab on the intake screen.
async function chooseMethod(name: string) {
  await userEvent.click(await screen.findByRole("tab", { name }));
}

async function renderApplication(language?: "en" | "tr") {
  if (language !== undefined) {
    window.localStorage.setItem("legivum.language", language);
  }
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, { initialEntries: [path] });
  render(
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <RouterProvider router={router} />
      </I18nextProvider>
    </StrictMode>,
  );
}

async function renderScopedIntake(
  store: LocalDataStore | null,
  initialLibrary: string,
  offlineData: Partial<OfflineDataContextValue> = {},
) {
  const i18n = await createAppI18n({ storage: window.localStorage });
  const client = createLegivumApiClient({ baseUrl: window.location.origin });
  const content = (scope: string) => (
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <MemoryRouter>
          <OfflineDataContext
            value={{ status: "ready", store, ...offlineData }}
          >
            <ScopedAuthenticatedBookIntake client={client} libraryId={scope} />
          </OfflineDataContext>
        </MemoryRouter>
      </I18nextProvider>
    </StrictMode>
  );
  const view = render(content(initialLibrary));
  return {
    rerender(scope: string) {
      view.rerender(content(scope));
    },
  };
}

async function renderScopedIsbnForm(
  initialLibrary: string,
  onSave: (draft: IntakeDraftV1) => Promise<boolean>,
  createCameraScanner: NonNullable<
    ComponentProps<typeof IsbnDraftForm>["createCameraScanner"]
  >,
  onCoverEntry?: (isbn: string) => void,
) {
  const i18n = await createAppI18n({ storage: window.localStorage });
  const client = createLegivumApiClient({ baseUrl: window.location.origin });
  const content = (scope: string) => (
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <IsbnDraftForm
          client={client}
          createCameraScanner={createCameraScanner}
          disabled={false}
          drafts={[]}
          libraryId={scope}
          onSave={onSave}
          {...(onCoverEntry === undefined ? {} : { onCoverEntry })}
        />
      </I18nextProvider>
    </StrictMode>
  );
  const view = render(content(initialLibrary));
  return {
    rerender(scope: string) {
      view.rerender(content(scope));
    },
  };
}

function intakeStore(
  overrides: Partial<
    Pick<LocalDataStore, "listIntakeDrafts" | "putIntakeDraft">
  > = {},
): LocalDataStore {
  return {
    listIntakeDrafts: () => Promise.resolve([]),
    putIntakeDraft: () => Promise.resolve(),
    removeIntakeDraft: () => Promise.resolve(true),
    ...overrides,
  } as unknown as LocalDataStore;
}

function intakeDraft(scope: string, title: string): IntakeDraftV1 {
  const now = Date.now();
  return {
    id: crypto.randomUUID(),
    version: 1,
    libraryId: scope,
    idempotencyKey: crypto.randomUUID(),
    source: "Manual",
    status: "Ready",
    failureKind: null,
    createdAt: now,
    updatedAt: now,
    book: {
      title,
      authors: [],
      isbn: null,
      format: "Print",
      copyMedium: "Physical",
      hideFromPublic: false,
      locationId: null,
    },
  };
}

function isbnCandidate(isbn: string, title: string) {
  return {
    isbn,
    title,
    subtitle: null,
    titleLanguage: "eng",
    editionLanguage: "eng",
    publisher: "Penguin",
    publicationYear: 2003,
    pageCount: 416,
    authors: ["Plato"],
    translators: [],
    format: "Print",
    sharedEditionId: null,
    provider: "OpenLibrary",
    sources: [],
  } as const;
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((complete) => {
    resolve = complete;
  });
  return { promise, resolve };
}
