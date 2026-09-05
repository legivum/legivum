import {
  cleanup,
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
import { deriveLocalPartitionName } from "../../offline/dexieLocalDataStore";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  authenticatedMe,
  mockAccount,
} from "../../test/mocks/identityHandlers";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const path = `/libraries/${libraryId}/intake`;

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
  it("restores a manual draft after reload and keeps it after an API error", async () => {
    let attempts = 0;
    const idempotencyKeys: string[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/libraries/:libraryId/books", ({ request }) => {
        attempts += 1;
        idempotencyKeys.push(request.headers.get("idempotency-key") ?? "");
        return attempts === 1
          ? HttpResponse.json({}, { status: 503 })
          : HttpResponse.json({ id: crypto.randomUUID() }, { status: 201 });
      }),
    );

    await renderApplication();
    await userEvent.type(await screen.findByLabelText("Title"), "Poetics");
    await userEvent.type(
      await screen.findByLabelText("Authors (optional)"),
      "Aristotle",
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
  });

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
    await userEvent.type(
      await screen.findByLabelText("Ortak katalogda ara"),
      "Republic",
    );
    await userEvent.click(screen.getByRole("button", { name: "Ara" }));
    const sharedResult = (await screen.findByText("The Republic")).closest(
      "li",
    );
    expect(sharedResult).not.toBeNull();
    await userEvent.click(
      within(sharedResult!).getByRole("button", { name: "İncelemeye ekle" }),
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

    const draft = await screen.findByRole("article", { name: "The Republic" });
    const title = within(draft).getByDisplayValue("The Republic");
    await userEvent.clear(title);
    await userEvent.type(title, "Republic — reviewed");
    await userEvent.click(
      within(draft).getByRole("button", { name: "Add book" }),
    );
    expect(await within(draft).findByText("Added")).toBeVisible();
    expect(addBody).toMatchObject({
      title: "Republic — reviewed",
      subtitle: "A dialogue",
      publisher: "Penguin",
      publicationYear: 2003,
      pageCount: 416,
      isbn: "9780140449143",
    });

    await userEvent.clear(lookup);
    await userEvent.type(lookup, "9780140446364");
    await userEvent.click(screen.getByRole("button", { name: "Find book" }));
    expect(await screen.findByText(/provider is unavailable/i)).toBeVisible();
    expect(
      screen.getByRole("article", { name: "Republic — reviewed" }),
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
      screen.getByRole("button", { name: "Add all ready (2)" }),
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
});

async function renderApplication(language?: "en" | "tr") {
  if (language !== undefined) {
    window.localStorage.setItem("legivum.language", language);
  }
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, { initialEntries: [path] });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}
