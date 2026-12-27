import { createRef } from "react";
import {
  act,
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import type { IntakeDraftV1 } from "../../../offline";
import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { apiWorker } from "../../../test/mocks/apiWorker";
import { defaultIntakeSessionDefaults } from "../candidateToDraft";
import type { BookPhotos } from "./addFoundBook";
import type { BookCandidate } from "./bookSearchApi";
import { FindBookForm, type FindBookHandle } from "./FindBookForm";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const catalogEntryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04df2";
const simyaci: BookCandidate = {
  isbn: "9789750726439",
  title: "Simyacı",
  subtitle: "roman",
  editionLanguage: "tur",
  publisher: "Can Yayınları",
  publicationPlace: "İstanbul",
  publicationYear: 2021,
  pageCount: 188,
  editionNumber: 155,
  editionStatement: "155. baskı",
  authors: ["Paulo Coelho"],
  translators: ["Özdemir İnce"],
  format: "Print",
  sharedEditionId: null,
  provider: "City Library",
  sourceUrl: null,
};

function pretendCamera() {
  const canvas = document.createElement("canvas");
  canvas.width = 600;
  canvas.height = 800;
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.fillStyle = "#0a6";
  context.fillRect(0, 0, 600, 800);
  const stream = canvas.captureStream(10);
  vi.spyOn(navigator.mediaDevices, "getUserMedia").mockResolvedValue(stream);
  return stream;
}

function serveSearch(
  body: Readonly<{ status: string; candidates: readonly BookCandidate[] }>,
) {
  const texts: (string | null)[] = [];
  apiWorker.use(
    http.get("/api/v1/intake/books", ({ request }) => {
      texts.push(new URL(request.url).searchParams.get("text"));
      return HttpResponse.json(body);
    }),
  );
  return texts;
}

function serveAdding(coverStatuses: number[] = [200]) {
  const seen = {
    books: [] as unknown[],
    covers: [] as Blob[],
    spines: [] as Blob[],
  };
  apiWorker.use(
    http.post("/api/v1/libraries/:libraryId/books", async ({ request }) => {
      seen.books.push(await request.clone().json());
      return HttpResponse.json(
        {
          id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
          libraryId,
          catalogEntryId,
          format: "Print",
          medium: "Physical",
          state: "Active",
          hideFromPublic: false,
          createdAt: "2026-12-23T00:00:00Z",
        },
        { status: 201 },
      );
    }),
    http.get(
      "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId/cover",
      () =>
        HttpResponse.json({
          revision: 0,
          present: false,
          canEdit: true,
          design: null,
        }),
    ),
    http.put(
      "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId/cover",
      async ({ request, params }) => {
        expect(params.catalogEntryId).toBe(catalogEntryId);
        const status = coverStatuses.shift() ?? 200;
        if (status !== 200) return new HttpResponse(null, { status });
        seen.covers.push(await request.clone().blob());
        return HttpResponse.json({ revision: 1, present: true });
      },
    ),
    http.put(
      "/api/v1/libraries/:libraryId/catalog-entries/:catalogEntryId/cover/spine",
      async ({ request }) => {
        seen.spines.push(await request.clone().blob());
        return HttpResponse.json({
          revision: 2,
          present: true,
          spinePresent: true,
        });
      },
    ),
  );
  return seen;
}

async function renderForm(
  words: string | Error = "SİMYACI PAULO COELHO",
  page = "",
) {
  const i18n = await createAppI18n({ storage: { getItem: () => null } });
  const saved: { draft: IntakeDraftV1; photos: BookPhotos }[] = [];
  const close = vi.fn();
  const form = createRef<FindBookHandle>();
  render(
    <I18nextProvider i18n={i18n}>
      <FindBookForm
        ref={form}
        client={createLegivumApiClient({ baseUrl: window.location.origin })}
        defaults={defaultIntakeSessionDefaults}
        disabled={false}
        canAdd
        libraryId={libraryId}
        locations={{
          status: "ready",
          locations: [],
          isTruncated: false,
          append: () => undefined,
        }}
        onSave={(draft, photos) => {
          saved.push({ draft, photos });
          return Promise.resolve(true);
        }}
        createReader={() =>
          Promise.resolve({
            readCover: () =>
              words instanceof Error
                ? Promise.reject(words)
                : Promise.resolve(words),
            readPage: () => Promise.resolve({ text: page }),
            close,
          })
        }
      />
    </I18nextProvider>,
  );
  const scan = (isbn: string, by: "photo" | "hand" = "photo") => {
    act(() => {
      form.current?.startWith(isbn, by);
    });
  };
  return { saved, close, scan };
}

async function photograph(what = "Photograph the cover") {
  await userEvent.click(screen.getByRole("button", { name: what }));
  await takePhoto();
}

/** The form for a book no catalogue lists. */
async function describeBook() {
  await userEvent.click(
    await screen.findByRole("button", { name: /It isn't listed/u }),
  );
  return within(await screen.findByRole("form", { name: "Book details" }));
}

async function takePhoto() {
  const take = within(screen.getByRole("dialog")).getByRole("button", {
    name: "Take photo",
  });
  await waitFor(() => {
    expect(take).toBeEnabled();
  });
  await userEvent.click(take);
  // The first photo a browser opens can take seconds on slow CI.
  const patient = { timeout: 10_000 };
  const use = await within(screen.getByRole("dialog")).findByRole(
    "button",
    { name: "Use this photo" },
    patient,
  );
  await userEvent.click(use);
  await waitFor(() => {
    expect(screen.queryByRole("dialog")).toBeNull();
  }, patient);
}

beforeEach(() => {
  vi.restoreAllMocks();
  apiWorker.use(
    http.get("/api/v1/search/metadata-suggestions", () =>
      HttpResponse.json({ items: [] }),
    ),
  );
});
afterEach(cleanup);

describe("finding a book by its cover", () => {
  it("adds the chosen book with its details and the photo as its cover", async () => {
    const stream = pretendCamera();
    const texts = serveSearch({ status: "Found", candidates: [simyaci] });
    const seen = serveAdding();
    const { close } = await renderForm();
    await photograph();

    const book = await screen.findByRole("article", { name: "Simyacı" });
    expect(texts).toEqual(["SİMYACI PAULO COELHO"]);
    expect(book).toHaveTextContent("Paulo Coelho · translated by Özdemir İnce");
    expect(book).toHaveTextContent(
      "Can Yayınları · İstanbul · 2021 · 155. baskı · 188 pages",
    );
    expect(
      stream.getTracks().every((track) => track.readyState === "ended"),
    ).toBe(true);

    await userEvent.click(within(book).getByRole("button", { name: "Add" }));
    expect(await screen.findByText(/“Simyacı” was added\./u)).toBeVisible();
    expect(seen.books).toEqual([
      expect.objectContaining({
        title: "Simyacı",
        translators: ["Özdemir İnce"],
        editionNumber: 155,
        editionStatement: "155. baskı",
        pageCount: 188,
        isbn: "9789750726439",
      }),
    ]);
    const cover = await createImageBitmap(seen.covers[0] ?? new Blob());
    expect([cover.width, cover.height]).toEqual([1000, 1500]);
    // Ready for the next book without loading the reader again.
    expect(
      screen.getByRole("button", { name: "Photograph the cover" }),
    ).toBeEnabled();
    expect(close).not.toHaveBeenCalled();
    cleanup();
    await waitFor(() => {
      expect(close).toHaveBeenCalledTimes(1);
    });
  });

  it("adds what is said about the copy, and forgets it for the next one", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    const seen = serveAdding();
    await renderForm();
    expect(screen.queryByText("Details of this copy")).toBeNull();
    await photograph();
    await userEvent.click(await screen.findByText("Details of this copy"));
    await userEvent.selectOptions(
      screen.getByLabelText("Binding"),
      "Paperback",
    );
    await userEvent.selectOptions(screen.getByLabelText("Condition"), "Good");
    await userEvent.type(
      screen.getByLabelText("Acquisition source"),
      "Used bookshop",
    );
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    expect(await screen.findByText(/“Simyacı” was added\./u)).toBeVisible();
    expect(seen.books).toEqual([
      expect.objectContaining({
        title: "Simyacı",
        binding: "Paperback",
        condition: "Good",
        acquisitionSource: "Used bookshop",
        acquiredOn: null,
        note: null,
      }),
    ]);

    await photograph();
    await userEvent.click(await screen.findByText("Details of this copy"));
    expect(screen.getByLabelText("Condition")).toHaveValue("");
    expect(screen.getByLabelText("Binding")).toHaveValue("");
  });

  it("adds the spine beside the cover", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    const seen = serveAdding();
    await renderForm();
    await photograph();
    await screen.findByRole("article", { name: "Simyacı" });
    await photograph("Photograph the spine");
    expect(
      await screen.findByRole("img", { name: "Your photo of the spine" }),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Add" }));
    expect(await screen.findByText(/“Simyacı” was added\./u)).toBeVisible();
    expect(seen.covers).toHaveLength(1);
    const spine = await createImageBitmap(seen.spines[0] ?? new Blob());
    expect(spine.width * 2).toBeLessThan(spine.height);
    // The next book starts without this one's spine.
    expect(
      screen.queryByRole("img", { name: "Your photo of the spine" }),
    ).not.toBeInTheDocument();
  });

  it("does not give one book's spine to the next", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    const seen = serveAdding();
    await renderForm();
    await photograph();
    await screen.findByRole("article", { name: "Simyacı" });
    await photograph("Photograph the spine");
    await screen.findByRole("img", { name: "Your photo of the spine" });

    // Given up on: the next cover may be another book.
    await photograph("Take another photo");
    expect(
      screen.queryByRole("img", { name: "Your photo of the spine" }),
    ).not.toBeInTheDocument();
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    expect(await screen.findByText(/“Simyacı” was added\./u)).toBeVisible();
    expect(seen.spines).toHaveLength(0);
  });

  it("takes no photos while a book is being added", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    serveAdding([503, 200]);
    await renderForm();
    await photograph();
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    expect(
      screen.getByRole("button", { name: "Photograph the spine" }),
    ).toBeDisabled();
    expect(
      screen.getByRole("button", { name: /It isn't listed/u }),
    ).toBeDisabled();
    expect(
      await screen.findByText(/“Simyacı” was added\./u, undefined, {
        timeout: 5_000,
      }),
    ).toBeVisible();
    expect(
      screen.getByRole("button", { name: "Photograph the spine" }),
    ).toBeEnabled();
  });

  it("waits when the server is busy with other covers", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    const seen = serveAdding([503, 200]);
    await renderForm();
    await photograph();
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    expect(
      await screen.findByText(/“Simyacı” was added\./u, undefined, {
        timeout: 3_000,
      }),
    ).toBeVisible();
    expect(seen.covers).toHaveLength(1);
  });

  it("says when the book was added without its photo", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    serveAdding([403]);
    await renderForm();
    await photograph();
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    expect(
      await screen.findByText(/was added, but the photo could not be saved/u),
    ).toBeVisible();
  });

  it("keeps a book that could not be added, with its photo", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    apiWorker.use(
      http.post("/api/v1/libraries/:libraryId/books", () =>
        HttpResponse.error(),
      ),
    );
    const { saved } = await renderForm();
    await photograph();
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    expect(
      await screen.findByText(/is waiting in the review queue/u),
    ).toBeVisible();
    expect(saved[0]?.draft.book.title).toBe("Simyacı");
    expect(saved[0]?.photos.front).toBeInstanceOf(Blob);
  });

  it("does not say a book is unknown when a catalogue did not answer", async () => {
    pretendCamera();
    serveSearch({ status: "Unavailable", candidates: [] });
    await renderForm("THE TIME MACHINE");
    await photograph();
    expect(
      await screen.findByText(/A book catalogue did not answer/u),
    ).toBeVisible();
    expect(screen.queryByText(/No book was found/u)).toBeNull();
  });

  it("lets misread words be corrected, or the details typed in place", async () => {
    pretendCamera();
    const texts = serveSearch({ status: "NotFound", candidates: [] });
    await renderForm("5iMYAGI");
    await photograph();
    expect(await screen.findByText(/No book was found/u)).toBeVisible();

    const words = screen.getByLabelText("Or type the title or author");
    expect(words).toHaveValue("5iMYAGI");
    await userEvent.fill(words, "Simyacı");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    await waitFor(() => {
      expect(texts).toEqual(["5iMYAGI", "Simyacı"]);
    });
    const form = await describeBook();
    expect(form.getByLabelText("Title")).toHaveValue("Simyacı");
    expect(form.getByLabelText("Title")).toHaveFocus();
  });

  it("explains a cover it cannot read", async () => {
    pretendCamera();
    await renderForm(new Error("The reader did not load."));
    await photograph();
    expect(await screen.findByText(/No text could be read/u)).toBeVisible();
  });

  it("offers a stored photo when the camera is not allowed", async () => {
    vi.spyOn(navigator.mediaDevices, "getUserMedia").mockRejectedValue(
      new DOMException("denied", "NotAllowedError"),
    );
    serveSearch({ status: "Found", candidates: [simyaci] });
    await renderForm();
    await userEvent.click(
      screen.getByRole("button", { name: "Photograph the cover" }),
    );
    const dialog = screen.getByRole("dialog");
    expect(
      await within(dialog).findByText(/Camera permission was denied/u),
    ).toBeVisible();
    const canvas = document.createElement("canvas");
    canvas.width = 400;
    canvas.height = 600;
    canvas.getContext("2d")?.fillRect(0, 0, 400, 600);
    const photo = await new Promise<Blob | null>((resolve) => {
      canvas.toBlob(resolve, "image/jpeg");
    });
    if (photo === null) throw new Error("No photo.");
    await userEvent.upload(
      within(dialog).getByLabelText("Choose a photo"),
      new File([photo], "cover.jpg", { type: "image/jpeg" }),
    );
    await userEvent.click(
      await within(dialog).findByRole(
        "button",
        { name: "Use this photo" },
        { timeout: 10_000 },
      ),
    );
    // Drawing and encoding a photo can take seconds on slow CI.
    expect(
      await screen.findByRole(
        "article",
        { name: "Simyacı" },
        { timeout: 10_000 },
      ),
    ).toBeVisible();
  });
});

describe("the page inside the book", () => {
  const page = `Çeviren: Özdemir İnce
1. basım: Mayıs 1996
156. basım: Mart 2022
ISBN 978-975-07-2643-9`;

  async function photographPage() {
    await userEvent.upload(
      screen.getByLabelText(/^Photograph (the copyright|another) page$/u),
      new File(["page"], "page.jpg", { type: "image/jpeg" }),
    );
  }

  it("completes the chosen book, and is not stored", async () => {
    pretendCamera();
    serveSearch({
      status: "Found",
      candidates: [{ ...simyaci, translators: [], pageCount: null }],
    });
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", () =>
        HttpResponse.json({ status: "NotFound", candidate: null }),
      ),
    );
    const seen = serveAdding();
    await renderForm(undefined, page);
    await photograph();
    await screen.findByRole("article", { name: "Simyacı" });
    await photographPage();
    expect(
      await screen.findByText(/Read from the page: 156\. baskı/u),
    ).toBeVisible();

    // The photo may only have been taken to find the book.
    await userEvent.click(
      screen.getByRole("checkbox", {
        name: "Use this photo as the book's cover",
      }),
    );
    await userEvent.click(screen.getByRole("button", { name: "Add" }));
    expect(await screen.findByText(/“Simyacı” was added\./u)).toBeVisible();
    expect(seen.books).toEqual([
      expect.objectContaining({
        editionNumber: 156,
        editionStatement: "156. baskı",
        publicationYear: 2022,
        translators: ["Özdemir İnce"],
      }),
    ]);
    expect(seen.covers).toHaveLength(0);
    // The next book starts without this one's details.
    expect(screen.queryByText(/Read from the page/u)).not.toBeInTheDocument();
  });

  it("finds the exact edition by the number printed on it", async () => {
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", ({ params }) => {
        expect(params.isbn).toBe("9789750726439");
        return HttpResponse.json({
          status: "Found",
          candidate: {
            ...simyaci,
            titleLanguage: null,
            sources: [],
            translators: [],
          },
        });
      }),
    );
    await renderForm(undefined, page);
    await photographPage();
    const book = await screen.findByRole("article", { name: "Simyacı" });
    expect(book).toHaveTextContent("translated by Özdemir İnce");
    expect(book).toHaveTextContent("156. baskı");
  });

  it("describes a book no catalogue knows, and adds it there", async () => {
    pretendCamera();
    serveSearch({ status: "NotFound", candidates: [] });
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", () =>
        HttpResponse.json({ status: "NotFound", candidate: null }),
      ),
    );
    const seen = serveAdding();
    await renderForm("SİMYACI", page);
    await photograph();
    await screen.findByText(/No book was found/u);
    const form = await describeBook();
    const title = form.getByLabelText("Title");
    expect(title).toHaveValue("SİMYACI");
    await userEvent.fill(title, "Simyacı");
    await userEvent.fill(form.getByLabelText("Page count (optional)"), "188");

    // The page is read with the form open and fills what was not typed.
    await photographPage();
    await waitFor(() => {
      expect(form.getByLabelText("Translators (optional)")).toHaveValue(
        "Özdemir İnce",
      );
    });
    expect(title).toHaveValue("Simyacı");
    expect(form.getByLabelText(/^ISBN/u)).toHaveValue("9789750726439");
    await userEvent.click(form.getByRole("button", { name: "Add book" }));
    expect(await screen.findByText(/“Simyacı” was added\./u)).toBeVisible();
    expect(seen.books).toEqual([
      expect.objectContaining({
        title: "Simyacı",
        isbn: "9789750726439",
        pageCount: 188,
        editionNumber: 156,
        translators: ["Özdemir İnce"],
      }),
    ]);
    expect(seen.covers).toHaveLength(1);
    // The next book starts from the camera again.
    expect(screen.queryByRole("form", { name: "Book details" })).toBeNull();
  });

  it("asks for a title, and can keep the book for later", async () => {
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", () =>
        HttpResponse.json({ status: "NotFound", candidate: null }),
      ),
    );
    const { saved } = await renderForm(undefined, page);
    await photographPage();
    await screen.findByText(/Read from the page/u);
    const form = await describeBook();
    await userEvent.click(form.getByRole("button", { name: "Add to review" }));
    expect(await form.findByRole("alert")).toHaveTextContent(
      /Check the title/u,
    );
    expect(saved).toHaveLength(0);
    await userEvent.fill(form.getByLabelText("Title"), "Simyacı");
    await userEvent.click(form.getByRole("button", { name: "Add to review" }));
    expect(
      await screen.findByText(/is waiting in the review queue/u),
    ).toBeVisible();
    expect(saved[0]?.draft.book).toMatchObject({
      title: "Simyacı",
      editionNumber: 156,
    });
  });

  it("keeps what was typed when going back to the search", async () => {
    await renderForm(undefined, page);
    apiWorker.use(
      http.get("/api/v1/intake/isbn/:isbn", () =>
        HttpResponse.json({ status: "NotFound", candidate: null }),
      ),
    );
    await photographPage();
    await screen.findByText(/Read from the page/u);
    const form = await describeBook();
    await userEvent.fill(form.getByLabelText("Title"), "Simyacı");
    await userEvent.click(
      screen.getByRole("button", { name: "Back to the search" }),
    );
    expect(screen.getByRole("button", { name: "Search" })).toBeVisible();
    expect((await describeBook()).getByLabelText("Title")).toHaveValue(
      "Simyacı",
    );
  });

  it("says when the page could not be read", async () => {
    await renderForm(undefined, "~ ~");
    await photographPage();
    expect(
      await screen.findByText(/Nothing usable could be read/u),
    ).toBeVisible();
  });
});

describe("a scanned number no catalogue knows", () => {
  const barcode = "9786050212419";

  it("opens the camera and goes with a book described by its own page", async () => {
    pretendCamera();
    serveSearch({ status: "NotFound", candidates: [] });
    const { saved, scan } = await renderForm(
      "NEDENSELLİK",
      "Çeviren: Alper Bilgehan Yardımcı\n1. baskı: Ocak 2026, İstanbul",
    );
    scan(barcode);
    await takePhoto();
    expect(await screen.findByText(/No book was found/u)).toBeVisible();
    await userEvent.upload(
      screen.getByLabelText("Photograph the copyright page"),
      new File(["page"], "page.jpg", { type: "image/jpeg" }),
    );
    await screen.findByText(/Read from the page/u);
    const form = await describeBook();
    await userEvent.click(form.getByRole("button", { name: "Add to review" }));
    await screen.findByText(/is waiting in the review queue/u);
    expect(saved[0]?.draft.book).toMatchObject({
      isbn: barcode,
      publicationYear: 2026,
      translators: ["Alper Bilgehan Yardımcı"],
    });
    expect(saved[0]?.photos.front).toBeInstanceOf(Blob);
    // The next book starts without this one's number.
    expect(screen.queryByText(/will be saved with this book/u)).toBeNull();
  });

  it("can be described by hand at once, and photographed later", async () => {
    pretendCamera();
    const { scan } = await renderForm("NEDENSELLİK");
    scan(barcode, "hand");
    const form = within(screen.getByRole("form", { name: "Book details" }));
    expect(form.getByLabelText(/^ISBN/u)).toHaveValue(barcode);
    await userEvent.fill(
      form.getByLabelText("Authors (optional)"),
      "Douglas Kutach",
    );
    await photograph();
    // The cover only adds the title; it does not start a search.
    await waitFor(() => {
      expect(form.getByLabelText("Title")).toHaveValue("NEDENSELLİK");
    });
    expect(form.getByLabelText("Authors (optional)")).toHaveValue(
      "Douglas Kutach",
    );
  });

  it("does not throw away the details typed for another book", async () => {
    pretendCamera();
    const { saved, scan } = await renderForm();
    scan("9789750726439", "hand");
    const form = within(screen.getByRole("form", { name: "Book details" }));
    await userEvent.fill(form.getByLabelText("Title"), "Simyacı");
    scan(barcode);
    expect(
      await screen.findByText(/“Simyacı” is waiting in the review queue/u),
    ).toBeInTheDocument();
    expect(saved.map(({ draft }) => draft.book.isbn)).toEqual([
      "9789750726439",
    ]);
    expect(screen.getByText(/ISBN 9786050212419 will be saved/u)).toBeVisible();
  });

  it("replaces the number of another printing, and says so", async () => {
    pretendCamera();
    serveSearch({
      status: "Found",
      candidates: [
        { ...simyaci, sharedEditionId: catalogEntryId },
        { ...simyaci, title: "Simyacı (this one)", isbn: barcode },
      ],
    });
    const seen = serveAdding();
    const { scan } = await renderForm();
    scan(barcode);
    await takePhoto();
    const [own, other] = await screen.findAllByRole("article");
    expect(own).toHaveAccessibleName("Simyacı (this one)");
    expect(own).toHaveTextContent(`ISBN ${barcode}`);
    expect(other).not.toHaveTextContent("ISBN");
    expect(screen.getByText(/list these under other ISBNs/u)).toBeVisible();
    // Weak matches are likely, so the way out comes before them.
    expect(
      screen
        .getByRole("button", { name: /It isn't listed/u })
        .compareDocumentPosition(own ?? document.body),
    ).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    if (other === undefined) throw new Error("Only one book is listed.");
    await userEvent.click(within(other).getByRole("button", { name: "Add" }));
    await screen.findByText(/“Simyacı” was added\./u);
    expect(seen.books).toEqual([
      expect.objectContaining({ title: "Simyacı", isbn: barcode }),
    ]);
  });

  it("joins the photo already taken, but not one of another book", async () => {
    pretendCamera();
    serveSearch({ status: "NotFound", candidates: [] });
    const { scan } = await renderForm();
    await photograph();
    await screen.findByText(/No book was found/u);

    scan(barcode);
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(
      screen.getByRole("img", { name: "Your photo of the cover" }),
    ).toBeVisible();

    scan("9789750726439");
    expect(screen.getByRole("dialog")).toBeVisible();
    expect(
      screen.queryByRole("img", { name: "Your photo of the cover" }),
    ).toBeNull();
    expect(screen.getByText(/ISBN 9789750726439 will be saved/u)).toBeVisible();
  });

  it("is not lost while the previous book is still being saved", async () => {
    pretendCamera();
    serveSearch({ status: "Found", candidates: [simyaci] });
    serveAdding([503, 200]);
    const { scan } = await renderForm();
    await photograph();
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    scan(barcode);
    expect(
      await screen.findByText(/“Simyacı” was added\./u, undefined, {
        timeout: 5_000,
      }),
    ).toBeInTheDocument();
    expect(screen.getByText(/ISBN 9786050212419 will be saved/u)).toBeVisible();
    expect(screen.getByRole("dialog")).toBeVisible();
  });

  it("can be put aside", async () => {
    pretendCamera();
    const { scan } = await renderForm();
    scan(barcode);
    await userEvent.click(screen.getByRole("button", { name: "Close" }));
    await userEvent.click(
      screen.getByRole("button", { name: "Don't use this number" }),
    );
    expect(screen.queryByText(/will be saved with this book/u)).toBeNull();
  });
});

it("shows the first printings and the rest on demand", async () => {
  serveSearch({
    status: "Found",
    candidates: Array.from({ length: 6 }, (_, index) => ({
      ...simyaci,
      isbn: null,
      title: `Simyacı ${String(index + 1)}`,
    })),
  });
  await renderForm();
  await userEvent.fill(
    screen.getByLabelText("Or type the title or author"),
    "simyacı",
  );
  await userEvent.click(screen.getByRole("button", { name: "Search" }));
  await screen.findByRole("article", { name: "Simyacı 1" });
  expect(screen.getAllByRole("article")).toHaveLength(4);
  await userEvent.click(screen.getByRole("button", { name: "Show 2 more" }));
  expect(screen.getAllByRole("article")).toHaveLength(6);
});
