import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";
import { deletePartitions } from "../../offline/offlineSessionTestSupport";

const files = vi.hoisted(() => ({
  canShareFile: vi.fn(() => true),
  saveFile: vi.fn((file: File) => Promise.resolve(file.size > 0)),
  shareFile: vi.fn((file: File) => Promise.resolve(void file)),
}));
vi.mock("../../shared/platform/saveFile", () => files);

const id = (end: string) => `0198ba45-4b40-7d87-b299-5099e34e0${end}`;
const libraryId = id("a05");
const copyId = id("b03");
const at = "2026-08-17T12:00:00Z";
const secret = "Bunu kimse okumasın";

function serve({ quote = "İnsan ışığı söndürünce değil", book = true } = {}) {
  const asked: string[] = [];
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/reading-notes", () =>
      HttpResponse.json({
        items: [
          {
            note: {
              id: id("b10"),
              workId: id("b06"),
              quote,
              text: secret,
              page: 47,
              revision: 1,
              createdAt: at,
              updatedAt: at,
            },
            title: "Gece: Bekçisinin / Defteri?",
            book: book
              ? {
                  libraryId,
                  copyId,
                  catalogEntryId: id("b04"),
                  coverDesign: null,
                }
              : null,
          },
        ],
        nextCursor: null,
      }),
    ),
    http.get(`/api/v1/libraries/${libraryId}/copies/${copyId}`, () => {
      asked.push("copy");
      return HttpResponse.json({
        catalogEntryId: id("b04"),
        authors: ["Nağme Işıker"],
        coverDesign: "band:7",
      });
    }),
    http.get(
      `/api/v1/libraries/${libraryId}/catalog-entries/${id("b04")}/cover`,
      () =>
        HttpResponse.json({ present: true, spinePresent: false, revision: 1 }),
    ),
    http.get(
      `/api/v1/libraries/${libraryId}/catalog-entries/${id("b04")}/cover/content`,
      () => {
        asked.push("photo");
        return new HttpResponse(null, { status: 503 });
      },
    ),
  );
  return asked;
}

async function openShare() {
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: window.localStorage })}
    >
      <RouterProvider
        router={createMemoryRouter(appRoutes, {
          initialEntries: ["/reading/notes"],
        })}
      />
    </I18nextProvider>,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Note actions" }),
  );
  await userEvent.click(
    screen.getByRole("menuitem", { name: "Share as a picture" }),
  );
  await screen.findByRole("dialog", { name: "Share the quote as a picture" });
}
const press = (name: string) =>
  userEvent.click(screen.getByRole("button", { name }));
const sizeOf = async (file: File | undefined) => {
  const picture = await createImageBitmap(file ?? new Blob());
  return [picture.width, picture.height];
};

beforeEach(() => {
  window.localStorage.setItem("legivum.language", "en");
});
afterEach(async () => {
  cleanup();
  // What the layer kept would be sent in the next test.
  await deletePartitions();
  vi.clearAllMocks();
  window.localStorage.clear();
});

it("draws the quote and hands the shown picture on", async () => {
  const asked = serve();
  await openShare();
  const preview = await screen.findByRole("img", {
    name: /İnsan ışığı söndürünce değil/u,
  });
  expect(preview.getAttribute("alt")).not.toContain(secret);
  await press("Share");
  const shared = files.shareFile.mock.calls[0]?.[0];
  expect(shared?.name).toBe("Gece Bekçisinin Defteri.jpg");
  expect(shared?.type).toBe("image/jpeg");
  expect(await sizeOf(shared)).toEqual([1080, 1350]);

  await press("Story");
  await press("Night");
  await waitFor(() => {
    expect(
      screen.getByRole<HTMLImageElement>("img", { name: /İnsan/u })
        .naturalHeight,
    ).toBe(1920);
  });
  await press("Save the picture");
  expect(await sizeOf(files.saveFile.mock.calls[0]?.[0])).toEqual([1080, 1920]);
  await screen.findByText("The picture was saved.");
  // The photo is private until the reader asks for it.
  expect(asked).toEqual(["copy"]);
});

it("draws each look differently, and without the mark", async () => {
  serve();
  await openShare();
  const source = () =>
    screen.getByRole<HTMLImageElement>("img", { name: /İnsan/u }).src;
  const drawings = new Set<string>();
  const keep = async (before: string | null) => {
    await waitFor(() => {
      expect(source()).not.toBe(before);
    });
    const bytes = await (await fetch(source())).arrayBuffer();
    const digest = await crypto.subtle.digest("SHA-256", bytes);
    drawings.add(new Uint8Array(digest).join());
  };
  await screen.findByRole("img", { name: /İnsan/u });
  await keep(null);
  for (const look of ["Page", "Binding", "Night"]) {
    const before = source();
    await press(look);
    await keep(before);
  }
  const before = source();
  await userEvent.click(screen.getByLabelText("Show the small Legivum mark"));
  await keep(before);
  expect(drawings.size).toBe(5);
});

it("offers a look with more room, or says that there is none", async () => {
  serve({ quote: "Raftaki kitapların hepsini okumadım. ".repeat(24).trim() });
  await openShare();
  await screen.findByText("The quote is too long for this look.");
  expect(
    screen.getByRole("button", { name: "Save the picture" }),
  ).toBeDisabled();
  await userEvent.click(screen.getByRole("button", { name: /^Use / }));
  await screen.findByRole("img", { name: /Raftaki/u });
  cleanup();

  serve({ quote: "Raftaki kitapların hepsini okumadım. ".repeat(130).trim() });
  await openShare();
  await screen.findByText(/too long to be readable in one picture/u);
  expect(screen.queryByRole("button", { name: /^Use / })).toBeNull();
});

it("says when the photo of the cover does not load", async () => {
  const asked = serve();
  await openShare();
  await userEvent.click(
    await screen.findByLabelText("Show the photo of the cover"),
  );
  await screen.findByText(/the drawn cover is shown/u);
  expect(asked).toEqual(["copy", "photo"]);
  await press("Night");
  expect(screen.queryByLabelText("Show the photo of the cover")).toBeNull();
});

it("works without the book, and where nothing can be shared", async () => {
  files.canShareFile.mockReturnValue(false);
  const asked = serve({ book: false });
  await openShare();
  await screen.findByRole("img", { name: /İnsan/u });
  expect(screen.queryByRole("button", { name: "Share" })).toBeNull();
  await press("Save the picture");
  await screen.findByText("The picture was saved.");
  expect(asked).toEqual([]);
});

it("says when the picture could not be handed on", async () => {
  files.canShareFile.mockReturnValue(true);
  files.shareFile.mockRejectedValueOnce(new Error("refused"));
  serve();
  await openShare();
  await screen.findByRole("img", { name: /İnsan/u });
  await press("Share");
  await screen.findByText(/You can save it instead/u);
});
