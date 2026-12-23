import type { Page } from "@playwright/test";

import { expect, test } from "./fixtures";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";

/** Print on paper: what the reader on the device has to make sense of. */
function printed(
  page: Page,
  lines: readonly Readonly<{ text: string; size: number }>[],
): Promise<Buffer> {
  return page
    .evaluate((content) => {
      const canvas = document.createElement("canvas");
      canvas.width = 1000;
      canvas.height = 1500;
      const context = canvas.getContext("2d");
      if (context === null) throw new Error("No canvas.");
      context.fillStyle = "#f3ead8";
      context.fillRect(0, 0, 1000, 1500);
      context.fillStyle = "#1c1a17";
      let y = 220;
      for (const { text, size } of content) {
        context.font = `600 ${String(size)}px Georgia, "DejaVu Serif", serif`;
        context.fillText(text, 90, y);
        y += size * 1.9;
      }
      return canvas.toDataURL("image/png").split(",")[1] ?? "";
    }, lines)
    .then((base64) => Buffer.from(base64, "base64"));
}

test("adds a book from photos of its cover and its copyright page", async ({
  books,
  libraries,
  page,
}) => {
  test.slow();
  libraries.items = [
    {
      id: libraryId,
      name: "Istanbul",
      description: null,
      role: "Owner",
      createdAt: "2026-08-11T15:30:00Z",
      joinedAt: "2026-08-11T15:30:00Z",
    },
  ];
  const searched: string[] = [];
  await page.route("**/api/v1/intake/books**", (route) => {
    searched.push(
      new URL(route.request().url()).searchParams.get("text") ?? "",
    );
    return route.fulfill({
      json: {
        status: "Found",
        candidates: [
          {
            isbn: "9789750726439",
            title: "Simyacı",
            subtitle: null,
            editionLanguage: "tur",
            publisher: "Can Yayınları",
            publicationPlace: null,
            publicationYear: 1996,
            pageCount: 188,
            editionNumber: null,
            editionStatement: null,
            authors: ["Paulo Coelho"],
            translators: [],
            format: "Print",
            sharedEditionId: null,
            provider: "OpenLibrary",
            sourceUrl: null,
          },
        ],
      },
    });
  });
  await page.route("**/api/v1/intake/isbn/**", (route) =>
    route.fulfill({ json: { status: "NotFound", candidate: null } }),
  );

  await page.goto(`/libraries/${libraryId}/intake`);
  const cover = await printed(page, [
    { text: "PAULO COELHO", size: 92 },
    { text: "SIMYACI", size: 170 },
  ]);
  const inside = await printed(page, [
    { text: "Portekizce aslından çeviren: Özdemir İnce", size: 36 },
    { text: "1. basım: Mayıs 1996", size: 36 },
    { text: "155. basım: Ocak 2021, İstanbul", size: 36 },
    { text: "ISBN 978-975-07-2643-9", size: 36 },
  ]);

  await page.getByRole("button", { name: "Photograph the cover" }).click();
  const camera = page.getByRole("dialog");
  await camera
    .getByLabel("Choose a photo")
    .setInputFiles({ name: "cover.png", mimeType: "image/png", buffer: cover });
  await camera.getByRole("button", { name: "Use this photo" }).click();

  const book = page.getByRole("article", { name: "Simyacı" });
  await expect(book).toBeVisible({ timeout: 45_000 });
  expect(searched[0]).toContain("COELHO");

  await page.getByLabel("Photograph the copyright page").setInputFiles({
    name: "inside.png",
    mimeType: "image/png",
    buffer: inside,
  });
  await expect(book).toContainText("İstanbul · 2021 · 155. baskı", {
    timeout: 45_000,
  });
  await expect(book).toContainText("translated by Özdemir İnce");

  await book.getByRole("button", { name: "Add" }).click();
  await expect(page.getByText("“Simyacı” was added.")).toBeVisible();
  expect(books.creates).toHaveLength(1);
  expect(books.creates[0]?.body).toMatchObject({
    title: "Simyacı",
    editionNumber: 155,
    publicationYear: 2021,
    publicationPlace: "İstanbul",
    translators: ["Özdemir İnce"],
  });
});
